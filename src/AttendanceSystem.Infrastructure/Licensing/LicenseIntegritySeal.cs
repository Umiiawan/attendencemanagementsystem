using System.Security.Cryptography;
using System.Text.Json;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace AttendanceSystem.Infrastructure.Licensing;

/// <summary>Owner-enrolled, authenticated external commitment to all persisted licensing claims.
/// Protects against database-only edits and rollback of a previously sealed DB. No automatic
/// enrollment, resealing of untrusted rows, or replacement of missing secret material.</summary>
public sealed class LicenseIntegritySeal(IConfiguration configuration, bool requiredByDatabase = false)
{
    public const string RequiredMarker = "LicenseIntegrityRequired";
    public bool Enabled => requiredByDatabase ||
        (bool.TryParse(configuration["License:IntegrityRequired"], out var required) && required) ||
        !string.IsNullOrWhiteSpace(configuration["License:IntegrityStatePath"]) ||
        !string.IsNullOrWhiteSpace(configuration["License:IntegrityKeyPath"]);
    public static async Task<LicenseIntegritySeal> ForDatabaseAsync(IConfiguration configuration, AppDbContext db, CancellationToken ct)
    {
        var configured = new LicenseIntegritySeal(configuration);
        if (configured.Enabled) return configured;
        return new LicenseIntegritySeal(configuration, await db.Settings.AsNoTracking().AnyAsync(x => x.Key == RequiredMarker, ct));
    }
    private string Root => Path.Combine(Path.GetDirectoryName(OwnerCredentialFile.ResolvePath(configuration))!, "license-integrity");
    private string KeyPath => Path.GetFullPath(configuration["License:IntegrityKeyPath"] ?? Path.Combine(Root, "integrity.key"));
    private string StatePath => Path.GetFullPath(configuration["License:IntegrityStatePath"] ?? Path.Combine(Root, "integrity.seal"));

    public sealed record Snapshot(AppLicense[] Licenses, AppSubscription[] Subscriptions, AppSubscriptionEvent[] Events);
    public sealed record State(int Version, string HardwareId, string ClaimsDigest, DateTimeOffset ObservedUtc);
    private sealed record Envelope(string Payload, string Tag);
    public sealed record Verification(bool Valid, bool ClockRollback, State? State);

    public static async Task<Snapshot> CaptureAsync(AppDbContext db, CancellationToken ct)
        => new(await db.Licenses.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(ct),
            await db.Subscriptions.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(ct),
            await db.SubscriptionEvents.AsNoTracking().OrderBy(x => x.RequestId).ToArrayAsync(ct));

    private static string Digest(Snapshot snapshot) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot)));

    // All app writers and the status reader share the transaction lock. External writes are
    // fail-closed on a DB/file commit interruption; there is no automatic trust of rolled-back state.
    public static Task LockAsync(AppDbContext db, CancellationToken ct)
        => db.Database.IsRelational() ? db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(526052, 2)", ct) : Task.CompletedTask;

    public Verification Verify(Snapshot snapshot, string hardwareId, DateTimeOffset now)
    {
        if (!Enabled) return new(true, false, null); // explicitly retained legacy compatibility
        try
        {
            var state = Read();
            if (state.Version != 1 || !string.Equals(state.HardwareId, hardwareId, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(state.ClaimsDigest, Digest(snapshot), StringComparison.Ordinal))
                return new(false, false, null);
            if (now < state.ObservedUtc.AddMinutes(-5)) return new(false, true, state);
            return new(true, false, state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or FormatException or ArgumentException)
        { return new(false, false, null); }
    }

    public void Observe(Verification verified, DateTimeOffset now)
    {
        if (!Enabled) return;
        if (!verified.Valid || verified.State is null) throw new CryptographicException("License integrity validation failed.");
        // Bound disk writes on hot request paths; preserve the existing five-minute rollback tolerance.
        if (now > verified.State.ObservedUtc.AddMinutes(1))
            Write(verified.State with { ObservedUtc = now }, replace: true);
    }

    public void CommitAuthorizedMutation(Verification previous, Snapshot snapshot, string hardwareId, DateTimeOffset now)
    {
        if (!Enabled) return;
        if (!previous.Valid || previous.State is null ||
            !string.Equals(previous.State.HardwareId, hardwareId, StringComparison.OrdinalIgnoreCase))
            throw new CryptographicException("License integrity validation failed.");
        // Never move the high-water clock backwards.
        Write(new State(1, hardwareId, Digest(snapshot), now > previous.State.ObservedUtc ? now : previous.State.ObservedUtc), replace: true);
    }

    /// <summary>Only the explicit owner Setup enrollment may call this; owner must reconcile legacy claims first.</summary>
    public void Enroll(Snapshot snapshot, string hardwareId, DateTimeOffset now, DateTimeOffset? lastObservedUtc)
    {
        if (!Enabled) throw new InvalidOperationException("Configure License:IntegrityRequired before enrollment.");
        if (File.Exists(KeyPath) || File.Exists(StatePath)) throw new IOException("Existing integrity material must not be replaced.");
        if (lastObservedUtc is { } previous && now < previous.AddMinutes(-5))
            throw new InvalidOperationException("Correct the local clock before enrollment.");
        ProtectedKeyFile.PreparePrivateDirectory(Path.GetDirectoryName(StatePath)!);
        ProtectedKeyFile.Provision(KeyPath);
        Write(new State(1, hardwareId, Digest(snapshot), lastObservedUtc is { } observed && observed > now ? observed : now), replace: false);
    }

    private State Read()
    {
        ProtectedKeyFile.CheckPrivate(Path.GetDirectoryName(StatePath)!, true);
        ProtectedKeyFile.CheckPrivate(StatePath, false);
        var key = ProtectedKeyFile.Read(KeyPath);
        try
        {
            using var input = File.OpenRead(StatePath);
            if (input.Length > 8192) throw new CryptographicException("License seal size invalid.");
            var envelope = JsonSerializer.Deserialize<Envelope>(input) ?? throw new CryptographicException("License seal invalid.");
            var payload = Convert.FromBase64String(envelope.Payload);
            var tag = Convert.FromBase64String(envelope.Tag);
            if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(key, payload), tag))
                throw new CryptographicException("License seal authentication failed.");
            return JsonSerializer.Deserialize<State>(payload) ?? throw new CryptographicException("License seal invalid.");
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private void Write(State state, bool replace)
    {
        var key = ProtectedKeyFile.Read(KeyPath);
        var temporary = StatePath + ".pending-" + Guid.NewGuid().ToString("N");
        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(state);
            var envelope = new Envelope(Convert.ToBase64String(payload), Convert.ToBase64String(HMACSHA256.HashData(key, payload)));
            using (var f = ProtectedKeyFile.CreatePrivate(temporary)) { JsonSerializer.Serialize(f, envelope); f.Flush(true); }
            File.Move(temporary, StatePath, overwrite: replace);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
