using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using AttendanceSystem.Api.Controllers;
using AttendanceSystem.Api.Extensions;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs.Auth;
using AttendanceSystem.Application.DTOs.MasterData;
using AttendanceSystem.Application.Security;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using AttendanceSystem.Realtime.Hubs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AttendanceSystem.UnitTests.Security;

/// <summary>Real loopback Kestrel and WebSockets, production JWT/Hub/UserService, isolated EF InMemory only.
/// No production host, configuration, PostgreSQL, device registration, or external network.</summary>
public sealed class H122ALiveWebSocketTests
{
    [Fact]
    public async Task Revoked_sessions_disconnect_and_cannot_receive_protected_events()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var ct = deadline.Token;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Testing" });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Jwt:Issuer"] = "h122a", ["Jwt:Audience"] = "h122a",
            ["Jwt:Key"] = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            ["Jwt:ExpiryMinutes"] = "10"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0));
        var database = "h122a-websocket-" + Guid.NewGuid();
        builder.Services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(database));
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<IAuthService, AuthService>();
        builder.Services.AddScoped<IUserSessionVersionReader, UserSessionVersionReader>();
        builder.Services.AddScoped<UserService>();
        builder.Services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
        builder.Services.AddSingleton<IAuditService, SyntheticAudit>();
        builder.Services.AddSingleton<LoginAttemptLimiter>();
        builder.Services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
        builder.Services.AddSignalR();
        builder.Services.AddJwtAuthentication(builder.Configuration);
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapHub<AttendanceHub>("/ws/attendance");
        await app.StartAsync(ct);
        var http = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
        var uri = new UriBuilder(http) { Scheme = "ws", Path = "/ws/attendance" }.Uri;
        var permission = AppPermissions.AttendanceSnapshotsView;
        var password = "Synthetic9!" + Guid.NewGuid().ToString("N");
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            foreach (var id in ids) db.Users.Add(new AppUser
            {
                Id = id, Username = id.ToString("N"), Role = "user", IsActive = true,
                PasswordHash = hasher.Hash(password), PermissionsJson = AppPermissions.Serialize([permission])
            });
            await db.SaveChangesAsync(ct);
        }

        async Task<string> Login(Guid id)
        {
            using var scope = app.Services.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<IAuthService>().LoginAsync(
                new LoginRequest { Username = id.ToString("N"), Password = password }, ct);
            Assert.True(result.IsSuccess);
            return result.Value!.Token;
        }

        async Task Reject(string? token)
        {
            using var ws = new ClientWebSocket();
            ws.Options.CollectHttpResponseDetails = true;
            if (token is not null) ws.Options.SetRequestHeader("Authorization", "Bearer " + token);
            await Assert.ThrowsAsync<WebSocketException>(() => ws.ConnectAsync(uri, ct));
            Assert.Equal(HttpStatusCode.Unauthorized, ws.HttpStatusCode);
        }

        await Reject(null);
        var tokens = new List<string>();
        foreach (var id in ids) tokens.Add(await Login(id));
        await using var first = await Peer.Connect(uri, tokens[0], ct);
        await using var second = await Peer.Connect(uri, tokens[1], ct);
        await using var third = await Peer.Connect(uri, tokens[2], ct);
        await using var control = await Peer.Connect(uri, tokens[3], ct);
        var hub = app.Services.GetRequiredService<IHubContext<AttendanceHub, IAttendanceClient>>();
        var group = hub.Clients.Group(AppPermissions.GroupName(permission));
        var before = Guid.NewGuid();
        var initial = Task.WhenAll(new[] { first, second, third, control }.Select(p => p.WaitFor(before, ct)));
        // Handshake may precede OnConnectedAsync group registration; send until all prove authorized delivery.
        using (var initialBudget = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            initialBudget.CancelAfter(TimeSpan.FromSeconds(8));
            while (!initial.IsCompleted)
            {
                await group.SnapshotAvailable(before, Guid.NewGuid());
                await Task.WhenAny(initial, Task.Delay(150, initialBudget.Token));
                initialBudget.Token.ThrowIfCancellationRequested();
            }
            await initial;
        }

        using (var scope = app.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<UserService>();
            Assert.True((await service.UpdateAsync(ids[0], new UpdateUserRequest { FullName = "Revoked", Role = "user", IsActive = true, Permissions = [] }, ct)).IsSuccess);
        }
        using (var scope = app.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<UserService>();
            Assert.True((await service.UpdateAsync(ids[1], new UpdateUserRequest { FullName = "Disabled", Role = "user", IsActive = false, Permissions = [permission] }, ct)).IsSuccess);
        }
        using (var client = new HttpClient { BaseAddress = http })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens[2]);
            using var response = await client.PostAsync("/api/v1/auth/logout", null, ct);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        // Documented bound: 30s interval plus up to 30s cooperative DB deadline and small scheduling tolerance.
        await Task.WhenAll(first.Closed, second.Closed, third.Closed).WaitAsync(TimeSpan.FromSeconds(65), ct);
        foreach (var token in tokens.Take(3)) await Reject(token);

        // Revoked user can authenticate again but must not get the prior permission's protected group.
        await using var noPermission = await Peer.Connect(uri, await Login(ids[0]), ct);
        await using var freshSession = await Peer.Connect(uri, await Login(ids[2]), ct);
        await Task.Delay(250, ct);
        var after = Guid.NewGuid();
        await group.SnapshotAvailable(after, Guid.NewGuid());
        await control.WaitFor(after, ct).WaitAsync(TimeSpan.FromSeconds(5), ct);
        await freshSession.WaitFor(after, ct).WaitAsync(TimeSpan.FromSeconds(5), ct);
        using var observe = CancellationTokenSource.CreateLinkedTokenSource(ct);
        observe.CancelAfter(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => noPermission.WaitFor(after, observe.Token));
        Assert.False(noPermission.Closed.IsCompleted);
        // Closed original peers cannot receive any protected event after revocation.
        Assert.False(first.Saw(after) || second.Saw(after) || third.Saw(after));
    }

    private sealed class SyntheticAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, Guid? entityId, object? details, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private sealed class Peer : IAsyncDisposable
    {
        private readonly ClientWebSocket socket = new();
        private readonly Channel<string> frames = Channel.CreateUnbounded<string>();
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> history = new();
        private readonly CancellationTokenSource stop = new();
        public Task Closed { get; private set; } = Task.CompletedTask;
        public static async Task<Peer> Connect(Uri uri, string token, CancellationToken ct)
        {
            var peer = new Peer();
            peer.socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
            try
            {
                await peer.socket.ConnectAsync(uri, ct);
                await peer.socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"), WebSocketMessageType.Text, true, ct);
                peer.Closed = peer.ReadLoop();
                Assert.Equal("{}", await peer.frames.Reader.ReadAsync(ct));
                return peer;
            }
            catch { await peer.DisposeAsync(); throw; }
        }

        private async Task ReadLoop()
        {
            try
            {
                var buffer = new byte[8192];
                using var message = new MemoryStream();
                while (!stop.IsCancellationRequested)
                {
                    var result = await socket.ReceiveAsync(buffer, stop.Token);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    message.Write(buffer, 0, result.Count);
                    if (!result.EndOfMessage) continue;
                    foreach (var frame in Encoding.UTF8.GetString(message.ToArray()).Split('\u001e', StringSplitOptions.RemoveEmptyEntries))
                    {
                        history.Enqueue(frame);
                        frames.Writer.TryWrite(frame);
                    }
                    message.SetLength(0);
                }
            }
            catch (WebSocketException) { }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally { frames.Writer.TryComplete(); }
        }
        public bool Saw(Guid marker) => history.Any(x => x.Contains(marker.ToString(), StringComparison.OrdinalIgnoreCase));
        public async Task WaitFor(Guid marker, CancellationToken ct)
        {
            while (await frames.Reader.WaitToReadAsync(ct))
                while (frames.Reader.TryRead(out var frame))
                    if (frame.Contains(marker.ToString(), StringComparison.OrdinalIgnoreCase) && frame.Contains("SnapshotAvailable", StringComparison.OrdinalIgnoreCase)) return;
            throw new InvalidOperationException("Connection closed before protected event.");
        }
        public async ValueTask DisposeAsync()
        {
            stop.Cancel();
            socket.Abort();
            await Closed;
            socket.Dispose();
            stop.Dispose();
        }
    }
}
