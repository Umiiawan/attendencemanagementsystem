using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Infrastructure.Licensing;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.IntegrationTests.Postgres;

public sealed class SprintBLicenseTests(SprintBFixture fixture) : IClassFixture<SprintBFixture>
{
    private const string Hwid = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";

    [Fact(Timeout = 90000)]
    public async Task InvalidImports_NeverReplaceActiveLicense_AndValidRenewalDoes()
    {
        if (!fixture.Enabled) return;
        using var rsa = RSA.Create(2048);
        var config = new StubConfig(rsa.ExportSubjectPublicKeyInfoPem());
        await using var db = fixture.NewContext();
        var service = new LicenseService(db, config, new NullAudit(), NullLogger<LicenseService>.Instance);

        var original = Envelope(rsa, Guid.NewGuid(), Hwid, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(180), 7);
        var imported = await service.ImportAsync(Stream(original), default);
        Assert.True(imported.Imported);
        Assert.Equal("Active", (await service.GetStatusAsync()).Status);
        var activeId = await db.Licenses.Where(x => x.Status == "active").Select(x => x.Id).SingleAsync();

        // 1. invalid signature
        var tampered = original with { Signature = Convert.ToBase64String(RandomNumberGenerator.GetBytes(256)) };
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(Stream(tampered), default));
        Assert.Equal(activeId, await ActiveId(db));
        Assert.Equal("Active", (await service.GetStatusAsync()).Status);

        // 2. wrong HWID
        var wrongHwid = Envelope(rsa, Guid.NewGuid(), new string('d', 64), DateTime.UtcNow, DateTime.UtcNow.AddDays(180), 7);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(Stream(wrongHwid), default));
        Assert.Equal(activeId, await ActiveId(db));

        // 3. expired license (valid signature) must not replace the active one
        var expired = Envelope(rsa, Guid.NewGuid(), Hwid, DateTime.UtcNow.AddDays(-40), DateTime.UtcNow.AddDays(-5), 0);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(Stream(expired), default));
        Assert.Equal(activeId, await ActiveId(db));
        Assert.Equal("Active", (await service.GetStatusAsync()).Status);

        // 4. valid renewal replaces the active license
        var renewal = Envelope(rsa, Guid.NewGuid(), Hwid, DateTime.UtcNow, DateTime.UtcNow.AddDays(180), 7);
        var renewed = await service.ImportAsync(Stream(renewal), default);
        Assert.True(renewed.Imported);
        Assert.NotEqual(activeId, await ActiveId(db));
        Assert.Equal("superseded", await db.Licenses.Where(x => x.Id == activeId).Select(x => x.Status).SingleAsync());
        Assert.Equal("Active", (await service.GetStatusAsync()).Status);

        // 5. state survives a "restart" (new context + new service instance)
        await using var restartedDb = fixture.NewContext();
        var restarted = new LicenseService(restartedDb, config, new NullAudit(), NullLogger<LicenseService>.Instance);
        var status = await restarted.GetStatusAsync();
        Assert.Equal("Active", status.Status);
        Assert.Equal(await ActiveId(db), await ActiveId(restartedDb));
    }

    private static async Task<Guid> ActiveId(AppDbContext db)
        => await db.Licenses.Where(x => x.Status == "active").Select(x => x.Id).SingleAsync();

    private static MemoryStream Stream(LicenseEnvelope envelope)
        => new(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope)));

    private sealed record LicenseEnvelope(string Format, string Payload, string Signature, string? KeyId);
    private sealed record Payload(Guid LicenseId, string Hwid, Customer Customer, DateTime IssuedAt, DateTime ExpiresAt, int GraceDays, JsonElement Features, string? ProductName = null, DateTime? ValidityStart = null);
    private sealed record Customer(string Name, string Email);

    private static LicenseEnvelope Envelope(RSA rsa, Guid id, string hwid, DateTime issued, DateTime expires, int grace)
    {
        var payload = new Payload(id, hwid, new Customer("Sprint B Customer", "sprintb@example.test"), issued, expires, grace, JsonDocument.Parse("{}").RootElement, "Attendance System", issued);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var signature = rsa.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        return new("attendance-license-v1", Convert.ToBase64String(bytes), Convert.ToBase64String(signature), "test-key");
    }

    private sealed class NullAudit : IAuditService
    { public Task LogAsync(string action, string entityType, Guid? entityId, object? details, CancellationToken cancellationToken) => Task.CompletedTask; }

    private sealed class StubConfig(string publicKey) : IConfiguration
    {
        public string? this[string key] { get => key == "License:PublicKeyPem" ? publicKey : key == "License:HardwareId" ? Hwid : null; set { } }
        public IEnumerable<IConfigurationSection> GetChildren() => [];
        public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);
        public IConfigurationSection GetSection(string key) => null!;
    }
}
