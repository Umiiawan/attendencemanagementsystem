using System.Diagnostics;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Infrastructure;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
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

var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Configure ConnectionStrings__Default before running setup commands.");
    return 2;
}
builder.Services.AddInfrastructure(builder.Configuration);
using var host = builder.Build();
using var scope = host.Services.CreateScope();
var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
try
{
    switch (command)
    {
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
        case "restore":
            return await RestoreAsync(connectionString, args);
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

static async Task<int> RestoreAsync(string connectionString, string[] args)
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
    var file = args[fileIndex + 1];
    if (!File.Exists(file)) { Console.Error.WriteLine($"Restore file not found: {file}"); return 2; }

    var safety = args.FirstOrDefault(x => x.StartsWith("--safety=", StringComparison.OrdinalIgnoreCase))?["--safety=".Length..];
    if (!string.IsNullOrWhiteSpace(safety))
    {
        var backup = new ProcessStartInfo("pg_dump") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
        backup.ArgumentList.Add("--format=custom"); backup.ArgumentList.Add("--no-password");
        backup.ArgumentList.Add("--host"); backup.ArgumentList.Add(builder.Host ?? "localhost");
        backup.ArgumentList.Add("--port"); backup.ArgumentList.Add(builder.Port.ToString());
        backup.ArgumentList.Add("--username"); backup.ArgumentList.Add(builder.Username ?? "");
        backup.ArgumentList.Add("--dbname"); backup.ArgumentList.Add(builder.Database ?? "");
        backup.ArgumentList.Add("--file"); backup.ArgumentList.Add(safety);
        if (!string.IsNullOrEmpty(builder.Password)) backup.Environment["PGPASSWORD"] = builder.Password;
        using var dump = Process.Start(backup);
        if (dump is null) { Console.Error.WriteLine("Safety backup could not start."); return 1; }
        await dump.WaitForExitAsync();
        if (dump.ExitCode != 0) { Console.Error.WriteLine("Safety backup failed; restore aborted."); return 1; }
        Console.WriteLine($"Safety backup written to {safety}");
    }

    // pg_restore does not understand Npgsql connection strings, so pass libpq arguments explicitly.
    var target = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
    var restore = new ProcessStartInfo("pg_restore") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
    restore.ArgumentList.Add("--clean"); restore.ArgumentList.Add("--if-exists"); restore.ArgumentList.Add("--no-owner");
    restore.ArgumentList.Add("--host"); restore.ArgumentList.Add(target.Host ?? "localhost");
    restore.ArgumentList.Add("--port"); restore.ArgumentList.Add(target.Port.ToString());
    restore.ArgumentList.Add("--username"); restore.ArgumentList.Add(target.Username ?? "");
    restore.ArgumentList.Add("--dbname"); restore.ArgumentList.Add(target.Database ?? "");
    if (!string.IsNullOrEmpty(target.Password)) restore.Environment["PGPASSWORD"] = target.Password;
    restore.ArgumentList.Add(file);
    using var process = Process.Start(restore);
    if (process is null) { Console.Error.WriteLine("pg_restore could not start."); return 1; }
    var stderr = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    var error = await stderr;
    if (process.ExitCode != 0) { Console.Error.WriteLine($"Restore failed with exit code {process.ExitCode}: {error}"); return 1; }
    Console.WriteLine("Restore completed. Start the API and verify /health and a login before resuming operations.");
    return 0;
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
