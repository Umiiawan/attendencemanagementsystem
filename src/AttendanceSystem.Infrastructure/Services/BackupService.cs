using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure.Persistence;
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
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"attendance-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.dump");

        var start = new ProcessStartInfo("pg_dump") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("--format=custom"); start.ArgumentList.Add("--no-password");
        start.ArgumentList.Add("--host"); start.ArgumentList.Add(builder.Host ?? "localhost");
        start.ArgumentList.Add("--port"); start.ArgumentList.Add(builder.Port.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--username"); start.ArgumentList.Add(builder.Username ?? "");
        start.ArgumentList.Add("--dbname"); start.ArgumentList.Add(builder.Database ?? "");
        start.ArgumentList.Add("--file"); start.ArgumentList.Add(path);
        if (!string.IsNullOrEmpty(builder.Password)) start.Environment["PGPASSWORD"] = builder.Password;

        using var process = new Process { StartInfo = start };
        try
        {
            if (!process.Start()) return await RecordAsync(false, "Backup failed: pg_dump could not be started.", null, 0, cancellationToken);
        }
        catch (Win32Exception)
        {
            return await RecordAsync(false, "Backup failed: PostgreSQL client tools (pg_dump) are not installed on this host.", null, 0, cancellationToken);
        }

        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        _ = process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var error = await stderr;
        if (process.ExitCode != 0)
        {
            logger.LogError("pg_dump failed with exit code {ExitCode}", process.ExitCode);
            if (File.Exists(path)) File.Delete(path);
            return await RecordAsync(false, $"Backup failed: pg_dump exited with code {process.ExitCode}.", null, 0, cancellationToken);
        }

        var info = new FileInfo(path);
        if (!info.Exists || info.Length == 0)
        {
            if (info.Exists) info.Delete();
            return await RecordAsync(false, "Backup failed: the dump was empty.", null, 0, cancellationToken);
        }

        if (!await VerifyAsync(path, cancellationToken))
        {
            File.Delete(path);
            return await RecordAsync(false, "Backup failed: the dump did not pass pg_restore validation.", null, 0, cancellationToken);
        }

        var assetsPath = await CreateAssetsArchiveAsync(path, cancellationToken);
        RestrictFile(path);
        ApplyRetention(directory, configurationDto.BackupRetentionDays, path);
        logger.LogInformation("Database backup created and verified at {Path} ({Bytes} bytes); image archive: {AssetsPath}", info.FullName, info.Length, assetsPath ?? "none");
        return await RecordAsync(true, "Backup created and verified.", info.FullName, info.Length, cancellationToken, assetsPath);
    }

    private async Task<string?> CreateAssetsArchiveAsync(string dumpPath, CancellationToken cancellationToken)
    {
        var archivePath = dumpPath + ".assets.zip";
        try
        {
            await using var stream = File.Create(archivePath);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
            string dumpHash;
            await using (var dumpStream = File.OpenRead(dumpPath))
                dumpHash = Convert.ToHexString(await SHA256.HashDataAsync(dumpStream, cancellationToken));
            var manifest = new
            {
                Version = 1,
                CreatedAt = DateTimeOffset.UtcNow,
                DumpFileName = Path.GetFileName(dumpPath),
                DumpBytes = new FileInfo(dumpPath).Length,
                DumpSha256 = dumpHash,
                EmployeePhotoFolder = "employee_photos",
                SnapshotFolder = "attendance_snapshots"
            };
            var manifestEntry = archive.CreateEntry("manifest.json", CompressionLevel.Fastest);
            await using (var manifestStream = manifestEntry.Open())
                await JsonSerializer.SerializeAsync(manifestStream, manifest, cancellationToken: cancellationToken);
            var roots = new[]
            {
                ("employee_photos", ResolveRoot("EmployeePhotoStorage:Path", "employee_photos")),
                ("attendance_snapshots", ResolveRoot("AttendanceSnapshotStorage:Path", "attendance_snapshots"))
            };
            foreach (var (folder, root) in roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                    if (relative.StartsWith("..", StringComparison.Ordinal)) continue;
                    archive.CreateEntryFromFile(file, $"{folder}/{relative}", CompressionLevel.Fastest);
                }
            }
            RestrictFile(archivePath);
            return archivePath;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unable to archive image assets beside {Path}", dumpPath);
            try { if (File.Exists(archivePath)) File.Delete(archivePath); } catch (IOException) { }
            return null;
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
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private static void ApplyRetention(string directory, int retentionDays, string newest)
    {
        var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, retentionDays));
        foreach (var file in Directory.EnumerateFiles(directory, "attendance-*.dump"))
        {
            var info = new FileInfo(file);
            if (info.FullName == newest || info.LastWriteTimeUtc >= cutoff) continue;
            try { info.Delete(); } catch (IOException) { }
        }
    }

    private async Task<bool> VerifyAsync(string path, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("pg_restore") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("--list"); start.ArgumentList.Add(path);
        using var process = new Process { StartInfo = start };
        try { if (!process.Start()) return false; }
        catch (Win32Exception) { return false; }
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        _ = await stderr;
        var listing = await stdout;
        return process.ExitCode == 0 && !string.IsNullOrWhiteSpace(listing);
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
