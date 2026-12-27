using AttendanceSystem.Application.Services;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Infrastructure.Licensing;
using AttendanceSystem.Infrastructure;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder();
var command = args.FirstOrDefault()?.ToLowerInvariant();

// The owner credential is provisioned before/without a database. It is interactive only and writes a hash.
#if CUSTOMER_BUILD
if (command == "owner-credential")
{
    Console.Error.WriteLine("The owner activation credential command is not included in the customer setup tool. The software owner provisions it before delivery.");
    return 2;
}
#else
if (command == "owner-credential") return OwnerCredentialCommand(builder.Configuration, args);
#endif

// Explicit key provisioning/check never requires a database or prints key bytes.
if (command == "backup-key")
{
    try
    {
        var keyPath = ProtectedKeyFile.BackupKeyPath(builder.Configuration);
        if (args.Length == 3 && args[1] == "create" && args[2] == "--confirm-new-key")
        {
            ProtectedKeyFile.Provision(keyPath);
            Console.WriteLine("New backup key provisioned. Secure an external copy before creating backups; never replace an existing recovery key.");
            return 0;
        }
        if (args.Length == 2 && args[1] == "check")
        {
            CryptographicOperations.ZeroMemory(ProtectedKeyFile.Read(keyPath));
            Console.WriteLine("Backup key file is readable and structurally valid (archive authenticity requires decryption).");
            return 0;
        }
        Console.Error.WriteLine("backup-key create --confirm-new-key | check");
        return 2;
    }
    catch (Exception ex) { Console.Error.WriteLine($"Backup key operation refused: {ex.GetType().Name}."); return 1; }
}

// Installer maintenance: authenticate a database-only safety archive before publication.
// No database or host initialization; input/output must be within private storage.
if (command == "protect-upgrade-backup" || command == "verify-upgrade-backup")
{
    byte[]? key = null;
    string? staging = null, pending = null;
    try
    {
        bool protect = command == "protect-upgrade-backup";
        if (args.Length != (protect ? 3 : 2)) return 2;
        var source = Path.GetFullPath(args[1]);
        var output = protect ? Path.GetFullPath(args[2]) : source;
        if (!output.EndsWith(EncryptedBackup.Extension, StringComparison.OrdinalIgnoreCase)) return 2;
        var parent = Path.GetDirectoryName(output)!;
        ProtectedKeyFile.CheckPrivate(Path.GetDirectoryName(source)!, true);
        ProtectedKeyFile.CheckPrivate(source, false);
        ProtectedKeyFile.CheckPrivate(parent, true);
        var keyPath = ProtectedKeyFile.BackupKeyPath(builder.Configuration);
        ProtectedKeyFile.RequireSeparateKey(keyPath, parent);
        key = ProtectedKeyFile.Read(keyPath);
        staging = Path.Combine(parent, ".verify-" + Guid.NewGuid().ToString("N"));
        ProtectedKeyFile.PreparePrivateDirectory(staging);
        if (protect)
        {
            pending = Path.Combine(parent, ".pending-" + Guid.NewGuid().ToString("N") + EncryptedBackup.Extension);
            await EncryptedBackup.EncryptAsync(source, null, pending, key);
        }
        if (await EncryptedBackup.DecryptAsync(pending ?? source, staging, key))
            throw new InvalidDataException("Unexpected media in database-only upgrade backup.");
        if (protect)
        {
            using var original = File.OpenRead(source);
            using var decoded = File.OpenRead(Path.Combine(staging, EncryptedBackup.DumpName));
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(original), SHA256.HashData(decoded)))
                throw new CryptographicException("Upgrade backup round-trip mismatch.");
            File.Move(pending!, output); // never overwrite a previous backup
        }
        Console.WriteLine("Encrypted upgrade backup authenticated.");
        return 0;
    }
    catch (Exception ex) { Console.Error.WriteLine($"Upgrade backup refused: {ex.GetType().Name}."); return 1; }
    finally
    {
        if (key is not null) CryptographicOperations.ZeroMemory(key);
        if (pending is not null && File.Exists(pending)) File.Delete(pending);
        if (staging is not null && Directory.Exists(staging)) Directory.Delete(staging, true);
    }
}

var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Configure ConnectionStrings__Default before running setup commands.");
    return 2;
}
// Restore is a maintenance command: no application DbContext, credential service or host is initialized
// until its own input validation has completed.
if (command == "restore")
{
    try { return await RestoreAsync(connectionString, args, builder.Configuration, builder.Environment.ContentRootPath); }
    catch (Exception exception) { Console.Error.WriteLine($"Restore failed: {exception.GetType().Name}."); return 1; }
}
builder.Services.AddInfrastructure(builder.Configuration);
using var host = builder.Build();
using var scope = host.Services.CreateScope();
var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
try
{
    switch (command)
    {
#if !CUSTOMER_BUILD
        case "license-integrity":
            if (args.Length != 3 || args[1] != "enroll" || args[2] != "--confirm-reviewed-claims")
            {
                Console.Error.WriteLine("Owner-only: license-integrity enroll --confirm-reviewed-claims");
                return 2;
            }
            if (!OwnerCredentialFile.VerifyFile(OwnerCredentialFile.ResolvePath(builder.Configuration), ReadSecret("Owner credential: ")))
            { Console.Error.WriteLine("Owner credential verification failed."); return 1; }
            var seal = new LicenseIntegritySeal(builder.Configuration);
            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                await LicenseIntegritySeal.LockAsync(db, default);
                if (await db.Settings.AnyAsync(x => x.Key == LicenseIntegritySeal.RequiredMarker))
                    throw new InvalidOperationException("Previously enrolled database must not be re-enrolled. Recover existing integrity material.");
                var hardware = await scope.ServiceProvider.GetRequiredService<ILicenseManagementService>().GetHardwareIdAsync(default);
                var snapshot = await LicenseIntegritySeal.CaptureAsync(db, default);
                var observed = await db.InstallationStates.AsNoTracking().Where(x => x.Id == 1).Select(x => x.LastObservedUtc).SingleOrDefaultAsync();
                seal.Enroll(snapshot, hardware, DateTimeOffset.UtcNow, observed);
                db.Settings.Add(new AppSetting { Key = LicenseIntegritySeal.RequiredMarker, Value = "true", UpdatedAt = DateTimeOffset.UtcNow });
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            Console.WriteLine("Reviewed licensing claims enrolled. Secure the integrity key and latest seal separately from database backups.");
            return 0;
#endif
        case "database-status":
            await ShowDatabaseStatusAsync(db);
            return 0;
        case "migrate":
            await ApplyMigrationsAsync(db);
            return 0;
        case "installation-status":
            await ShowInstallationStatusAsync(scope.ServiceProvider.GetRequiredService<InstallationStatusService>());
            return 0;
        case "admin-bootstrap":
            await BootstrapAdminAsync(scope.ServiceProvider.GetRequiredService<AdministratorBootstrapService>());
            return 0;
        case "backup":
            return await BackupAsync(scope.ServiceProvider.GetRequiredService<AttendanceSystem.Infrastructure.Services.BackupService>());
        case "configure-defaults":
            await ConfigureDefaultsAsync(db, scope.ServiceProvider.GetRequiredService<ISystemSettingsService>());
            return 0;
        default:
#if CUSTOMER_BUILD
            Console.Error.WriteLine("Commands: database-status | migrate | installation-status | admin-bootstrap | configure-defaults | backup | restore --file <dump> --confirm");
#else
            Console.Error.WriteLine("Commands: database-status | migrate | installation-status | admin-bootstrap | configure-defaults | owner-credential set|verify|path | backup | restore --file <dump> --confirm");
#endif
            return 2;
    }
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Setup failed: {exception.GetType().Name}: {exception.Message}");
    return 1;
}

#if !CUSTOMER_BUILD
static int OwnerCredentialCommand(IConfiguration configuration, string[] args)
{
    var path = OwnerCredentialFile.ResolvePath(configuration);
    var action = args.Length > 1 ? args[1].ToLowerInvariant() : "help";
    switch (action)
    {
        case "set":
            Console.WriteLine($"Owner activation credential will be written as a salted hash to: {path}");
            Console.WriteLine("The software owner must enter this credential. It is never printed, logged or stored in the database.");
            var first = ReadSecret("Enter the owner activation credential: ");
            var second = ReadSecret("Re-enter the owner activation credential: ");
            if (!string.Equals(first, second, StringComparison.Ordinal))
            {
                Console.Error.WriteLine("The two entries do not match; no file was written.");
                return 1;
            }
            var credentialBytes = System.Text.Encoding.UTF8.GetByteCount(first);
            if (credentialBytes < OwnerCredentialFile.MinimumLength || credentialBytes > OwnerCredentialFile.MaximumBytes)
            {
                Console.Error.WriteLine($"The credential must contain {OwnerCredentialFile.MinimumLength}-{OwnerCredentialFile.MaximumBytes} UTF-8 bytes; no file was written.");
                return 1;
            }
            OwnerCredentialFile.Write(path, first);
            Console.WriteLine("Owner activation credential configured (BCrypt hash, restrictive permissions). Keep the plaintext with the software owner only.");
            return 0;
        case "verify":
            if (!OwnerCredentialFile.IsConfigured(path))
            {
                Console.Error.WriteLine($"No owner credential is configured at {path}.");
                return 1;
            }
            var supplied = ReadSecret("Verify the owner activation credential: ");
            var valid = OwnerCredentialFile.VerifyFile(path, supplied);
            Console.WriteLine(valid ? "The owner activation credential is valid." : "The owner activation credential is not valid.");
            return valid ? 0 : 1;
        case "path":
            Console.WriteLine(path);
            return 0;
        default:
            Console.Error.WriteLine("Owner credential commands: owner-credential set | verify | path");
            Console.Error.WriteLine("The credential is entered interactively; no value can be passed on the command line.");
            return 2;
    }
}
#endif

static async Task ShowDatabaseStatusAsync(AppDbContext db)
{
    await EnsureConnectedAsync(db);
    var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
    var pending = (await db.Database.GetPendingMigrationsAsync()).ToArray();
    Console.WriteLine($"Connected: yes\nApplied migrations: {applied.Length}\nPending migrations: {pending.Length}");
    foreach (var migration in pending) Console.WriteLine($"PENDING {migration}");
    foreach (var migration in applied) Console.WriteLine($"APPLIED {migration}");
}

static async Task ApplyMigrationsAsync(AppDbContext db)
{
    await EnsureConnectedAsync(db);
    var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
    var historyExists = applied.Length > 0;
    if (!historyExists)
    {
        var legacyTableCount = await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema='public' AND table_type='BASE TABLE' AND table_name <> '__EFMigrationsHistory'").SingleAsync();
        if (legacyTableCount > 0)
            throw new InvalidOperationException("This database contains tables but has no EF migration history. No migration was applied. Back up the database and perform a reviewed schema-baseline assessment before upgrading it.");
    }
    var pending = (await db.Database.GetPendingMigrationsAsync()).ToArray();
    foreach (var id in pending) Console.WriteLine($"Applying {id}");
    await db.Database.MigrateAsync();
    var nowApplied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
    Console.WriteLine($"Migration complete. Applied {pending.Length} migration(s); database now has {nowApplied.Length} migration(s).");
}

static async Task ConfigureDefaultsAsync(AppDbContext db, ISystemSettingsService settings)
{
    if ((await db.Database.GetPendingMigrationsAsync()).Any())
        throw new InvalidOperationException("Apply all migrations before configuring defaults.");
    await using var transaction = await db.Database.BeginTransactionAsync();

    // Idempotent: existing rows are never modified, and no user accounts are created here.
    var policy = await db.PunchPolicies.OrderBy(x => x.IsDefault ? 0 : 1).FirstOrDefaultAsync();
    if (policy is null)
    {
        policy = new AppPunchPolicy
        {
            Id = Guid.NewGuid(), Name = "Standard", Type = "two_punch", DuplicateWindowSec = 60,
            IncompleteHandling = "mark_incomplete", BreakDeductionMin = 0, IsDefault = true
        };
        db.PunchPolicies.Add(policy);
        Console.WriteLine($"Created default punch policy '{policy.Name}' ({policy.Type}).");
    }

    var shift = await db.Shifts.OrderBy(x => x.Name).FirstOrDefaultAsync();
    if (shift is null)
    {
        shift = new AppShift
        {
            Id = Guid.NewGuid(), Name = "General", StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(17, 0),
            GraceMinutes = 0, WorkingDays = "1,2,3,4,5", IsActive = true
        };
        db.Shifts.Add(shift);
        Console.WriteLine($"Created default shift '{shift.Name}' 09:00-17:00 (Mon-Fri).");
    }

    var department = await db.Departments.OrderBy(x => x.Name).FirstOrDefaultAsync();
    if (department is null)
    {
        department = new AppDepartment { Id = Guid.NewGuid(), Name = "General", IsActive = true };
        db.Departments.Add(department);
        Console.WriteLine($"Created default department '{department.Name}'.");
    }

    await db.SaveChangesAsync();
    await settings.EnsureDefaultsAsync();
    var current = await settings.GetAsync();
    if (current.DefaultPunchPolicyId is null || current.DefaultShiftId is null)
    {
        current = await settings.SaveAsync(new SaveSystemSettingsRequest
        {
            CompanyName = current.CompanyName,
            TimeZone = current.TimeZone,
            DefaultPunchPolicyId = current.DefaultPunchPolicyId ?? policy.Id,
            DefaultShiftId = current.DefaultShiftId ?? shift.Id,
            DailyFinalizationCron = current.DailyFinalizationCron,
            FinalizationCatchUpDays = current.FinalizationCatchUpDays,
            LicenseWarningDays = current.LicenseWarningDays,
            BackupCron = current.BackupCron,
            BackupDirectory = current.BackupDirectory,
            BackupRetentionDays = current.BackupRetentionDays,
            DeviceSyncIntervalSeconds = current.DeviceSyncIntervalSeconds,
            InitialPunchLookbackHours = current.InitialPunchLookbackHours
        });
        Console.WriteLine($"Default punch policy {current.DefaultPunchPolicyId} and default shift {current.DefaultShiftId} configured.");
    }

    await transaction.CommitAsync();
    Console.WriteLine($"Installation time zone: {current.TimeZone}. Defaults are idempotent; existing values were preserved.");
}

static async Task<int> BackupAsync(AttendanceSystem.Infrastructure.Services.BackupService backups)
{
    var outcome = await backups.RunAsync(CancellationToken.None);
    Console.WriteLine(outcome.Message);
    if (outcome.Path is not null) Console.WriteLine($"Backup file: {outcome.Path} ({outcome.Bytes} bytes)");
    return outcome.Succeeded ? 0 : 1;
}

static async Task<int> RestoreAsync(string connectionString, string[] args, IConfiguration configuration, string contentRoot)
{
    // Restore is destructive by nature and is gated behind an explicit flag and a safety backup.
    var fileIndex = Array.IndexOf(args, "--file");
    if (fileIndex < 0 || fileIndex + 1 >= args.Length)
    {
        Console.Error.WriteLine("Restore requires --file <path-to-dump> --confirm");
        return 2;
    }
    if (!args.Contains("--confirm", StringComparer.OrdinalIgnoreCase))
    {
        Console.Error.WriteLine("Restore refused: pass --confirm to acknowledge that existing data will be replaced.");
        return 2;
    }
    var source = Path.GetFullPath(args[fileIndex + 1]);
    if (!File.Exists(source)) { Console.Error.WriteLine("Restore file not found."); return 2; }

    var encrypted = EncryptedBackup.HasMagic(source);
    if (!encrypted && (source.EndsWith(EncryptedBackup.Extension, StringComparison.OrdinalIgnoreCase) ||
        !args.Contains("--allow-legacy-plaintext", StringComparer.OrdinalIgnoreCase)))
    {
        Console.Error.WriteLine("Restore refused: unsupported/corrupted encrypted archive or legacy plaintext not explicitly authorized.");
        return 2;
    }
    var keyPath = ProtectedKeyFile.BackupKeyPath(configuration);
    ProtectedKeyFile.RequireSeparateKey(keyPath, Path.GetDirectoryName(source)!);
    var key = ProtectedKeyFile.Read(keyPath);
    var staging = Path.Combine(Path.GetTempPath(), ".incomplete-restore-" + Guid.NewGuid().ToString("N"));
    try
    {
        ProtectedKeyFile.PreparePrivateDirectory(staging);
        string file;
        if (encrypted)
        {
            await EncryptedBackup.DecryptAsync(source, staging, key);
            file = Path.Combine(staging, EncryptedBackup.DumpName);
        }
        else
        {
            // Snapshot the operator-authorized legacy files in private staging before validation.
            file = Path.Combine(staging, Path.GetFileName(source));
            await CopyPrivate(source, file);
            if (File.Exists(source + ".assets.zip")) await CopyPrivate(source + ".assets.zip", file + ".assets.zip");
        }
        return await RestoreValidatedAsync(connectionString, args, configuration, contentRoot, file, source, staging, key);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(key);
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
    }
}

static async Task CopyPrivate(string source, string destination)
{
    await using var input = File.OpenRead(source);
    await using var output = ProtectedKeyFile.CreatePrivate(destination);
    await input.CopyToAsync(output);
}

static async Task<int> RestoreValidatedAsync(string connectionString, string[] args, IConfiguration configuration, string contentRoot, string file, string source, string staging, byte[] key)
{
    // Validate the paired archive BEFORE any target mutation. Legacy DB-only dumps require explicit acknowledgement.
    if (!File.Exists(file + ".assets.zip") && !args.Contains("--database-only", StringComparer.OrdinalIgnoreCase))
    {
        Console.Error.WriteLine("Restore refused: matching image archive required (use --database-only only for an intentional legacy database-only restore).");
        return 2;
    }
    if (await RestoreAssets(file, configuration, contentRoot, validateOnly: true) != 0) return 1;
    var verify = new ProcessStartInfo("pg_restore") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
    verify.ArgumentList.Add("--file"); verify.ArgumentList.Add(OperatingSystem.IsWindows() ? "NUL" : "/dev/null");
    verify.ArgumentList.Add(file);
    using (var check = Process.Start(verify))
    {
        if (check is null) return 1;
        var output = check.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        var errors = check.StandardError.BaseStream.CopyToAsync(Stream.Null);
        await check.WaitForExitAsync();
        await Task.WhenAll(output, errors);
        if (check.ExitCode != 0) { Console.Error.WriteLine("Restore refused: invalid database archive."); return 1; }
    }

    var safety = args.FirstOrDefault(x => x.StartsWith("--safety=", StringComparison.OrdinalIgnoreCase))?["--safety=".Length..];
    var safetyIndex = Array.IndexOf(args, "--safety");
    if (safety is null && safetyIndex >= 0 && safetyIndex + 1 < args.Length) safety = args[safetyIndex + 1];
    if (string.IsNullOrWhiteSpace(safety) || !safety.EndsWith(EncryptedBackup.Extension, StringComparison.OrdinalIgnoreCase) || File.Exists(safety) || Path.GetFullPath(safety) == source)
    {
        Console.Error.WriteLine("Restore refused: provide a new --safety <path.dump.enc> for the encrypted target database backup.");
        return 2;
    }
    {
        var safetyDir = Path.Combine(staging, "safety");
        ProtectedKeyFile.PreparePrivateDirectory(safetyDir);
        var safetyDump = Path.Combine(safetyDir, EncryptedBackup.DumpName);
        var safetyParent = Path.GetDirectoryName(Path.GetFullPath(safety))!;
        ProtectedKeyFile.CheckPrivate(safetyParent, true);
        ProtectedKeyFile.RequireSeparateKey(ProtectedKeyFile.BackupKeyPath(configuration), safetyParent);
        var backup = new ProcessStartInfo("pg_dump") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
        backup.ArgumentList.Add("--format=custom"); backup.ArgumentList.Add("--no-password");
        backup.ArgumentList.Add("--host"); backup.ArgumentList.Add(builder.Host ?? "localhost");
        backup.ArgumentList.Add("--port"); backup.ArgumentList.Add(builder.Port.ToString());
        backup.ArgumentList.Add("--username"); backup.ArgumentList.Add(builder.Username ?? "");
        backup.ArgumentList.Add("--dbname"); backup.ArgumentList.Add(builder.Database ?? "");
        backup.ArgumentList.Add("--file"); backup.ArgumentList.Add(safetyDump);
        if (!string.IsNullOrEmpty(builder.Password)) backup.Environment["PGPASSWORD"] = builder.Password;
        // Reserve the safety path exclusively with private permissions before pg_dump opens it.
        var safetyOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) safetyOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var reserved = new FileStream(safetyDump, safetyOptions)) { }
        using var dump = Process.Start(backup);
        if (dump is null) { Console.Error.WriteLine("Safety backup could not start."); return 1; }
        var safetyOut = dump.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        var safetyErr = dump.StandardError.BaseStream.CopyToAsync(Stream.Null);
        await dump.WaitForExitAsync();
        await Task.WhenAll(safetyOut, safetyErr);
        if (!OperatingSystem.IsWindows() && File.Exists(safetyDump))
            File.SetUnixFileMode(safetyDump, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        if (dump.ExitCode != 0) { Console.Error.WriteLine("Safety backup failed; restore aborted."); return 1; }
        var safetyCheck = new ProcessStartInfo("pg_restore") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        safetyCheck.ArgumentList.Add("--file"); safetyCheck.ArgumentList.Add(OperatingSystem.IsWindows() ? "NUL" : "/dev/null");
        safetyCheck.ArgumentList.Add(safetyDump);
        using var safetyReader = Process.Start(safetyCheck);
        if (safetyReader is null) return 1;
        var safetyReadOut = safetyReader.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        var safetyReadErr = safetyReader.StandardError.BaseStream.CopyToAsync(Stream.Null);
        await safetyReader.WaitForExitAsync();
        await Task.WhenAll(safetyReadOut, safetyReadErr);
        if (safetyReader.ExitCode != 0) { Console.Error.WriteLine("Safety backup verification failed; restore aborted."); return 1; }
        var pendingSafety = Path.Combine(safetyParent, ".incomplete-" + Guid.NewGuid().ToString("N") + EncryptedBackup.Extension);
        try
        {
            await EncryptedBackup.EncryptAsync(safetyDump, null, pendingSafety, key);
            var checkDir = Path.Combine(safetyDir, "verify");
            ProtectedKeyFile.PreparePrivateDirectory(checkDir);
            await EncryptedBackup.DecryptAsync(pendingSafety, checkDir, key);
            File.Move(pendingSafety, safety);
        }
        finally { if (File.Exists(pendingSafety)) File.Delete(pendingSafety); }
        Console.WriteLine("Encrypted safety backup written and authenticated.");
    }

    // pg_restore does not understand Npgsql connection strings, so pass libpq arguments explicitly.
    var target = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
    var restore = new ProcessStartInfo("pg_restore") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
    restore.ArgumentList.Add("--single-transaction"); restore.ArgumentList.Add("--exit-on-error");
    restore.ArgumentList.Add("--clean"); restore.ArgumentList.Add("--if-exists"); restore.ArgumentList.Add("--no-owner");
    restore.ArgumentList.Add("--host"); restore.ArgumentList.Add(target.Host ?? "localhost");
    restore.ArgumentList.Add("--port"); restore.ArgumentList.Add(target.Port.ToString());
    restore.ArgumentList.Add("--username"); restore.ArgumentList.Add(target.Username ?? "");
    restore.ArgumentList.Add("--dbname"); restore.ArgumentList.Add(target.Database ?? "");
    if (!string.IsNullOrEmpty(target.Password)) restore.Environment["PGPASSWORD"] = target.Password;
    restore.ArgumentList.Add(file);
    using var process = Process.Start(restore);
    if (process is null) { Console.Error.WriteLine("pg_restore could not start."); return 1; }
    var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
    var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
    await process.WaitForExitAsync();
    await Task.WhenAll(stderr, stdout);
    if (process.ExitCode != 0) { Console.Error.WriteLine($"Restore failed with exit code {process.ExitCode}."); return 1; }
    if (await RestoreAssets(file, configuration, contentRoot) != 0) return 1;
    Console.WriteLine("Restore completed. Start the API and verify /health and a login before resuming operations.");
    return 0;
}

static async Task<int> RestoreAssets(string dumpPath, IConfiguration configuration, string contentRoot, bool validateOnly = false)
{
    var archivePath = dumpPath + ".assets.zip";
    if (!File.Exists(archivePath))
    {
        Console.WriteLine("Restore complete: no image assets archive was found beside the database dump; database images were not restored.");
        return 0;
    }
    try
    {
        string Root(string key, string folder)
        {
            var configured = configuration[key];
            if (!string.IsNullOrWhiteSpace(configured))
                return Path.GetFullPath(Path.IsPathRooted(configured) ? configured : Path.Combine(contentRoot, configured));
            return Path.GetFullPath(Path.Combine(contentRoot, folder));
        }
        var roots = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["employee_photos"] = Root("EmployeePhotoStorage:Path", "employee_photos"),
            ["attendance_snapshots"] = Root("AttendanceSnapshotStorage:Path", "attendance_snapshots")
        };
        using var archive = ZipFile.OpenRead(archivePath);
        var manifestEntries = archive.Entries.Where(entry => entry.FullName == "manifest.json").ToArray();
        if (manifestEntries.Length != 1)
        {
            Console.Error.WriteLine("Image asset restore refused: archive is missing a unique manifest.json; image assets and their database dump cannot be proven to match.");
            return 1;
        }
        Dictionary<string, string>? assetHashes = null;
        using (var manifestStream = manifestEntries[0].Open())
        using (var manifest = JsonDocument.Parse(manifestStream))
        {
            var root = manifest.RootElement;
            if (!root.TryGetProperty("Version", out var version) || version.GetInt32() is not (1 or 2) ||
                !root.TryGetProperty("DumpFileName", out var dumpFileName) ||
                dumpFileName.GetString() != Path.GetFileName(dumpPath) ||
                !root.TryGetProperty("DumpBytes", out var dumpBytes) ||
                dumpBytes.GetInt64() != new FileInfo(dumpPath).Length ||
                !root.TryGetProperty("DumpSha256", out var dumpHash))
            {
                Console.Error.WriteLine("Image asset restore refused: archive manifest does not match this database dump.");
                return 1;
            }
            if (version.GetInt32() == 2)
            {
                if (!root.TryGetProperty("AssetSha256", out var hashes)) return 1;
                assetHashes = hashes.Deserialize<Dictionary<string, string>>() ?? throw new InvalidDataException("Invalid media hash manifest.");
            }
            string actualHash;
            await using (var dumpStream = File.OpenRead(dumpPath))
                actualHash = Convert.ToHexString(await SHA256.HashDataAsync(dumpStream));
            if (!string.Equals(actualHash, dumpHash.GetString(), StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("Image asset restore refused: database dump hash does not match the image archive manifest.");
                return 1;
            }
        }
        const int maxEntries = 100_000;
        const long maxEntryBytes = 256L * 1024 * 1024;
        const long maxTotalBytes = 8L * 1024 * 1024 * 1024;
        long totalBytes = 0;
        var candidates = new List<(ZipArchiveEntry Entry, string Destination)>();
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) || entry.FullName == "manifest.json") continue;
            if (candidates.Count >= maxEntries) { Console.Error.WriteLine("Image asset restore refused: archive contains too many entries."); return 1; }
            if (entry.Length < 0 || entry.Length > maxEntryBytes) { Console.Error.WriteLine("Image asset restore refused: archive entry exceeds the safe size limit."); return 1; }
            totalBytes = checked(totalBytes + entry.Length);
            if (totalBytes > maxTotalBytes) { Console.Error.WriteLine("Image asset restore refused: archive exceeds the safe total extraction size."); return 1; }
            var segments = entry.FullName.Split('/');
            if (segments.Length < 2 || !roots.TryGetValue(segments[0], out var root)) { Console.Error.WriteLine("Image asset restore refused: archive contains an unexpected folder."); return 1; }
            var relative = string.Join('/', segments.Skip(1));
            if (relative.Contains('\\') || relative.Contains(':') || relative.Split('/').Any(segment => segment is ".." or "." or "" || segment.EndsWith('.') || segment.EndsWith(' '))) { Console.Error.WriteLine("Image asset restore refused: archive contains an unsafe path."); return 1; }
            var destination = Path.GetFullPath(Path.Combine(root, relative));
            var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            if (!destination.StartsWith(prefix, StringComparison.Ordinal)) { Console.Error.WriteLine("Image asset restore refused: archive path escapes its target directory."); return 1; }
            for (var current = destination; current is not null; current = Path.GetDirectoryName(current))
            {
                try
                {
                    if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    { Console.Error.WriteLine("Image asset restore refused: linked destination."); return 1; }
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            candidates.Add((entry, destination));
        }
        if (candidates.Select(x => x.Destination).Distinct(StringComparer.OrdinalIgnoreCase).Count() != candidates.Count)
        { Console.Error.WriteLine("Image asset restore refused: duplicate destinations."); return 1; }
        if (assetHashes is not null && (assetHashes.Count != candidates.Count ||
            candidates.Any(x => !assetHashes.ContainsKey(x.Entry.FullName)))) return 1;
        // Verify every payload before target mutation (v1 has no per-file cryptographic hash).
        foreach (var (entry, _) in candidates)
        {
            await using var input = entry.Open();
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(input));
            if (assetHashes is not null && !string.Equals(hash, assetHashes[entry.FullName], StringComparison.OrdinalIgnoreCase))
            { Console.Error.WriteLine("Image asset restore refused: payload hash mismatch."); return 1; }
        }
        if (validateOnly) return 0;
        var restored = 0;
        foreach (var (entry, destination) in candidates)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            // Never truncate an existing image if extraction is interrupted or disk space runs out.
            var temporary = destination + ".restore-" + Guid.NewGuid().ToString("N");
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                await using (var output = new FileStream(temporary, options))
                await using (var input = entry.Open()) await input.CopyToAsync(output);
                File.Move(temporary, destination, overwrite: true);
                restored++;
            }
            finally
            {
                try { File.Delete(temporary); } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
        Console.WriteLine($"Image assets restored: {restored} file(s).");
        return 0;
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
    {
        Console.Error.WriteLine($"Image asset restore failed: {exception.Message}");
        return 1;
    }
}

static async Task ShowInstallationStatusAsync(InstallationStatusService service)
{
    var status = await service.GetAsync();
    Console.WriteLine($"Database initialized: {status.DatabaseInitialized}");
    Console.WriteLine($"Migrations pending: {status.PendingMigrations}");
    Console.WriteLine($"Administrator created: {status.AdministratorCreated}");
    Console.WriteLine($"Bootstrap completed: {status.BootstrapCompleted}");
}

static async Task BootstrapAdminAsync(AdministratorBootstrapService service)
{
    var configuredSecret = Environment.GetEnvironmentVariable("ATTENDANCE_BOOTSTRAP_SECRET");
    if (string.IsNullOrWhiteSpace(configuredSecret) || EncodingLength(configuredSecret) < 32)
        throw new InvalidOperationException("ATTENDANCE_BOOTSTRAP_SECRET must be configured with at least 32 UTF-8 bytes in the protected setup environment.");
    var suppliedSecret = ReadSecret("Enter the one-time installation bootstrap secret: ");
    var fullName = ReadRequired("Administrator full name: ", 100);
    var username = ReadRequired("Administrator username: ", 50).Trim().ToLowerInvariant();
    var password = ReadSecret("Administrator password (12+ characters, mixed case, number, symbol): ");
    await service.BootstrapAsync(configuredSecret, suppliedSecret, fullName, username, password);
    Environment.SetEnvironmentVariable("ATTENDANCE_BOOTSTRAP_SECRET", null);
    Console.WriteLine($"Initial administrator '{username}' created. Remove ATTENDANCE_BOOTSTRAP_SECRET from the machine configuration now.");
}

static int EncodingLength(string text) => System.Text.Encoding.UTF8.GetByteCount(text);
static string ReadRequired(string prompt, int maxLength)
{
    Console.Write(prompt);
    var input = Console.ReadLine()?.Trim();
    if (string.IsNullOrWhiteSpace(input) || input.Length > maxLength) throw new ArgumentException("A required value was missing or exceeded its maximum length.");
    return input;
}
static string ReadSecret(string prompt)
{
    if (Console.IsInputRedirected) throw new InvalidOperationException("Bootstrap secrets and passwords must be entered interactively, not passed in command-line arguments or redirected input.");
    Console.Write(prompt);
    var chars = new List<char>();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) break;
        if (key.Key == ConsoleKey.Backspace) { if (chars.Count > 0) chars.RemoveAt(chars.Count - 1); continue; }
        if (!char.IsControl(key.KeyChar)) chars.Add(key.KeyChar);
    }
    Console.WriteLine();
    return new string(chars.ToArray());
}
static async Task EnsureConnectedAsync(AppDbContext db)
{
    if (!await db.Database.CanConnectAsync()) throw new InvalidOperationException("PostgreSQL is unavailable. Verify the connection string and server status.");
}
