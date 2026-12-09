#pragma warning disable CA1416 // Unix file-mode assertions are part of the macOS/Unix key-recovery drill
using System.Diagnostics;
using System.Security.Cryptography;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace AttendanceSystem.IntegrationTests.Postgres;

/// <summary>
/// Sprint D drill: back up PostgreSQL, restore it into a separate database, restore the installation key into
/// protected test storage, and decrypt the restored credentials with the production resolver. No secret is logged.
/// </summary>
public sealed class SprintDCredentialRecoveryTests(SprintBFixture fixture) : IClassFixture<SprintBFixture>
{
    [Fact(Timeout = 180000)]
    public async Task RestoredDatabase_AndRestoredKey_DecryptCredentials_OnFailurePathsFailClosed()
    {
        if (!fixture.Enabled) return;
        var source = new NpgsqlConnectionStringBuilder(fixture.ConnectionString);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var restoredDatabase = $"attendance_sprint_d_restored_{suffix}";
        var root = Path.Combine(Path.GetTempPath(), $"sprint-d-recovery-{suffix}");
        var workDirectory = Directory.CreateDirectory(Path.Combine(root, "work"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var recoveryDirectory = Directory.CreateDirectory(Path.Combine(root, "recovery"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var originalKey = Path.Combine(workDirectory.FullName, "device-credentials.key");
        var recoveryKey = Path.Combine(recoveryDirectory.FullName, "device-credentials.key");
        var dump = Path.Combine(root, "source.dump");
        var created = false;
        try
        {
            var credentials = new DeviceCredentialValues("recovery-device-user", $"R3covery-P@ss-{suffix}", $"COMM-{suffix}");
            var protector = new DeviceCredentialProtector(originalKey);
            var device = new AppDevice
            {
                Id = Guid.NewGuid(), Name = $"Recovery Device {suffix}", Brand = "hikvision", IpAddress = "127.0.0.1",
                Port = 18090, Protocol = "http", CredentialsEncrypted = protector.Protect(DeviceCredentialResolver.Serialize(credentials)),
                CredentialsUpdatedAt = DateTimeOffset.UtcNow
            };
            await using (var sourceDb = fixture.NewContext())
            {
                sourceDb.Devices.Add(device);
                await sourceDb.SaveChangesAsync();
                Assert.DoesNotContain(credentials.Password!, device.CredentialsEncrypted!);
            }

            // Restrictive key-file and key-directory permissions.
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(originalKey));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(workDirectory.FullName));
            Assert.False(string.IsNullOrWhiteSpace(await File.ReadAllTextAsync(originalKey)));

            // 1-2. Actual PostgreSQL backup and restore into a separate database.
            Run("pg_dump", ["--format=custom", "--no-password", "--host", source.Host!, "--port", source.Port.ToString(),
                "--username", source.Username!, "--dbname", source.Database!, "--file", dump], source.Password);
            Assert.True(new FileInfo(dump).Length > 0);
            Run("createdb", ["--host", source.Host!, "--port", source.Port.ToString(), "--username", source.Username!, restoredDatabase], source.Password);
            created = true;
            Run("pg_restore", ["--no-owner", "--host", source.Host!, "--port", source.Port.ToString(),
                "--username", source.Username!, "--dbname", restoredDatabase, dump], source.Password);

            // 3-4. Restore the key into protected test storage (copy, never move the original).
            await File.WriteAllTextAsync(recoveryKey, await File.ReadAllTextAsync(originalKey));
            File.SetUnixFileMode(Path.GetDirectoryName(recoveryKey)!, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(recoveryKey, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(recoveryKey));

            var restoredConnection = new NpgsqlConnectionStringBuilder(source.ConnectionString) { Database = restoredDatabase }.ConnectionString;
            await using var restoredDb = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(restoredConnection).Options);
            var restoredDevice = await restoredDb.Devices.AsNoTracking().SingleAsync(x => x.Id == device.Id);
            Assert.Equal(device.CredentialsEncrypted, restoredDevice.CredentialsEncrypted);

            // 5-7. Decrypt with the production resolver and assert equality with the synthetic originals.
            var resolver = new DeviceCredentialResolver(new DeviceCredentialProtector(recoveryKey), NullLogger<DeviceCredentialResolver>.Instance);
            var resolved = resolver.Resolve(restoredDevice);
            Assert.Equal(credentials.Username, resolved.Username);
            Assert.Equal(credentials.Password, resolved.Password);
            Assert.Equal(credentials.CommunicationKey, resolved.CommunicationKey);
            Assert.DoesNotContain(credentials.Password!, restoredDevice.ConfigJson);
            var auditDetails = string.Join('\n', await restoredDb.AuditLogs.Select(x => x.DetailsJson).ToListAsync());
            Assert.DoesNotContain(credentials.Password!, auditDetails);

            // 8. Wrong key fails closed.
            var wrongKey = Path.Combine(root, "wrong.key");
            await File.WriteAllTextAsync(wrongKey, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            File.SetUnixFileMode(wrongKey, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var wrongResolver = new DeviceCredentialResolver(new DeviceCredentialProtector(wrongKey), NullLogger<DeviceCredentialResolver>.Instance);
            Assert.Throws<InvalidOperationException>(() => wrongResolver.Resolve(restoredDevice));

            // 9. A missing key fails closed and must not alter the preserved recovery key.
            var preservedKey = await File.ReadAllTextAsync(recoveryKey);
            var absentKey = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "absent"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute).FullName, "device-credentials.key");
            var absentProtector = new DeviceCredentialProtector(absentKey);
            Assert.False(absentProtector.IsConfigured);
            var absentResolver = new DeviceCredentialResolver(absentProtector, NullLogger<DeviceCredentialResolver>.Instance);
            Assert.Throws<InvalidOperationException>(() => absentResolver.Resolve(restoredDevice));
            Assert.True(absentProtector.IsConfigured); // a fresh key was generated locally, proving it is not the original
            Assert.Equal(preservedKey, await File.ReadAllTextAsync(recoveryKey));
            Assert.True(File.Exists(recoveryKey));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(recoveryKey));
        }
        finally
        {
            if (created) Run("dropdb", ["--if-exists", "--host", source.Host!, "--port", source.Port.ToString(), "--username", source.Username!, restoredDatabase], source.Password, throwOnError: false);
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static void Run(string file, string[] arguments, string? password, bool throwOnError = true)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        if (!string.IsNullOrEmpty(password)) start.Environment["PGPASSWORD"] = password;
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{file} could not start.");
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (throwOnError && process.ExitCode != 0)
            throw new InvalidOperationException($"{file} failed with exit code {process.ExitCode}: {stderr[..Math.Min(400, stderr.Length)]}");
    }
}
