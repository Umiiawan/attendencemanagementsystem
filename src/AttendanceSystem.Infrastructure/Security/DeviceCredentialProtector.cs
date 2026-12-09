using System.Security.Cryptography;
using System.Text;
using AttendanceSystem.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Security;

/// <summary>
/// AES-256-GCM protection for device credentials. The installation key lives outside the database and
/// outside source control; it is created once with owner-only permissions and never logged.
/// </summary>
public sealed class DeviceCredentialProtector : IDeviceCredentialProtector
{
    private const byte Version = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly ILogger<DeviceCredentialProtector>? _logger;
    private readonly string _keyPath;
    private readonly Lazy<byte[]> _key;

    public DeviceCredentialProtector(IConfiguration configuration, IHostEnvironment environment, ILogger<DeviceCredentialProtector> logger)
        : this(ResolvePath(configuration, environment), logger) { }

    public DeviceCredentialProtector(string keyPath, ILogger<DeviceCredentialProtector>? logger = null)
    {
        _keyPath = keyPath;
        _logger = logger;
        _key = new Lazy<byte[]>(LoadOrCreateKey, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public bool IsConfigured => _key.IsValueCreated || File.Exists(_keyPath);

    public string Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return string.Empty;
        var key = _key.Value;
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var payload = Encoding.UTF8.GetBytes(plaintext);
        var cipher = new byte[payload.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, payload, cipher, tag);
        var output = new byte[1 + NonceSize + TagSize + cipher.Length];
        output[0] = Version;
        nonce.CopyTo(output, 1);
        tag.CopyTo(output, 1 + NonceSize);
        cipher.CopyTo(output, 1 + NonceSize + TagSize);
        CryptographicOperations.ZeroMemory(payload);
        return Convert.ToBase64String(output);
    }

    public string Unprotect(string protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue)) return string.Empty;
        byte[] raw;
        try { raw = Convert.FromBase64String(protectedValue); }
        catch (FormatException) { throw new CryptographicException("Stored device credentials are not valid base64."); }
        if (raw.Length < 1 + NonceSize + TagSize || raw[0] != Version)
            throw new CryptographicException("Stored device credentials have an unsupported format.");

        var key = _key.Value;
        var nonce = raw.AsSpan(1, NonceSize);
        var tag = raw.AsSpan(1 + NonceSize, TagSize);
        var cipher = raw.AsSpan(1 + NonceSize + TagSize);
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(key, TagSize);
        try { aes.Decrypt(nonce, cipher, tag, plain); }
        catch (CryptographicException exception)
        {
            throw new CryptographicException("Stored device credentials could not be decrypted; the key does not match this installation.", exception);
        }
        var text = Encoding.UTF8.GetString(plain);
        CryptographicOperations.ZeroMemory(plain);
        return text;
    }

    private static string ResolvePath(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = configuration["Security:DeviceCredentialKeyPath"];
        if (!string.IsNullOrWhiteSpace(configured)) return configured;
        return Path.Combine(environment.ContentRootPath, "secrets", "device-credentials.key");
    }

    private byte[] LoadOrCreateKey()
    {
        if (File.Exists(_keyPath)) return Decode(File.ReadAllText(_keyPath).Trim());
        var directory = Path.GetDirectoryName(Path.GetFullPath(_keyPath));
        if (string.IsNullOrEmpty(directory)) throw new InvalidOperationException("Device credential key path has no directory.");
        var directoryExisted = Directory.Exists(directory);
        Directory.CreateDirectory(directory);
        if (!directoryExisted) RestrictDirectory(directory);

        var key = RandomNumberGenerator.GetBytes(32);
        var file = Path.GetFullPath(_keyPath);
        using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(Convert.ToBase64String(key));
            writer.Flush();
            stream.Flush(true);
        }
        RestrictFile(file);
        _logger?.LogInformation("Created installation device-credential key at {KeyPath}", file);
        return key;
    }

    private static byte[] Decode(string content)
    {
        try
        {
            var key = Convert.FromBase64String(content);
            return key.Length == 32 ? key : throw new InvalidOperationException("Device credential key must be 32 bytes.");
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException("Device credential key file is malformed.", exception);
        }
    }

    private static void RestrictDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) return; // Windows deployment applies an ACL during installation (see docs).
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static void RestrictFile(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
