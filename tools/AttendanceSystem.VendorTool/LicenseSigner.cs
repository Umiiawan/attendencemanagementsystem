using System.Security.Cryptography;
using System.Text.Json;

namespace AttendanceSystem.VendorTool;

public static class LicenseSigner
{
    public const string DefaultProductName = "Attendance System";
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static void GenerateKeys(string privatePath, string publicPath, bool force)
    {
        if (File.Exists(privatePath) && !force) throw new InvalidOperationException($"Private key '{privatePath}' already exists. Use --force to overwrite it.");
        if (File.Exists(privatePath) && force) Console.Error.WriteLine($"WARNING: replacing existing private key at '{Path.GetFullPath(privatePath)}'. Licenses signed by the previous key will no longer verify unless its public key remains installed.");
        using var rsa = RSA.Create(2048);
        var privatePem = rsa.ExportPkcs8PrivateKeyPem();
        var publicPem = rsa.ExportSubjectPublicKeyInfoPem();
        WritePrivate(privatePath, privatePem);
        File.WriteAllText(publicPath, publicPem);
        Console.WriteLine($"Public key saved to {Path.GetFullPath(publicPath)}");
        Console.WriteLine($"Private key saved securely to {Path.GetFullPath(privatePath)}; keep it with the vendor.");
    }

    public static LicenseFile Create(string privatePath, string hwid, string customer, string email, int months,
        int graceDays, string tier, string productName = DefaultProductName, DateTime? validFrom = null)
    {
        if (months is < 1 or > 6) throw new ArgumentOutOfRangeException(nameof(months), "A commercial subscription license must be between 1 and 6 calendar months.");
        if (graceDays is < 0 or > 3650) throw new ArgumentOutOfRangeException(nameof(graceDays));
        if (!System.Text.RegularExpressions.Regex.IsMatch(hwid, "^[A-Fa-f0-9]{64}$")) throw new ArgumentException("HWID must be a 64-character hexadecimal value.", nameof(hwid));
        if (string.IsNullOrWhiteSpace(customer) || string.IsNullOrWhiteSpace(tier)) throw new ArgumentException("Customer and tier are required.");
        if (string.IsNullOrWhiteSpace(email) || !System.Net.Mail.MailAddress.TryCreate(email, out _)) throw new ArgumentException("A valid customer email is required.", nameof(email));
        if (string.IsNullOrWhiteSpace(productName)) throw new ArgumentException("Product name is required.", nameof(productName));
        var issuedAt = DateTime.UtcNow;
        var start = (validFrom ?? issuedAt).ToUniversalTime();
        if (start > issuedAt.AddDays(1)) throw new ArgumentException("Validity start cannot be more than one day in the future.", nameof(validFrom));
        var payload = new LicensePayload(Guid.NewGuid(), hwid.ToLowerInvariant(), new CustomerInfo(customer.Trim(), email.Trim()),
            issuedAt, start.AddMonths(months), graceDays, new LicenseFeatures(10, 5, 500, true, true, tier),
            productName.Trim(), start);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(privatePath));
        var signature = rsa.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        return new LicenseFile("attendance-license-v1", Convert.ToBase64String(bytes), Convert.ToBase64String(signature), "vendor-key-2026");
    }

    public static bool Verify(string licensePath, string publicPath, out LicensePayload? payload, out string message)
    {
        payload = null;
        try
        {
            var license = JsonSerializer.Deserialize<LicenseFile>(File.ReadAllText(licensePath), JsonOptions);
            if (license is null || license.Format != "attendance-license-v1") { message = "Unsupported or malformed license envelope."; return false; }
            var bytes = Convert.FromBase64String(license.Payload);
            var signature = Convert.FromBase64String(license.Signature);
            using var rsa = RSA.Create();
            rsa.ImportFromPem(File.ReadAllText(publicPath));
            if (!rsa.VerifyData(bytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)) { message = "Signature is invalid."; return false; }
            payload = JsonSerializer.Deserialize<LicensePayload>(bytes, JsonOptions);
            if (payload is null) { message = "Signed payload is invalid."; return false; }
            message = $"Valid signature. Customer: {payload.Customer.Name}; HWID: {payload.Hwid}; product: {payload.ProductName}; starts: {payload.ValidityStart:yyyy-MM-dd}; expires: {payload.ExpiresAt:yyyy-MM-dd} UTC.";
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or FormatException or CryptographicException or ArgumentException)
        {
            message = $"Verification failed: {ex.Message}";
            return false;
        }
    }

    public static string Serialize(LicenseFile file) => JsonSerializer.Serialize(file, JsonOptions);

    public static LicensePayload ReadPayload(LicenseFile file)
        => JsonSerializer.Deserialize<LicensePayload>(Convert.FromBase64String(file.Payload), JsonOptions)
           ?? throw new InvalidDataException("Signed payload is invalid.");

    public static void WriteLicense(string path, LicenseFile file)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, file, JsonOptions);
    }

    public static void WritePrivate(string path, string pem)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream)) writer.Write(pem);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
