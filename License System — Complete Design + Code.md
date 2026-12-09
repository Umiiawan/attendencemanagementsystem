# 🔐 License System — Complete Design + Code

Yeh **offline license system** hai jo har 6 mahine baad renew hona hai, HWID-bound, clock-tamper proof, aur restricted mode ke saath. Do alag hisse hain:

- **Vendor Tool** (aapke paas rehta hai) — license generate aur sign karta hai
- **Client Side** (customer ke system mein ship hota hai) — verify aur enforce karta hai

---

## 1. License File Format (JSON)

File extension: `.lic` — plain JSON, but signed:

```json
{
  "format": "attendance-license-v1",
  "payload": "<BASE64 of UTF-8 JSON payload bytes>",
  "signature": "<BASE64 of RSA-PSS signature over SHA256(payload_bytes)>",
  "keyId": "vendor-key-2026"
}
```

**Payload decoded** (jo base64 ke andar hai):

```json
{
  "licenseId": "550e8400-e29b-41d4-a716-446655440000",
  "hwid": "a3f2c8...64-hex-chars",
  "customer": { "name": "Acme Pvt Ltd", "email": "admin@acme.pk" },
  "issuedAt": "2026-01-01T00:00:00Z",
  "expiresAt": "2026-07-01T00:00:00Z",
  "graceDays": 7,
  "features": {
    "maxDevices": 10,
    "maxDoors": 5,
    "maxEmployees": 500,
    "accessControl": true,
    "advancedReports": true,
    "licenseTier": "professional"
  }
}
```

**Kyun base64 payload?** — JSON canonicalization ka masla avoid karne ke liye. Hum **raw bytes** sign karte hain, dobara serialize nahi karte. Signature 100% deterministic.

---

## 2. Vendor Side — Key Generation + License Creation

Yeh ek **separate console app** hai. Customer ko ship **nahi** hota. Aap apni machine par chalate hain.

```csharp
// ========== VendorTool/LicenseTool.cs ==========
using System.Security.Cryptography;
using System.Text.Json;

namespace VendorTool;

public class LicensePayload
{
    public Guid LicenseId { get; set; }
    public string Hwid { get; set; } = "";
    public CustomerInfo Customer { get; set; } = new();
    public DateTime IssuedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public int GraceDays { get; set; }
    public LicenseFeatures Features { get; set; } = new();
}

public class CustomerInfo { public string Name { get; set; } = ""; public string Email { get; set; } = ""; }

public class LicenseFeatures
{
    public int MaxDevices { get; set; }
    public int MaxDoors { get; set; }
    public int MaxEmployees { get; set; }
    public bool AccessControl { get; set; }
    public bool AdvancedReports { get; set; }
    public string LicenseTier { get; set; } = "standard";
}

public static class LicenseTool
{
    // -------- Step 1: Ek dafa keys generate karein (vendor only) --------
    public static void GenerateKeys(string privateKeyPath, string publicKeyPath)
    {
        using var rsa = RSA.Create(2048);
        File.WriteAllText(privateKeyPath, rsa.ExportPkcs8PrivateKeyPem());
        File.WriteAllText(publicKeyPath, rsa.ExportSubjectPublicKeyInfoPem());
        Console.WriteLine($"Private key → {privateKeyPath}  (KEEP SAFE, NEVER SHIP)");
        Console.WriteLine($"Public key  → {publicKeyPath}  (embed into client app)");
    }

    // -------- Step 2: Har customer ke liye naya license file --------
    public static void CreateLicense(
        string privateKeyPath,
        string hwid,
        string customerName,
        string customerEmail,
        int months,
        int graceDays,
        LicenseFeatures features,
        string outputPath)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(privateKeyPath));

        var payload = new LicensePayload
        {
            LicenseId = Guid.NewGuid(),
            Hwid = hwid.ToLowerInvariant(),
            Customer = new() { Name = customerName, Email = customerEmail },
            IssuedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddMonths(months),
            GraceDays = graceDays,
            Features = features
        };

        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        var signature = rsa.SignData(payloadBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);

        var licenseFile = new
        {
            format = "attendance-license-v1",
            payload = Convert.ToBase64String(payloadBytes),
            signature = Convert.ToBase64String(signature),
            keyId = "vendor-key-2026"
        };

        var json = JsonSerializer.Serialize(licenseFile, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(outputPath, json);
        Console.WriteLine($"✅ License written → {outputPath}");
        Console.WriteLine($"   Expires: {payload.ExpiresAt:yyyy-MM-dd} ({months} months)");
    }
}

// -------- Program.cs (CLI) --------
// Usage:
//   licensetool gen-keys
//   licensetool create --hwid=abc --customer="Acme" --email="a@b.pk" --months=6 --out=acme.lic
```

**Vendor workflow (aap):**
```bash
# One-time setup
dotnet run -- gen-keys
# → produces private.pem (never leave your machine) + public.pem (embed in client)

# Har renewal par (6 months)
dotnet run -- create \
  --hwid=<customer's hwid> \
  --customer="Acme Pvt Ltd" \
  --email="admin@acme.pk" \
  --months=6 \
  --out=acme-2026-07.lic
```

**Public key** ko client app mein embedded constant ke roop mein daalein (resource file mein — plain string bhi chalega):

```csharp
private static readonly string PublicKeyPem = @"-----BEGIN PUBLIC KEY-----
MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA...
-----END PUBLIC KEY-----";
```

---

## 3. Client Side — HWID Provider

```csharp
// ========== ClientApp/Licensing/HwidProvider.cs ==========
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ClientApp.Licensing;

public static class HwidProvider
{
    public static string GetHwid()
    {
        var parts = new List<string>();

        // 1. Primary MAC address (physical, non-loopback)
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            var mac = string.Join("", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")));
            if (!string.IsNullOrEmpty(mac)) { parts.Add(mac); break; } // first one only
        }

        // 2. System volume serial
        try
        {
            var drive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var sb = new StringBuilder(256);
            GetVolumeInformation(drive, null, 0, out var serial, out _, out _, sb, 256);
            parts.Add(serial.ToString("X8"));
        }
        catch { }

        // 3. CPU processor ID
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT ProcessorId FROM Win32_Processor");
            foreach (ManagementObject mo in searcher.Get())
            {
                var id = mo["ProcessorId"]?.ToString();
                if (!string.IsNullOrEmpty(id)) parts.Add(id);
            }
        }
        catch { }

        var raw = string.Join("|", parts);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetVolumeInformation(
        string root, StringBuilder volName, int volNameSize,
        out uint serial, out uint maxLen, out uint flags,
        StringBuilder fsName, int fsNameSize);
}
```

Dashboard mein yeh value dikhayein taake customer renewal ke waqt copy kar ke aapko bhej sake.

---

## 4. Client Side — Clock Tamper Guard

```csharp
// ========== ClientApp/Licensing/ClockGuard.cs ==========
using System.Security.Cryptography;
using System.Text;

namespace ClientApp.Licensing;

public class ClockGuard
{
    // Embedded HMAC key — defense in depth (not the primary security)
    private static readonly byte[] HmacKey = Convert.FromBase64String(
        "REPLACE_WITH_32_BYTE_RANDOM_BASE64_KEY");
    private const string FileName = ".sysmon.dat";
    private static readonly TimeSpan ToleratedSkew = TimeSpan.FromMinutes(5);

    private readonly string _filePath;

    public ClockGuard(string appBaseDir)
        => _filePath = Path.Combine(appBaseDir, FileName);

    public async Task<(bool tampered, DateTime lastSeen)> CheckAndUpdateAsync()
    {
        var now = DateTime.UtcNow;

        if (!File.Exists(_filePath))
        {
            await WriteAsync(now);
            return (false, now);
        }

        try
        {
            var content = await File.ReadAllTextAsync(_filePath);
            var parts = content.Split('.');
            if (parts.Length != 2) return (true, now);

            var expectedSig = ComputeHmac(parts[0]);
            if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(parts[1]),
                Encoding.UTF8.GetBytes(expectedSig)))
                return (true, now);

            var lastSeenStr = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0]));
            var lastSeen = DateTime.Parse(lastSeenStr, null, System.Globalization.DateTimeStyles.RoundtripKind);

            if (now < lastSeen.Subtract(ToleratedSkew))
                return (true, lastSeen); // clock went backward significantly

            await WriteAsync(now);
            return (false, lastSeen);
        }
        catch
        {
            return (true, now);
        }
    }

    private async Task WriteAsync(DateTime time)
    {
        var timeB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(time.ToString("O")));
        var sig = ComputeHmac(timeB64);
        await File.WriteAllTextAsync(_filePath, $"{timeB64}.{sig}");
    }

    private static string ComputeHmac(string data)
    {
        using var hmac = new HMACSHA256(HmacKey);
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(data)));
    }
}
```

**Backup tamper check:** `system_settings` table mein bhi `last_seen_at` store karein. Agar file aur DB dono disagree karein → tamper.

---

## 5. Client Side — License Service (Main Validator)

```csharp
// ========== ClientApp/Licensing/LicenseService.cs ==========
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace ClientApp.Licensing;

public enum LicenseStatus
{
    Valid, ExpiringSoon, InGrace, Expired, Invalid, Tampered, NoLicense
}

public record LicenseCheckResult(
    LicenseStatus Status,
    LicensePayload? Payload,
    string? Message,
    int DaysRemaining,
    bool IsReadOnly);

public class LicenseService
{
    private const int WarnDaysBeforeExpiry = 15;
    private const int DefaultGraceDays = 7;

    private static readonly string PublicKeyPem = @"-----BEGIN PUBLIC KEY-----
REPLACE_WITH_YOUR_PUBLIC_KEY_FROM_VENDOR_TOOL
-----END PUBLIC KEY-----";

    private static readonly JsonSerializerOptions JsonOpts =
        new() { PropertyNameCaseInsensitive = true };

    private readonly string _licensePath;
    private readonly ClockGuard _clockGuard;
    private readonly ILogger<LicenseService> _log;

    public LicenseService(string licensePath, ClockGuard clockGuard, ILogger<LicenseService> log)
    {
        _licensePath = licensePath;
        _clockGuard = clockGuard;
        _log = log;
    }

    public async Task<LicenseCheckResult> CheckAsync()
    {
        // 1. Clock tamper check first
        var (tampered, _) = await _clockGuard.CheckAndUpdateAsync();
        if (tampered)
            return new(LicenseStatus.Tampered, null,
                "System clock tampering detected. Please contact support.", 0, true);

        // 2. License file exists?
        if (!File.Exists(_licensePath))
            return new(LicenseStatus.NoLicense, null,
                "License file not found. Please import a valid license.", 0, true);

        // 3. Parse + verify signature
        LicensePayload payload;
        try { payload = LoadAndVerify(); }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "License verification failed");
            return new(LicenseStatus.Invalid, null, ex.Message, 0, true);
        }

        // 4. HWID match
        var hwid = HwidProvider.GetHwid();
        if (!string.Equals(hwid, payload.Hwid, StringComparison.OrdinalIgnoreCase))
            return new(LicenseStatus.Invalid, payload,
                "License is bound to a different machine (HWID mismatch).", 0, true);

        // 5. Expiry + grace
        var now = DateTime.UtcNow;
        var graceDays = payload.GraceDays > 0 ? payload.GraceDays : DefaultGraceDays;
        var graceEnd = payload.ExpiresAt.AddDays(graceDays);
        var daysLeft = (int)Math.Floor((payload.ExpiresAt - now).TotalDays);

        if (now < payload.ExpiresAt.AddDays(-WarnDaysBeforeExpiry))
            return new(LicenseStatus.Valid, payload, null, daysLeft, false);

        if (now < payload.ExpiresAt)
            return new(LicenseStatus.ExpiringSoon, payload,
                $"⚠️ License expires in {daysLeft} days. Please renew.", daysLeft, false);

        if (now < graceEnd)
        {
            var graceLeft = (int)Math.Ceiling((graceEnd - now).TotalDays);
            return new(LicenseStatus.InGrace, payload,
                $"⚠️ License expired. Grace period: {graceLeft} day(s) left.", 0, false);
        }

        return new(LicenseStatus.Expired, payload,
            "License expired. Limited mode active — contact vendor for renewal.", 0, true);
    }

    private LicensePayload LoadAndVerify()
    {
        var json = File.ReadAllText(_licensePath);
        using var doc = JsonDocument.Parse(json);

        var format = doc.RootElement.GetProperty("format").GetString();
        if (format != "attendance-license-v1")
            throw new Exception("Unknown license format.");

        var payloadB64 = doc.RootElement.GetProperty("payload").GetString()
            ?? throw new Exception("Missing payload.");
        var signatureB64 = doc.RootElement.GetProperty("signature").GetString()
            ?? throw new Exception("Missing signature.");

        var payloadBytes = Convert.FromBase64String(payloadB64);
        var signature = Convert.FromBase64String(signatureB64);

        using var rsa = RSA.Create();
        rsa.ImportFromPem(PublicKeyPem);

        bool ok = rsa.VerifyData(payloadBytes, signature,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        if (!ok) throw new Exception("License signature invalid.");

        return JsonSerializer.Deserialize<LicensePayload>(payloadBytes, JsonOpts)
            ?? throw new Exception("License payload empty.");
    }
}
```

---

## 6. License States & Enforcement

| State | Kab | System Behavior |
|-------|-----|-----------------|
| **Valid** | > 15 days before expiry | ✅ Full functionality |
| **ExpiringSoon** | ≤ 15 days before expiry | ✅ Full + yellow banner in dashboard |
| **InGrace** | Expired, ≤ 7 days | ✅ Full + red banner + daily admin prompt |
| **Expired** | Expired + grace over | ⚠️ **Restricted mode** (details below) |
| **Invalid** | Bad signature / HWID mismatch | ⚠️ Restricted mode + reason shown |
| **Tampered** | Clock went backward | ⚠️ Restricted mode + tamper alert logged |
| **NoLicense** | File missing | ⚠️ Restricted mode + import prompt |

### Restricted Mode — Kya Band Kya Chalta

**Chalta rahega (data safety):**
- ✅ Attendance logs device se pull karna
- ✅ Existing data view karna (dashboard read-only)
- ✅ Reports export karna (customer apna data nikal sake)
- ✅ License import (renewal ke liye)

**Band ho jayega (pressure point):**
- ❌ Naya device add karna / config change
- ❌ Naya employee enroll karna
- ❌ Access rules push karna
- ❌ Door unlock (manual)
- ❌ Employee/department edit

Yehi approach best hai — customer ka attendance data loss nahi hota, lekin naya kaam ruk jata hai. 6-month renewal ka natural pressure banta hai.

---

## 7. Renewal Workflow (End-to-End)

```
Day -15    : Dashboard banner: "License expires in 15 days"
Day  0     : Expiry. Grace period starts (banner red)
Day  7     : Grace ends → Restricted mode
Day  X     : Customer contacts vendor
              │
              ├─ Customer: Dashboard se HWID copy karta hai
              │            POST /api/v1/license/hwid → returns current HWID
              │            POST /api/v1/license/renewal-request → creates DB record
              │
              ├─ Vendor: License tool chalata hai
              │          licensetool create --hwid=<copied> --months=6 --out=acme.lic
              │
              ├─ Customer: Naya .lic file receive karta hai
              │            POST /api/v1/license/import (multipart)
              │
              └─ System: Naya license verify → status = Valid
                        Banner hat jata hai → full functionality restore
```

### API Endpoints (jo PRD mein already hain)

| Method | Endpoint | Role | Description |
|--------|----------|------|-------------|
| GET | `/license/status` | Any | Current state, days remaining, message |
| GET | `/license/hwid` | Admin | This machine's HWID (copy to renewal) |
| POST | `/license/import` | Admin | Upload new `.lic` file |
| POST | `/license/renewal-request` | Admin | Generate signed renewal request (HWID + timestamp) |
| GET | `/license/history` | Admin | Past license records |

### Renewal Request Payload (customer → vendor)

```json
{
  "hwid": "a3f2c8...",
  "currentLicenseId": "550e8400-...",
  "requestedAt": "2026-06-20T10:00:00Z",
  "customerName": "Acme Pvt Ltd",
  "notes": "Annual renewal"
}
```

Simple email/SMS ke zariye bhej dein, ya vendor ka tool import kare. Cyber security best practice: request ko bhi customer ke HMAC se sign kar dein taake vendor validate kar sake (optional).

---

## 8. Integration — `Program.cs` mein Wiring

```csharp
// Program.cs (client app — main API)
var appBaseDir = AppContext.BaseDirectory;
var licensePath = Path.Combine(appBaseDir, "license.lic");

builder.Services.AddSingleton(new ClockGuard(appBaseDir));
builder.Services.AddSingleton(sp =>
    new LicenseService(licensePath,
        sp.GetRequiredService<ClockGuard>(),
        sp.GetRequiredService<ILogger<LicenseService>>()));

// Middleware: har request par license check (except /license/*)
app.UseMiddleware<LicenseGuardMiddleware>();
```

```csharp
// LicenseGuardMiddleware.cs
public class LicenseGuardMiddleware
{
    private readonly RequestDelegate _next;
    private readonly LicenseService _license;

    public LicenseGuardMiddleware(RequestDelegate next, LicenseService license)
    { _next = next; _license = license; }

    public async Task InvokeAsync(HttpContext ctx)
    {
        // Allow license endpoints, login, and static files
        var path = ctx.Request.Path.Value ?? "";
        if (path.StartsWith("/api/v1/license") ||
            path.StartsWith("/api/v1/auth/login") ||
            path.StartsWith("/api/v1/reports/export"))
        {
            await _next(ctx);
            return;
        }

        var result = await _license.CheckAsync();

        if (result.IsReadOnly && IsWriteOperation(ctx.Request.Method, path))
        {
            ctx.Response.StatusCode = 402; // Payment Required
            await ctx.Response.WriteAsJsonAsync(new
            {
                error = "LICENSE_EXPIRED",
                message = result.Message,
                daysRemaining = result.DaysRemaining,
                upgradeUrl = "/license/import"
            });
            return;
        }

        ctx.Items["LicenseStatus"] = result.Status;
        ctx.Items["LicensePayload"] = result.Payload;

        await _next(ctx);
    }

    private static bool IsWriteOperation(string method, string path)
        => method is "POST" or "PUT" or "DELETE" or "PATCH"
           && !path.Contains("/attendance/recompute") // keep compute allowed
           && !path.Contains("/devices/")             // punch pull stays allowed — see below
           && !path.Contains("/door-events/alarms");
}
```

⚠️ **Exception:** punch **pull** ko allow karein even in restricted mode (`/devices/:id/pull-logs`). Data capture band nahi hona chahiye. Aap chahein to whitelist karein.

---

## 9. Security Notes (Kya Kya Dhyan Rakhein)

1. **Private key kabhi ship na karein** — sirf vendor machine par, USB/vault mein backup.
2. **Public key binary mein embed** — but obfuscate via resource file, plain string mein na rakhein (extra layer).
3. **HMAC key** binary mein hi hota hai — isliye clock guard "defense in depth" hai, primary security RSA signature hai. Attacker binary patch karega to file tamper ho sakti hai — but RSA verify bina public key patch kiye nahi bypass ho sakta.
4. **DB backup** — license metadata (last_seen, current_license_id) `system_settings` mein store karein, clock guard ka secondary check.
5. **Key rotation** — `keyId` field future mein multiple public keys support kar sakta hai (`vendor-key-2026` → `vendor-key-2027`).
6. **HWID stability** — agar NIC change ho jaye to HWID change ho jayega. Business decision: aap "renewal = new HWID" allow karein, ya grace mechanism dein. Simplest: renew karte waqt HWID update ho jayegi automatically.
7. **License file corrupt ho to** — `Invalid` state, restricted mode + import prompt. Never crash.

---

## 10. Testing Checklist

- [ ] Fresh install, no license → `NoLicense` state, restricted mode
- [ ] Valid license import → full function
- [ ] License 10 days before expiry → `ExpiringSoon` banner
- [ ] License 3 days past expiry → `InGrace` (full function, red banner)
- [ ] License 8 days past expiry → `Expired` (restricted mode)
- [ ] Clock 3 months backward set karein → `Tampered` state
- [ ] Different HWID par license copy karein → `Invalid`
- [ ] License file ka ek byte change karein → `Invalid` (signature fail)
- [ ] Renewal: import new license with future date → back to `Valid`

---

