using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace AttendanceSystem.Infrastructure.Services;

public sealed record BackupOutcome(bool Succeeded, string Message, string? Path, long Bytes, DateTimeOffset CompletedAt);

/// <summary>
/// PostgreSQL custom-format backups with integrity verification, retention and persisted execution metadata.
/// Used by the scheduled worker and by the authorized manual backup endpoint.
/// </summary>
public sealed class BackupService(
    IConfiguration configuration,
    IHostEnvironment environment,
    ISystemSettingsService settings,
    AppDbContext db,
    ILogger<BackupService> logger)
{
    public async Task<BackupOutcome> RunAsync(CancellationToken cancellationToken)
    {
        var configurationDto = await settings.GetAsync(cancellationToken);
        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
            return await RecordAsync(false, "Backup skipped: database connection is not configured.", null, 0, cancellationToken);

        NpgsqlConnectionStringBuilder builder;
        try { builder = new NpgsqlConnectionStringBuilder(connectionString); }
        catch (ArgumentException) { return await RecordAsync(false, "Backup skipped: connection string is invalid.", null, 0, cancellationToken); }

        var directory = Path.IsPathRooted(configurationDto.BackupDirectory)
            ? configurationDto.BackupDirectory
            : Path.Combine(environment.ContentRootPath, configurationDto.BackupDirectory);
        // Unique, private staging prevents concurrent manual/scheduled backups from sharing files.
        var name = $"attendance-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.dump";
        var staging = Path.Combine(directory, ".incomplete-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(staging, EncryptedBackup.DumpName);
        var published = Path.Combine(directory, name + ".enc");
        var prepared = false;
        byte[]? key = null;
        try
        {
            BackupStoragePolicy.PrepareDirectory(directory);
            prepared = true;
            try { var keyPath = ProtectedKeyFile.BackupKeyPath(configuration); ProtectedKeyFile.RequireSeparateKey(keyPath, directory); key = ProtectedKeyFile.Read(keyPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            { return await RecordAsync(false, "Backup refused: protected encryption key is missing, malformed or inaccessible. Recover the original key or explicitly provision a new installation key.", null, 0, cancellationToken); }
            ProtectedKeyFile.PreparePrivateDirectory(staging);
            var start = new ProcessStartInfo("pg_dump") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("--format=custom"); start.ArgumentList.Add("--no-password");
            start.ArgumentList.Add("--host"); start.ArgumentList.Add(builder.Host ?? "localhost");
            start.ArgumentList.Add("--port"); start.ArgumentList.Add(builder.Port.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add("--username"); start.ArgumentList.Add(builder.Username ?? "");
            start.ArgumentList.Add("--dbname"); start.ArgumentList.Add(builder.Database ?? "");
            start.ArgumentList.Add("--file"); start.ArgumentList.Add(path);
            if (!string.IsNullOrEmpty(builder.Password)) start.Environment["PGPASSWORD"] = builder.Password;
            if (!await RunToolAsync(start, cancellationToken))
                return await RecordAsync(false, "Backup failed: pg_dump did not complete.", null, 0, cancellationToken);
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || !await VerifyAsync(path, cancellationToken))
                return await RecordAsync(false, "Backup failed: dump is empty or could not be decoded.", null, 0, cancellationToken);
            var assetsPath = await CreateAssetsArchiveAsync(path, cancellationToken);
            if (assetsPath is null)
                return await RecordAsync(false, "Backup failed: image archive could not be created.", null, 0, cancellationToken);
            RestrictFile(path);
            var encrypted = Path.Combine(staging, "encrypted.tmp");
            await EncryptedBackup.EncryptAsync(path, assetsPath, encrypted, key, cancellationToken);
            // Verify authenticated decoding before publication, including the terminal tag.
            var verification = Path.Combine(staging, "verify");
            ProtectedKeyFile.PreparePrivateDirectory(verification);
            if (!await EncryptedBackup.DecryptAsync(encrypted, verification, key, cancellationToken))
                throw new CryptographicException("Backup media is missing.");
            var bytes = new FileInfo(encrypted).Length;
            File.Move(encrypted, published);
            // Historical plaintext and encrypted archives are retained until the owner expressly removes them.
            return await RecordAsync(true, "Encrypted backup created and verified.", published, bytes, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception or CryptographicException or InvalidDataException)
        {
            logger.LogWarning("Backup failed: {Type}", exception.GetType().Name);
            return await RecordAsync(false, "Backup failed: storage or PostgreSQL client tool unavailable.", null, 0, cancellationToken);
        }
        finally
        {
            if (key is not null) CryptographicOperations.ZeroMemory(key);
            try { if (prepared && Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task<bool> RunToolAsync(ProcessStartInfo start, CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = start };
        if (!process.Start()) return false;
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
            await Task.WhenAll(stderr, stdout);
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync();
            await Task.WhenAll(stderr, stdout);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private async Task<string?> CreateAssetsArchiveAsync(string dumpPath, CancellationToken cancellationToken)
    {
        var archivePath = dumpPath + ".assets.zip";
        try
        {
            var assetHashes = new Dictionary<string, string>(StringComparer.Ordinal);
            await using (var stream = File.Create(archivePath))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                string dumpHash;
                await using (var dumpStream = File.OpenRead(dumpPath))
                    dumpHash = Convert.ToHexString(await SHA256.HashDataAsync(dumpStream, cancellationToken));
                long totalMediaBytes = 0;
                var roots = new[]
                {
                    ("employee_photos", ResolveRoot("EmployeePhotoStorage:Path", "employee_photos")),
                    ("attendance_snapshots", ResolveRoot("AttendanceSnapshotStorage:Path", "attendance_snapshots"))
                };
                foreach (var (folder, root) in roots)
                {
                    var relativeDump = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(dumpPath));
                    if (!Path.IsPathRooted(relativeDump) && relativeDump != ".." &&
                        !relativeDump.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        throw new IOException("Backup directory overlaps media storage.");
                    if (!Directory.Exists(root)) continue;
                    if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException("Linked media root is not supported.");
                    foreach (var file in EnumerateMediaFiles(root))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                        if (relative.StartsWith("..", StringComparison.Ordinal)) continue;
                        var entryName = $"{folder}/{relative}";
                        await using var input = File.OpenRead(file);
                        totalMediaBytes = checked(totalMediaBytes + input.Length);
                        if (assetHashes.Count >= 100_000 || input.Length > 256L * 1024 * 1024 || totalMediaBytes > 8L * 1024 * 1024 * 1024)
                            throw new IOException("Media archive exceeds supported restore bounds.");
                        var hash = Convert.ToHexString(await SHA256.HashDataAsync(input, cancellationToken));
                        input.Position = 0;
                        var entry = archive.CreateEntry(entryName, CompressionLevel.Fastest);
                        await using (var output = entry.Open()) await input.CopyToAsync(output, cancellationToken);
                        assetHashes.Add(entryName, hash);
                    }
                }
                var photoKeys = await db.Employees.AsNoTracking().Where(x => x.PhotoStorageKey != null && x.PhotoStorageKey != "")
                    .Select(x => x.PhotoStorageKey).ToListAsync(cancellationToken);
                var snapshotKeys = await db.AttendanceSnapshots.AsNoTracking().Where(x => x.StorageKey != "")
                    .Select(x => x.StorageKey).ToListAsync(cancellationToken);
                if (photoKeys.Any(key => !assetHashes.ContainsKey("employee_photos/" + key)) ||
                    snapshotKeys.Any(key => !assetHashes.ContainsKey("attendance_snapshots/" + key)))
                    throw new IOException("Referenced media is missing from the backup.");
                var manifest = new
                {
                    Version = 2,
                    CreatedAt = DateTimeOffset.UtcNow,
                    DumpFileName = Path.GetFileName(dumpPath),
                    DumpBytes = new FileInfo(dumpPath).Length,
                    DumpSha256 = dumpHash,
                    AssetSha256 = assetHashes
                };
                var manifestEntry = archive.CreateEntry("manifest.json", CompressionLevel.Fastest);
                await using (var manifestStream = manifestEntry.Open())
                    await JsonSerializer.SerializeAsync(manifestStream, manifest, cancellationToken: cancellationToken);
            }
            using (var verify = ZipFile.OpenRead(archivePath))
            {
                foreach (var (entryName, expected) in assetHashes)
                {
                    await using var entry = verify.GetEntry(entryName)!.Open();
                    if (Convert.ToHexString(await SHA256.HashDataAsync(entry, cancellationToken)) != expected)
                        throw new InvalidDataException("Media changed during backup.");
                }
            }
            RestrictFile(archivePath);
            return archivePath;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning("Unable to archive image assets: {Type}", exception.GetType().Name);
            try { if (File.Exists(archivePath)) File.Delete(archivePath); } catch (IOException) { }
            return null;
        }
    }

    private static IEnumerable<string> EnumerateMediaFiles(string root)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(root))
        {
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked media asset is not supported.");
            if (attributes.HasFlag(FileAttributes.Directory))
            {
                foreach (var nested in EnumerateMediaFiles(path)) yield return nested;
            }
            else yield return path;
        }
    }

    private string ResolveRoot(string key, string defaultFolder)
    {
        var configured = configuration[key];
        if (!string.IsNullOrWhiteSpace(configured))
            return Path.IsPathRooted(configured) ? configured : Path.Combine(environment.ContentRootPath, configured);
        return Path.Combine(environment.ContentRootPath, defaultFolder);
    }

    private static void RestrictFile(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    private async Task<bool> VerifyAsync(string path, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("pg_restore") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        // --list only reads the TOC; decode the complete archive without executing SQL.
        start.ArgumentList.Add("--file"); start.ArgumentList.Add(OperatingSystem.IsWindows() ? "NUL" : "/dev/null");
        start.ArgumentList.Add(path);
        return await RunToolAsync(start, cancellationToken);
    }

    private async Task<BackupOutcome> RecordAsync(bool succeeded, string message, string? path, long bytes, CancellationToken cancellationToken, string? assetsPath = null)
    {
        var now = DateTimeOffset.UtcNow;
        var values = new Dictionary<string, string>
        {
            ["LastBackupAt"] = now.ToString("O"),
            ["LastBackupStatus"] = succeeded ? "success" : "failed",
            ["LastBackupPath"] = path ?? string.Empty,
            ["LastBackupAssetsPath"] = assetsPath ?? string.Empty,
            ["LastBackupBytes"] = bytes.ToString(CultureInfo.InvariantCulture),
            ["LastBackupError"] = succeeded ? string.Empty : message
        };
        var existing = await db.Settings.Where(x => values.Keys.Contains(x.Key)).ToDictionaryAsync(x => x.Key, cancellationToken);
        foreach (var (key, value) in values)
        {
            if (existing.TryGetValue(key, out var row)) { row.Value = value; row.UpdatedAt = now; }
            else db.Settings.Add(new AppSetting { Key = key, Value = value, UpdatedAt = now });
        }
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unable to persist backup metadata");
        }
        return new BackupOutcome(succeeded, message, path, bytes, now);
    }
}
