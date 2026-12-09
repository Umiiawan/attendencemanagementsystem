using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Infrastructure.Licensing;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.VendorTool;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace AttendanceSystem.IntegrationTests.Postgres;

/// <summary>Sprint E commercial licensing: six-month term, product/validity fields, warnings, grace, expiry,
/// wrong-machine and signature rejection, vendor-generated acceptance and restart persistence.</summary>
public sealed class SprintECommercialLicenseTests(SprintBFixture fixture) : IClassFixture<SprintBFixture>
{
    [Fact(Timeout = 120000)]
    public async Task SixMonthVendorLicense_ActivatesAndSurvivesRestart()
    {
        if (!fixture.Enabled) return;
        using var rsa = RSA.Create(2048);
        var hwid = NewHwid();
        await using var db = fixture.NewContext();
        var service = Service(db, hwid, rsa.ExportSubjectPublicKeyInfoPem());
        var issued = DateTime.UtcNow;
        var file = Envelope(rsa, Guid.NewGuid(), hwid, issued, issued.AddMonths(6), 7, "Acme Pvt Ltd", "Attendance System");
        var result = await service.ImportAsync(Stream(file), default);
        Assert.True(result.Imported);

        var status = await service.GetStatusAsync();
        Assert.Equal("Active", status.Status);
        Assert.Equal("Attendance System", status.ProductName);
        Assert.Equal("Acme Pvt Ltd", status.CustomerName);
        Assert.NotNull(status.ValidityStart);
        Assert.InRange(status.DaysRemaining, 180, 184);
        Assert.NotNull(status.ExpiresAt);

        var row = await db.Licenses.AsNoTracking().SingleAsync(x => x.Hwid == hwid && x.Status == "active");
        Assert.Equal("Attendance System", row.ProductName);
        Assert.Equal(issued.Date, row.ValidityStart.Date);

        await using var restartedDb = fixture.NewContext();
        var restarted = Service(restartedDb, hwid, rsa.ExportSubjectPublicKeyInfoPem());
        var persisted = await restarted.GetStatusAsync();
        Assert.Equal("Active", persisted.Status);
        Assert.Equal(row.Id, await restartedDb.Licenses.Where(x => x.Status == "active" && x.Hwid == hwid).Select(x => x.Id).SingleAsync());
    }

    [Fact(Timeout = 120000)]
    public async Task WrongMachineAndInvalidSignature_AreRejected_AndDoNotReplaceActive()
    {
        if (!fixture.Enabled) return;
        using var rsa = RSA.Create(2048);
        var hwid = NewHwid();
        await using var db = fixture.NewContext();
        var service = Service(db, hwid, rsa.ExportSubjectPublicKeyInfoPem());
        var issued = DateTime.UtcNow;
        var original = Envelope(rsa, Guid.NewGuid(), hwid, issued, issued.AddMonths(6), 7, "Acme", "Attendance System");
        await service.ImportAsync(Stream(original), default);
        var activeId = await db.Licenses.Where(x => x.Status == "active" && x.Hwid == hwid).Select(x => x.Id).SingleAsync();

        var wrongMachine = Envelope(rsa, Guid.NewGuid(), NewHwid(), issued, issued.AddMonths(6), 7, "Other", "Attendance System");
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(Stream(wrongMachine), default));

        var tampered = original with { Signature = Convert.ToBase64String(RandomNumberGenerator.GetBytes(256)) };
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(Stream(tampered), default));

        Assert.Equal(activeId, await db.Licenses.Where(x => x.Status == "active" && x.Hwid == hwid).Select(x => x.Id).SingleAsync());
        var status = await service.GetStatusAsync();
        Assert.Equal("Active", status.Status);
        Assert.Equal("Acme", status.CustomerName);
    }

    [Fact(Timeout = 120000)]
    public async Task Warning_Grace_Expiry_AndClockRollback_AreReported()
    {
        if (!fixture.Enabled) return;
        using var rsa = RSA.Create(2048);
        var hwid = NewHwid();
        await using var db = fixture.NewContext();
        var service = Service(db, hwid, rsa.ExportSubjectPublicKeyInfoPem());
        var now = DateTime.UtcNow;

        await service.ImportAsync(Stream(Envelope(rsa, Guid.NewGuid(), hwid, now, now.AddDays(10), 7, "Warning Co", "Attendance System")), default);
        var warning = await service.GetStatusAsync();
        Assert.Equal("Active", warning.Status);
        Assert.Equal(10, warning.DaysRemaining);
        Assert.Equal(15, warning.WarningDays);
        Assert.Contains("10 day", warning.Message);

        var row = await db.Licenses.SingleAsync(x => x.Status == "active" && x.Hwid == hwid);
        row.ExpiresAt = DateTimeOffset.UtcNow.AddDays(-3);
        row.GraceDays = 7;
        await db.SaveChangesAsync();
        var grace = await service.GetStatusAsync();
        Assert.Equal("Grace", grace.Status);
        Assert.False(grace.IsReadOnly);
        Assert.Contains("grace", grace.Message, StringComparison.OrdinalIgnoreCase);

        row.ExpiresAt = DateTimeOffset.UtcNow.AddDays(-10);
        await db.SaveChangesAsync();
        var expired = await service.GetStatusAsync();
        Assert.Equal("Expired", expired.Status);
        Assert.True(expired.IsReadOnly);
        Assert.Contains("Reports", expired.Message);

        var state = await db.InstallationStates.SingleAsync(x => x.Id == 1);
        state.LastObservedUtc = DateTimeOffset.UtcNow.AddMinutes(30);
        await db.SaveChangesAsync();
        var rollback = await service.GetStatusAsync();
        Assert.Equal("ClockRollback", rollback.Status);
        Assert.True(rollback.IsReadOnly);
        state.LastObservedUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
    }

    [Fact(Timeout = 120000)]
    public async Task LicenseTermLongerThanSevenMonths_IsRejected()
    {
        if (!fixture.Enabled) return;
        using var rsa = RSA.Create(2048);
        var hwid = NewHwid();
        await using var db = fixture.NewContext();
        var service = Service(db, hwid, rsa.ExportSubjectPublicKeyInfoPem());
        var now = DateTime.UtcNow;
        var tooLong = Envelope(rsa, Guid.NewGuid(), hwid, now, now.AddMonths(8), 7, "Too Long", "Attendance System");
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(Stream(tooLong), default));
    }

    private static LicenseService Service(AppDbContext db, string hwid, string publicKey)
        => new(db, new StubConfig(hwid, publicKey), new NullAudit(), NullLogger<LicenseService>.Instance);

    private static MemoryStream Stream(LicenseFile file)
        => new(JsonSerializer.SerializeToUtf8Bytes(file, LicenseSigner.JsonOptions));

    private static LicenseFile Envelope(RSA rsa, Guid id, string hwid, DateTime issued, DateTime expires, int grace,
        string customer, string product)
    {
        var payload = new LicensePayload(id, hwid, new CustomerInfo(customer, "customer@example.test"), issued, expires, grace,
            new LicenseFeatures(10, 5, 500, true, true, "commercial"), product, issued);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, LicenseSigner.JsonOptions);
        var signature = rsa.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        return new LicenseFile("attendance-license-v1", Convert.ToBase64String(bytes), Convert.ToBase64String(signature), "test-key");
    }

    private static string NewHwid()
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Guid.NewGuid().ToString()))).ToLowerInvariant();

    private sealed class NullAudit : IAuditService
    {
        public Task LogAsync(string action, string entityType, Guid? entityId, object? details, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class StubConfig(string hwid, string publicKey) : IConfiguration
    {
        public string? this[string key] { get => key switch { "License:PublicKeyPem" => publicKey, "License:HardwareId" => hwid, "License:ProductName" => "Attendance System", "License:WarningDays" => "15", _ => null }; set { } }
        public IEnumerable<IConfigurationSection> GetChildren() => [];
        public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);
        public IConfigurationSection GetSection(string key) => null!;
    }
}
