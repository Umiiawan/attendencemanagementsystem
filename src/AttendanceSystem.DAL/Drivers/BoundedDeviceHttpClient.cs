using System.Net;
using System.Net.Sockets;
using System.Text;
using AttendanceSystem.Application.DTOs.Devices;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.DAL.Drivers;

/// <summary>Shared device transport: fixed-origin authentication, no proxy/redirects, bounded reads and default TLS validation.</summary>
internal sealed class BoundedDeviceHttpClient(ILogger _logger, HttpMessageHandler? _handler = null) : IDisposable
{
    private const int MaxResponseBytes = 2_000_000;
    private HttpClient? _client;
    public void Dispose() { _client?.Dispose(); if (_client is null) _handler?.Dispose(); }

    private HttpClient Client(DeviceConnection connection)
    {
        if (_client is not null) return _client;
        if (_handler is null && (connection.SourceAddress is not null || connection.PinnedAddress is not null))
        {
            IPAddress? source = null;
            if (connection.SourceAddress is not null &&
                (!IPAddress.TryParse(connection.SourceAddress, out source) || source.AddressFamily != AddressFamily.InterNetwork))
                throw new ArgumentException("Selected network source address is invalid.");
            var sockets = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                ConnectCallback = async (context, token) =>
                {
                    if (context.DnsEndPoint.Port != connection.Port ||
                        (!IPAddress.TryParse(connection.IpAddress, out _) &&
                         !string.Equals(context.DnsEndPoint.Host, connection.IpAddress, StringComparison.OrdinalIgnoreCase)) ||
                        !DeviceEndpoint.TryGetAddress(connection, out var endpoint))
                        throw new IOException("Device endpoint is not pinned.");
                    if (source is not null && source.AddressFamily != endpoint.AddressFamily)
                        throw new IOException("Device endpoint does not match the selected source address family.");
                    var socket = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    try
                    {
                        if (source is not null) socket.Bind(new IPEndPoint(source, 0));
                        await socket.ConnectAsync(new IPEndPoint(endpoint, connection.Port), token);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch { socket.Dispose(); throw; }
                }
            };
            if (!string.IsNullOrEmpty(connection.Username))
            {
                var baseUri = new UriBuilder(Scheme(connection), connection.IpAddress, connection.Port, "/").Uri;
                var credentials = new CredentialCache();
                var networkCredential = new NetworkCredential(connection.Username, connection.Password ?? string.Empty);
                credentials.Add(baseUri, "Digest", networkCredential);
                credentials.Add(baseUri, "Basic", networkCredential);
                sockets.Credentials = credentials;
            }
            _client = new HttpClient(sockets) { Timeout = Timeout.InfiniteTimeSpan };
            return _client;
        }
        var handler = _handler ?? new HttpClientHandler();
        if (handler is HttpClientHandler httpHandler)
        {
            httpHandler.UseProxy = false;
            httpHandler.AllowAutoRedirect = false; // keep TLS validation enabled; never bypass certificates
            if (!string.IsNullOrEmpty(connection.Username))
            {
                var scheme = Scheme(connection);
                var baseUri = new UriBuilder(scheme, connection.IpAddress, connection.Port, "/").Uri;
                var credentials = new CredentialCache();
                var networkCredential = new NetworkCredential(connection.Username, connection.Password ?? string.Empty);
                credentials.Add(baseUri, "Digest", networkCredential);
                credentials.Add(baseUri, "Basic", networkCredential);
                httpHandler.Credentials = credentials;
                httpHandler.PreAuthenticate = false; // digest needs the challenge round-trip
            }
        }
        _client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        return _client;
    }

    internal async Task<(HttpStatusCode Status, string Body, (DeviceErrorCode Code, string Message)? Error)> SendAsync(
        DeviceConnection connection, HttpRequestMessage request, CancellationToken cancellationToken, Action<HttpResponseMessage>? inspectHeaders = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var timeoutSeconds = Math.Clamp(connection.TimeoutSeconds <= 0 ? 5 : connection.TimeoutSeconds, 1, 120);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            using var response = await Client(connection).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            inspectHeaders?.Invoke(response);
            if (response.Content.Headers.ContentLength > MaxResponseBytes)
                return (response.StatusCode, string.Empty, (DeviceErrorCode.InvalidResponse, "Device response exceeded the size limit."));
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            while (true)
            {
                var count = await stream.ReadAsync(chunk, timeout.Token);
                if (count == 0) break;
                if (buffer.Length + count > MaxResponseBytes)
                    return (response.StatusCode, string.Empty, (DeviceErrorCode.InvalidResponse, "Device response exceeded the size limit."));
                buffer.Write(chunk, 0, count);
            }
            var body = Encoding.UTF8.GetString(buffer.ToArray());
            return (response.StatusCode, body, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Device HTTP request to {Host}:{Port} timed out after {Timeout}s", connection.IpAddress, connection.Port, timeoutSeconds);
            return (HttpStatusCode.RequestTimeout, string.Empty, (DeviceErrorCode.Timeout, $"Device timed out after {timeoutSeconds} seconds."));
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning("Device HTTP request to {Host}:{Port} failed: {Reason}", connection.IpAddress, connection.Port, exception.HttpRequestError);
            return (HttpStatusCode.ServiceUnavailable, string.Empty, (DeviceErrorCode.NetworkUnreachable, "Device could not be reached."));
        }
        catch (IOException)
        {
            return (HttpStatusCode.ServiceUnavailable, string.Empty, (DeviceErrorCode.NetworkUnreachable, "Device connection was interrupted."));
        }
    }

    internal async Task<byte[]?> GetImageAsync(DeviceConnection connection, Uri uri, CancellationToken ct)
    {
        const int max = 5 * 1024 * 1024;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(connection.TimeoutSeconds, 1, 15)));
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        using var response = await Client(connection).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > max ||
            response.Content.Headers.ContentType?.MediaType is not ("image/jpeg" or "image/png" or "image/webp")) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(chunk, timeout.Token)) > 0)
        {
            if (buffer.Length + count > max) return null;
            buffer.Write(chunk, 0, count);
        }
        return buffer.ToArray();
    }

    internal static DeviceErrorCode MapStatus(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => DeviceErrorCode.AuthenticationFailed,
        HttpStatusCode.Forbidden => DeviceErrorCode.Forbidden,
        HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => DeviceErrorCode.Timeout,
        HttpStatusCode.ServiceUnavailable => DeviceErrorCode.NetworkUnreachable,
        _ => DeviceErrorCode.InvalidResponse
    };

    private static string Scheme(DeviceConnection connection) => connection.Protocol.Contains("https", StringComparison.OrdinalIgnoreCase) ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;

    internal static bool TryBuildUri(DeviceConnection connection, string path, out Uri uri, out string error)
    {
        uri = default!;
        error = string.Empty;
        if (connection.Port is < 1 or > 65535) { error = "Device port is invalid."; return false; }
        if (string.IsNullOrWhiteSpace(connection.IpAddress)) { error = "Device address is missing."; return false; }
        var scheme = Scheme(connection);
        if (!DeviceEndpoint.TryGetAddress(connection, out _)) { error = "Device address requires a valid literal endpoint or hostname pin."; return false; }
        if (IPAddress.TryParse(connection.IpAddress, out var address))
        {
            var split = path.Split('?', 2);
            var builder = new UriBuilder(scheme, address.ToString(), connection.Port, split[0]);
            if (split.Length == 2) builder.Query = split[1];
            uri = builder.Uri;
            return true;
        }
        if (Uri.CheckHostName(connection.IpAddress) != UriHostNameType.Dns ||
            !Uri.TryCreate($"{scheme}://{connection.IpAddress}:{connection.Port}{path}", UriKind.Absolute, out var built))
        {
            error = "Device hostname is invalid.";
            return false;
        }
        uri = built;
        return true;
    }

}
