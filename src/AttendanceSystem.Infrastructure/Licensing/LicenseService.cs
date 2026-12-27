using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs.Licensing;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.Licensing;

public sealed class LicenseService(AppDbContext db, IConfiguration config, IAuditService audit, ILogger<LicenseService> logger)
    : ILicenseService, ILicenseManagementService
{
    private readonly string _hwid = BuildHardwareId(config);
    private string ProductName => string.IsNullOrWhiteSpace(config["License:ProductName"]) ? "Attendance System" : config["License:ProductName"]!.Trim();
    private int WarningDays => int.TryParse(config["License:WarningDays"], out var days) ? Math.Clamp(days, 0, 365) : 15;
    /// <summary>Owner-approved grace period. The default preserves the existing seven days.</summary>
    private int SubscriptionGraceDays => int.TryParse(config["License:GraceDays"], out var days) ? Math.Clamp(days, 0, 3650) : 7;

    public async Task<LicenseStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var seal = await LicenseIntegritySeal.ForDatabaseAsync(config, db, cancellationToken);
        if (!seal.Enabled) return await GetStatusCoreAsync(null, cancellationToken);
        await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        await LicenseIntegritySeal.LockAsync(db, cancellationToken);
        var snapshot = await LicenseIntegritySeal.CaptureAsync(db, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var verified = seal.Verify(snapshot, _hwid, now);
        if (!verified.Valid)
            return Status(verified.ClockRollback ? "ClockRollback" : "IntegrityInvalid", 0, true,
                "License integrity or local clock validation failed. Contact the software owner.");
        try { seal.Observe(verified, now); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        { return Status("IntegrityInvalid", 0, true, "License integrity state could not be updated. Contact the software owner."); }
        var result = await GetStatusCoreAsync(snapshot, cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private async Task<LicenseStatus> GetStatusCoreAsync(LicenseIntegritySeal.Snapshot? snapshot, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var lastObserved = await db.InstallationStates.AsNoTracking().Where(x => x.Id == 1)
            .Select(x => x.LastObservedUtc).SingleOrDefaultAsync(cancellationToken);
        if (lastObserved is not null && now < lastObserved.Value.AddMinutes(-5))
            return Status("ClockRollback", 0, true, "The system clock moved backwards. Verify the local server time before re-enabling write operations.");

        if (db.Database.IsRelational())
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO installation_state (id,last_observed_utc) VALUES (1,{now}) ON CONFLICT (id) DO UPDATE SET last_observed_utc = GREATEST(installation_state.last_observed_utc, EXCLUDED.last_observed_utc)", cancellationToken);
        else
        {
            var clockState = await db.InstallationStates.SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
            if (clockState is null) db.InstallationStates.Add(new AppInstallationState { Id = 1, LastObservedUtc = now });
            else if (clockState.LastObservedUtc is null || clockState.LastObservedUtc < now) clockState.LastObservedUtc = now;
            await db.SaveChangesAsync(cancellationToken);
        }

        var license = snapshot is null ? await db.Licenses.AsNoTracking().Where(x => x.Status == "active")
            .OrderByDescending(x => x.ActivatedAt).FirstOrDefaultAsync(cancellationToken)
            : snapshot.Licenses.Where(x => x.Status == "active").OrderByDescending(x => x.ActivatedAt).FirstOrDefault();
        if (license is not null && !string.Equals(license.Hwid, _hwid, StringComparison.OrdinalIgnoreCase))
            license = null;
        var subscription = snapshot is null ? await db.Subscriptions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, cancellationToken)
            : snapshot.Subscriptions.SingleOrDefault(x => x.Id == 1);

        if (license is null && subscription is null)
            return Status("NoLicense", 0, true, "No active license or owner subscription is installed for this machine.");

        // Signed licenses remain valid; the owner subscription applies when it runs later than the signed license.
        if (subscription is not null && (license is null || subscription.ExpiresAt >= license.ExpiresAt))
        {
            var company = await db.Settings.AsNoTracking().Where(x => x.Key == "CompanyName")
                .Select(x => x.Value).FirstOrDefaultAsync(cancellationToken);
            return Compute("Subscription", subscription.ExpiresAt, SubscriptionGraceDays, subscription.ActivatedAt,
                now, hasSubscription: true, customerName: string.IsNullOrWhiteSpace(company) ? null : company);
        }

        var validityStart = license!.ValidityStart == default ? license.IssuedAt : license.ValidityStart;
        return Compute("License", license.ExpiresAt, license.GraceDays, validityStart, now, hasSubscription: false,
            customerName: license.CustomerName, license: license);
    }

    private LicenseStatus Compute(string label, DateTimeOffset expiresAt, int graceDays, DateTimeOffset validityStart,
        DateTimeOffset now, bool hasSubscription, string? customerName, AppLicense? license = null, DateTimeOffset? issuedAt = null)
    {
        var readOnly = true;
        if (expiresAt > now)
        {
            var days = (int)Math.Ceiling((expiresAt - now).TotalDays);
            var message = days <= WarningDays
                ? $"{label} expires in {days} day(s) on {expiresAt:yyyy-MM-dd}. Renew the subscription before expiry."
                : null;
            return Status("Active", days, false, message, license, validityStart, expiresAt, customerName, hasSubscription, issuedAt);
        }
        if (now <= expiresAt.AddDays(graceDays))
            return Status("Grace", 0, false,
                $"{label} expired on {expiresAt:yyyy-MM-dd}; the {graceDays}-day grace period is active. Renew the subscription now.",
                license, validityStart, expiresAt, customerName, hasSubscription, issuedAt);
        return Status("Expired", 0, readOnly,
            "The subscription has expired and its grace period has ended. Reports, backups, attendance ingestion and renewal remain available; management writes and door commands are disabled.",
            license, validityStart, expiresAt, customerName, hasSubscription, issuedAt);
    }

    private LicenseStatus Status(string status, int days, bool readOnly, string? message, AppLicense? license = null,
        DateTimeOffset? validityStart = null, DateTimeOffset? expiresAt = null, string? customerName = null,
        bool hasSubscription = false, DateTimeOffset? issuedAt = null)
        => new(status, days, readOnly, message,
            issuedAt ?? license?.IssuedAt, validityStart ?? license?.ValidityStart, expiresAt ?? license?.ExpiresAt,
            customerName ?? license?.CustomerName,
            string.IsNullOrWhiteSpace(license?.ProductName) ? ProductName : license!.ProductName,
            license?.GraceDays ?? SubscriptionGraceDays, WarningDays, hasSubscription);

    public Task<string> GetHardwareIdAsync(CancellationToken ct) => Task.FromResult(_hwid);

    public async Task<IReadOnlyList<LicenseHistoryDto>> GetHistoryAsync(CancellationToken ct)
        => await db.Licenses.AsNoTracking().OrderByDescending(x => x.ActivatedAt)
            .Select(x => new LicenseHistoryDto(x.Id, x.Hwid, x.IssuedAt, x.ExpiresAt, x.Status, x.ActivatedAt,
                x.ProductName, x.ValidityStart, x.CustomerName)).ToListAsync(ct);

    public async Task<RenewalRequestFile> GetRenewalRequestAsync(Guid id, CancellationToken ct)
    {
        var row = await db.RenewalRequests.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Renewal request was not found.");
        var active = await db.Licenses.AsNoTracking().Where(x => x.Status == "active")
            .OrderByDescending(x => x.ActivatedAt).FirstOrDefaultAsync(ct);
        return new RenewalRequestFile(row.Id, row.Hwid, row.CustomerName ?? string.Empty, row.Notes, row.RequestedAt, row.Status,
            typeof(LicenseService).Assembly.GetName().Version?.ToString() ?? "1.0.0",
            active?.CustomerEmail, string.IsNullOrWhiteSpace(active?.ProductName) ? ProductName : active!.ProductName, active?.ExpiresAt);
    }

    public async Task<LicenseImportResult> ImportAsync(Stream stream, CancellationToken ct)
    {
        var publicKey = config["License:PublicKeyPem"];
        if (string.IsNullOrWhiteSpace(publicKey)) throw new LicenseConfigurationException("License:PublicKeyPem is not configured.");
        var envelope = await JsonSerializer.DeserializeAsync<LicenseEnvelope>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct)
            ?? throw new InvalidDataException("License file is empty or invalid.");
        if (!string.Equals(envelope.Format, "attendance-license-v1", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(envelope.Payload) || string.IsNullOrWhiteSpace(envelope.Signature))
            throw new InvalidDataException("License file format is invalid.");
        byte[] payloadBytes, sig;
        try { payloadBytes = Convert.FromBase64String(envelope.Payload); sig = Convert.FromBase64String(envelope.Signature); }
        catch (FormatException ex) { throw new InvalidDataException("License payload or signature is not valid base64.", ex); }
        using var rsa = RSA.Create(); rsa.ImportFromPem(publicKey);
        if (!rsa.VerifyData(payloadBytes, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new InvalidDataException("License signature validation failed.");
        var payload = JsonSerializer.Deserialize<LicensePayload>(payloadBytes, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("License payload is invalid.");
        var licenseHwid = payload.Hwid ?? throw new InvalidDataException("License hardware ID is missing.");
        var validityStart = payload.ValidityStart ?? payload.IssuedAt;
        var productName = string.IsNullOrWhiteSpace(payload.ProductName) ? ProductName : payload.ProductName.Trim();
        if (payload.LicenseId == Guid.Empty || !System.Text.RegularExpressions.Regex.IsMatch(licenseHwid, "^[A-Fa-f0-9]{64}$")
            || payload.Customer is null || string.IsNullOrWhiteSpace(payload.Customer.Name) || string.IsNullOrWhiteSpace(payload.Customer.Email)
            || payload.GraceDays is < 0 or > 3650 || payload.ExpiresAt <= payload.IssuedAt
            || payload.IssuedAt > DateTime.UtcNow.AddDays(1)
            || validityStart > DateTime.UtcNow.AddDays(1)
            || payload.ExpiresAt > validityStart.AddMonths(6))
            throw new InvalidDataException("License payload fields, product name or validity dates are invalid.");
        var customer = payload.Customer ?? throw new InvalidDataException("License customer details are missing.");
        if (!System.Net.Mail.MailAddress.TryCreate(customer.Email, out _)) throw new InvalidDataException("License customer email is invalid.");
        if (payload.ExpiresAt.AddDays(payload.GraceDays) <= DateTime.UtcNow)
            throw new InvalidDataException("License has already expired; an expired license cannot replace the active license.");
        if (!string.Equals(licenseHwid, _hwid, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("License was issued for a different hardware ID.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var seal = await LicenseIntegritySeal.ForDatabaseAsync(config, db, ct);
        await LicenseIntegritySeal.LockAsync(db, ct);
        var verified = seal.Enabled ? seal.Verify(await LicenseIntegritySeal.CaptureAsync(db, ct), _hwid, DateTimeOffset.UtcNow) : new LicenseIntegritySeal.Verification(true, false, null);
        if (!verified.Valid) throw new LicenseConfigurationException("License integrity validation failed; contact the software owner.");
        if (await db.Licenses.AnyAsync(x => x.Id == payload.LicenseId, ct))
            throw new InvalidDataException("This license ID has already been imported.");
        foreach (var old in await db.Licenses.Where(x => x.Status == "active").ToListAsync(ct)) old.Status = "superseded";
        var license = new AppLicense
        {
            Id = payload.LicenseId, Hwid = licenseHwid.ToLowerInvariant(),
            IssuedAt = DateTime.SpecifyKind(payload.IssuedAt, DateTimeKind.Utc),
            ValidityStart = DateTime.SpecifyKind(validityStart, DateTimeKind.Utc),
            ExpiresAt = DateTime.SpecifyKind(payload.ExpiresAt, DateTimeKind.Utc),
            GraceDays = payload.GraceDays, ProductName = productName,
            CustomerName = customer.Name, CustomerEmail = customer.Email, KeyId = envelope.KeyId ?? "",
            Features = payload.Features.ValueKind == JsonValueKind.Undefined ? "{}" : payload.Features.GetRawText(),
            Signature = envelope.Signature, Status = "active", ActivatedAt = DateTimeOffset.UtcNow
        };
        db.Licenses.Add(license);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("license.import", "License", license.Id,
            new { license.IssuedAt, license.ValidityStart, license.ExpiresAt, license.Hwid, license.CustomerName, license.ProductName }, ct);
        if (seal.Enabled) seal.CommitAuthorizedMutation(verified, await LicenseIntegritySeal.CaptureAsync(db, ct), _hwid, DateTimeOffset.UtcNow);
        await tx.CommitAsync(ct);
        var status = license.ExpiresAt <= DateTimeOffset.UtcNow ? "Grace" : "Active";
        return new(true, status, license.ExpiresAt, _hwid);
    }

    public async Task<RenewalRequestResult> RequestRenewalAsync(string customerName, string? notes, CancellationToken ct)
    {
        var row = new AppRenewalRequest { Id = Guid.NewGuid(), Hwid = _hwid, RequestedAt = DateTimeOffset.UtcNow, Status = "pending", CustomerName = customerName.Trim(), Notes = notes?.Trim() };
        db.RenewalRequests.Add(row); await db.SaveChangesAsync(ct);
        try { await audit.LogAsync("license.renewal-request", "RenewalRequest", row.Id, new { row.Hwid, row.CustomerName, row.Notes }, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { logger.LogError(ex, "Failed to audit license renewal request {RequestId}", row.Id); }
        return new(row.Id, row.Status, row.RequestedAt);
    }

    private static string BuildHardwareId(IConfiguration c)
    {
        var configured = c["License:HardwareId"];
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim().ToLowerInvariant();
        var parts = new List<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == OperationalStatus.Up && x.NetworkInterfaceType != NetworkInterfaceType.Loopback).OrderBy(x => x.Id, StringComparer.Ordinal))
        {
            var mac = Convert.ToHexString(nic.GetPhysicalAddress().GetAddressBytes());
            if (mac.Length > 0) { parts.Add(mac); break; }
        }
        try { if (OperatingSystem.IsWindows()) { var drive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\"; if (GetVolumeInformation(drive, null, 0, out var serial, out _, out _, null, 0)) parts.Add(serial.ToString("X8")); } } catch (Exception) { }
        try { if (OperatingSystem.IsWindows()) { using var searcher = new ManagementObjectSearcher("SELECT ProcessorId FROM Win32_Processor"); foreach (ManagementObject item in searcher.Get()) { var id = item["ProcessorId"]?.ToString(); if (!string.IsNullOrWhiteSpace(id)) { parts.Add(id); break; } } } } catch (ManagementException) { } catch (PlatformNotSupportedException) { }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", parts)))).ToLowerInvariant();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)] private static extern bool GetVolumeInformation(string root, StringBuilder? volumeName, int volumeNameSize, out uint serial, out uint maxComponentLength, out uint fileSystemFlags, StringBuilder? fileSystemName, int fileSystemNameSize);
    public sealed record LicenseEnvelope(string Format, string Payload, string Signature, string? KeyId);
    public sealed record LicenseCustomer(string Name, string Email);
    public sealed record LicensePayload(Guid LicenseId, string Hwid, LicenseCustomer Customer, DateTime IssuedAt, DateTime ExpiresAt, int GraceDays, JsonElement Features, string? ProductName = null, DateTime? ValidityStart = null);
}
