using System.Security.Cryptography;
using System.Text.Json;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Infrastructure.Licensing;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.UnitTests.Security;

public sealed class H127AProtectionTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "h127a-" + Guid.NewGuid().ToString("N"));
    private const string Hwid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    public H127AProtectionTests() => ProtectedKeyFile.PreparePrivateDirectory(root);
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    private string Folder(string name)
    {
        var p = Path.Combine(root, name); ProtectedKeyFile.PreparePrivateDirectory(p); return p;
    }
    private IConfiguration Config(bool enabled = true, string? hwid = null, string? publicKey = null)
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["License:IntegrityRequired"] = enabled.ToString(),
            ["License:OwnerCredentialHashPath"] = Path.Combine(root, "owner.hash"),
            ["License:HardwareId"] = hwid ?? Hwid,
            ["License:PublicKeyPem"] = publicKey
        }).Build();
    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
    private static LicenseService Lic(AppDbContext db, IConfiguration config)
        => new(db, config, new Audit(), NullLogger<LicenseService>.Instance);
    private sealed class Audit : IAuditService
    { public Task LogAsync(string action, string entityType, Guid? entityId, object? details, CancellationToken cancellationToken) => Task.CompletedTask; }

    [Fact]
    public async Task EncryptedPairRoundTripAndExternalRecoveryKey()
    {
        var keys = Folder("keys"); var p = Path.Combine(keys, "backup.key");
        ProtectedKeyFile.Provision(p);
        var key = ProtectedKeyFile.Read(p);
        var database = Path.Combine(root, "input.dump"); var media = Path.Combine(root, "input.zip");
        await File.WriteAllBytesAsync(database, RandomNumberGenerator.GetBytes(2 * 1024 * 1024 + 19));
        await File.WriteAllBytesAsync(media, RandomNumberGenerator.GetBytes(1024 * 1024 + 123));
        var archive = Path.Combine(root, "test.dump.enc");
        try
        {
            await EncryptedBackup.EncryptAsync(database, media, archive, key);
            Assert.True(EncryptedBackup.HasMagic(archive));
            var replacementKey = Path.Combine(Folder("external"), "recovery.key");
            using (var f = ProtectedKeyFile.CreatePrivate(replacementKey)) f.Write(File.ReadAllBytes(p));
            var recovered = ProtectedKeyFile.Read(replacementKey);
            File.Delete(p); // simulate loss of installation key, never regenerate on read
            Assert.ThrowsAny<IOException>(() => ProtectedKeyFile.Read(p));
            var target = Folder("replacement");
            Assert.True(await EncryptedBackup.DecryptAsync(archive, target, recovered));
            Assert.Equal(await File.ReadAllBytesAsync(database), await File.ReadAllBytesAsync(Path.Combine(target, EncryptedBackup.DumpName)));
            Assert.Equal(await File.ReadAllBytesAsync(media), await File.ReadAllBytesAsync(Path.Combine(target, EncryptedBackup.DumpName + ".assets.zip")));
            CryptographicOperations.ZeroMemory(recovered);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    [Theory]
    [InlineData("wrong-key")]
    [InlineData("header")]
    [InlineData("cipher")]
    [InlineData("terminal")]
    [InlineData("truncated")]
    [InlineData("trailing")]
    public async Task TamperedOrWrongKeyRejectedWithoutPublishedPlaintext(string mode)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var dump = Path.Combine(root, "input"); await File.WriteAllBytesAsync(dump, RandomNumberGenerator.GetBytes(4096));
        var archive = Path.Combine(root, "archive");
        await EncryptedBackup.EncryptAsync(dump, null, archive, key);
        var bytes = await File.ReadAllBytesAsync(archive);
        switch (mode)
        {
            case "wrong-key": key[0] ^= 1; break;
            case "header": bytes[8] ^= 1; break;
            case "cipher": bytes[100] ^= 1; break;
            case "terminal": bytes[^1] ^= 1; break;
            case "truncated": bytes = bytes[..^1]; break;
            case "trailing": bytes = [..bytes, 0]; break;
        }
        await File.WriteAllBytesAsync(archive, bytes);
        var target = Folder("target");
        var exception = await Record.ExceptionAsync(() => EncryptedBackup.DecryptAsync(archive, target, key));
        Assert.True(exception is CryptographicException or InvalidDataException or EndOfStreamException);
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        CryptographicOperations.ZeroMemory(key);
    }

    [Fact]
    public async Task CancelledOperationsLeaveNoOutputAndExistingKeyCannotBeOverwritten()
    {
        var keyPath = Path.Combine(Folder("keys"), "key");
        ProtectedKeyFile.Provision(keyPath); var key = ProtectedKeyFile.Read(keyPath);
        Assert.ThrowsAny<IOException>(() => ProtectedKeyFile.Provision(keyPath));
        Assert.Equal(key, ProtectedKeyFile.Read(keyPath));
        Assert.Throws<IOException>(() => ProtectedKeyFile.RequireSeparateKey(keyPath, root));
        var dump = Path.Combine(root, "dump"); await File.WriteAllBytesAsync(dump, [1,2,3]);
        var archive = Path.Combine(root, "archive");
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => EncryptedBackup.EncryptAsync(dump, null, archive, key, canceled.Token));
        Assert.False(File.Exists(archive));
        await EncryptedBackup.EncryptAsync(dump, null, archive, key);
        var target = Folder("target");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => EncryptedBackup.DecryptAsync(archive, target, key, canceled.Token));
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        Assert.False(await EncryptedBackup.DecryptAsync(archive, target, key));
        Assert.Equal(new byte[]{1,2,3}, await File.ReadAllBytesAsync(Path.Combine(target, EncryptedBackup.DumpName)));
        CryptographicOperations.ZeroMemory(key);
    }

    [Fact]
    public async Task MidRecordCancellationAndCorruptRecoveryKeyFailClosed()
    {
        var keyPath = Path.Combine(Folder("keys"), "key");
        ProtectedKeyFile.Provision(keyPath);
        var key = ProtectedKeyFile.Read(keyPath);
        var dump = Path.Combine(root, "dump"); await File.WriteAllBytesAsync(dump, RandomNumberGenerator.GetBytes(2 * 1024 * 1024));
        var archive = Path.Combine(root, "archive");
        using (var cancel = new CancellationTokenSource())
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                EncryptedBackup.EncryptAsync(dump, null, archive, key, cancel.Token, cancel.Cancel));
            Assert.False(File.Exists(archive));
        }
        await EncryptedBackup.EncryptAsync(dump, null, archive, key);
        var target = Folder("target");
        using (var cancel = new CancellationTokenSource())
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                EncryptedBackup.DecryptAsync(archive, target, key, cancel.Token, cancel.Cancel));
            Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        }
        var corrupted = await File.ReadAllBytesAsync(keyPath); corrupted[16] ^= 1;
        await File.WriteAllBytesAsync(keyPath, corrupted);
        Assert.Throws<CryptographicException>(() => ProtectedKeyFile.Read(keyPath));
        CryptographicOperations.ZeroMemory(key);
    }

    [Theory]
    [InlineData("expiry")]
    [InlineData("state")]
    [InlineData("event")]
    [InlineData("machine")]
    [InlineData("clock")]
    [InlineData("missing-seal")]
    public async Task SealedClaimsRejectUnauthorizedChanges(string mode)
    {
        await using var db = Db();
        var now = DateTimeOffset.UtcNow;
        var sub = new AppSubscription { ActivatedAt = now, ExpiresAt = now.AddMonths(6), UpdatedAt = now };
        db.Subscriptions.Add(sub); await db.SaveChangesAsync();
        var config = Config(); var seal = new LicenseIntegritySeal(config);
        var original = await LicenseIntegritySeal.CaptureAsync(db, default);
        seal.Enroll(original, Hwid, now, null);
        Assert.True(seal.Verify(original, Hwid, now).Valid);
        switch (mode)
        {
            case "expiry": sub.ExpiresAt = sub.ExpiresAt.AddMonths(6); break;
            case "state": db.Subscriptions.Remove(sub); break;
            case "event": db.SubscriptionEvents.Add(new AppSubscriptionEvent { RequestId = Guid.NewGuid(), Kind = "renewal", CreatedAt = now, NewExpiresAt = now.AddMonths(12), PreviousExpiresAt = now.AddMonths(6) }); break;
            case "machine": Assert.False(seal.Verify(original, new string('b',64), now).Valid); return;
            case "clock": Assert.True(seal.Verify(original, Hwid, now.AddMinutes(-6)).ClockRollback); return;
            case "missing-seal": File.Delete(Path.Combine(root, "license-integrity", "integrity.seal")); break;
        }
        await db.SaveChangesAsync();
        Assert.False(seal.Verify(await LicenseIntegritySeal.CaptureAsync(db, default), Hwid, now).Valid);
        Assert.Equal("IntegrityInvalid", (await Lic(db, config).GetStatusAsync()).Status);
    }

    [Fact]
    public async Task OwnerActivationRenewalAndOldBackupClaimsCannotExtendSubscription()
    {
        await using var db = Db();
        var config = Config(); var license = Lic(db, config);
        var seal = new LicenseIntegritySeal(config);
        seal.Enroll(await LicenseIntegritySeal.CaptureAsync(db, default), Hwid, DateTimeOffset.UtcNow, null);
        const string credential = "synthetic-owner-test-only-2026";
        OwnerCredentialFile.Write(Path.Combine(root, "owner.hash"), credential);
        var subscriptions = new OwnerSubscriptionService(db, config, license, new Audit(), NullLogger<OwnerSubscriptionService>.Instance);
        var rejected = await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = "wrong" }, null, null);
        Assert.Equal(SubscriptionApplyOutcome.InvalidCredential, rejected.Outcome);
        var activation = await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = credential }, null, null);
        Assert.Equal(SubscriptionApplyOutcome.Activated, activation.Outcome);
        var old = await LicenseIntegritySeal.CaptureAsync(db, default);
        Assert.Equal("Active", (await license.GetStatusAsync()).Status);
        var id = Guid.NewGuid();
        var request = new OwnerCredentialRequest { Credential = credential, RequestId = id };
        var renewal = await subscriptions.ApplyAsync(request, null, null);
        Assert.Equal(SubscriptionApplyOutcome.Renewed, renewal.Outcome);
        Assert.Equal(activation.ExpiresAt!.Value.AddMonths(6), renewal.ExpiresAt);
        Assert.Equal(SubscriptionApplyOutcome.Duplicate, (await subscriptions.ApplyAsync(request, null, null)).Outcome);
        Assert.False(seal.Verify(old, Hwid, DateTimeOffset.UtcNow).Valid);
        var current = await db.Subscriptions.FirstAsync();
        current.ExpiresAt = current.ExpiresAt.AddYears(9); await db.SaveChangesAsync();
        Assert.Equal(SubscriptionApplyOutcome.NotConfigured, (await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = credential }, null, null)).Outcome);
    }

    [Theory]
    [InlineData(-1, "Grace")]
    [InlineData(-8, "Expired")]
    [InlineData(1, "Active")]
    public async Task ExistingReviewedSubscriptionGraceAndExpiryRemainCompatible(int days, string expected)
    {
        await using var db = Db();
        var now = DateTimeOffset.UtcNow;
        db.Subscriptions.Add(new AppSubscription { ActivatedAt = now.AddMonths(-6), ExpiresAt = now.AddDays(days), UpdatedAt = now.AddMonths(-6) });
        await db.SaveChangesAsync();
        Assert.Equal(expected, (await Lic(db, Config(false)).GetStatusAsync()).Status);
        var config = Config();
        new LicenseIntegritySeal(config).Enroll(await LicenseIntegritySeal.CaptureAsync(db, default), Hwid, now, null);
        Assert.Equal(expected, (await Lic(db, config).GetStatusAsync()).Status);
    }

    [Fact]
    public async Task SignedImportAndLicenseRowTampering()
    {
        await using var db = Db();
        using var rsa = RSA.Create(2048);
        var config = Config(publicKey: rsa.ExportSubjectPublicKeyInfoPem());
        new LicenseIntegritySeal(config).Enroll(await LicenseIntegritySeal.CaptureAsync(db, default), Hwid, DateTimeOffset.UtcNow, null);
        var issuer = DateTime.UtcNow.AddMinutes(-1);
        var payload = JsonSerializer.SerializeToUtf8Bytes(new LicenseService.LicensePayload(Guid.NewGuid(), Hwid,
            new LicenseService.LicenseCustomer("Synthetic", "synthetic@example.test"), issuer, issuer.AddMonths(6), 7, JsonDocument.Parse("{}").RootElement));
        var envelope = new LicenseService.LicenseEnvelope("attendance-license-v1", Convert.ToBase64String(payload),
            Convert.ToBase64String(rsa.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)), "synthetic");
        var license = Lic(db, config);
        Assert.True((await license.ImportAsync(new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(envelope)), default)).Imported);
        Assert.Equal("Active", (await license.GetStatusAsync()).Status);
        var row = await db.Licenses.FirstAsync(); row.GraceDays = 3650; await db.SaveChangesAsync();
        Assert.Equal("IntegrityInvalid", (await license.GetStatusAsync()).Status);
    }

    [Fact]
    public async Task RestoredEnrollmentMarkerRequiresOriginalSealEvenWithoutConfig()
    {
        await using var db = Db();
        db.Settings.Add(new AppSetting { Key = LicenseIntegritySeal.RequiredMarker, Value = "true", UpdatedAt = DateTimeOffset.UtcNow });
        db.Subscriptions.Add(new AppSubscription { ActivatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddMonths(6) });
        await db.SaveChangesAsync();
        Assert.Equal("IntegrityInvalid", (await Lic(db, Config(false)).GetStatusAsync()).Status);
    }
}
