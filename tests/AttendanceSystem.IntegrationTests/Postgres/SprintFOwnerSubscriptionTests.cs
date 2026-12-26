using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Auth;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Infrastructure.Licensing;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace AttendanceSystem.IntegrationTests.Postgres;

/// <summary>Fresh, isolated database for the owner-subscription suite so RSA status tests never share rows.</summary>
public sealed class SprintFOwnerFixture : IAsyncLifetime
{
    private readonly string? _baseConnection = Environment.GetEnvironmentVariable("ATTENDANCE_TEST_DB");
    public string? ConnectionString { get; private set; }
    public bool Enabled => !string.IsNullOrWhiteSpace(_baseConnection);

    public async Task InitializeAsync()
    {
        if (!Enabled) return;
        var builder = new NpgsqlConnectionStringBuilder(_baseConnection);
        var name = $"{builder.Database}_owner_{Guid.NewGuid():N}";
        if (name.Length > 63) name = name[..63];
        var maintenance = new NpgsqlConnectionStringBuilder(_baseConnection) { Database = "postgres" };
        await using (var connection = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE \"{name}\"";
            await command.ExecuteNonQueryAsync();
        }
        ConnectionString = new NpgsqlConnectionStringBuilder(_baseConnection) { Database = name }.ConnectionString;
        DatabaseName = name;
        await using var db = NewContext();
        await db.Database.MigrateAsync();
    }

    public string? DatabaseName { get; private set; }

    public Task DisposeAsync()
    {
        if (!Enabled || string.IsNullOrWhiteSpace(DatabaseName)) return Task.CompletedTask;
        try
        {
            var maintenance = new NpgsqlConnectionStringBuilder(_baseConnection) { Database = "postgres" };
            using var connection = new NpgsqlConnection(maintenance.ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"DROP DATABASE IF EXISTS \"{DatabaseName}\" WITH (FORCE)";
            command.ExecuteNonQuery();
        }
        catch (Exception) { /* disposable test database */ }
        return Task.CompletedTask;
    }

    public AppDbContext NewContext() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);
}

public sealed class SprintFOwnerSubscriptionTests(SprintFOwnerFixture fixture) : IClassFixture<SprintFOwnerFixture>
{
    // Generated per test process: a test fixture value, never a shipped credential.
    private static readonly string Credential = $"sprint-f-owner-{Guid.NewGuid():N}";
    private static readonly string AdminPassword = $"SprintF-{Guid.NewGuid():N}!aA1";
    private static readonly string SecondAdminPassword = $"SprintF2-{Guid.NewGuid():N}!aA1";
    private const string Hwid = "abababababababababababababababababababababababababababababababab";

    private sealed class RecordingAudit : IAuditService
    {
        public List<(string Action, object? Details)> Events { get; } = [];
        public Task LogAsync(string action, string entityType, Guid? entityId, object? details, CancellationToken cancellationToken)
        {
            Events.Add((action, details));
            return Task.CompletedTask;
        }
    }

    private static IConfiguration Config(string hashPath, string? publicKey = null)
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["License:HardwareId"] = Hwid,
            ["License:ProductName"] = "Attendance System",
            ["License:WarningDays"] = "15",
            ["License:GraceDays"] = "7",
            ["License:OwnerCredentialHashPath"] = hashPath,
            ["License:AllowRemoteSignup"] = "false",
            ["License:PublicKeyPem"] = publicKey,
            ["Vendor:ProviderName"] = "Acme Software",
            ["Vendor:SupportEmail"] = "support@acme.test",
            ["Vendor:RenewalInstructions"] = "Contact Acme Software.",
            ["Jwt:Issuer"] = "AttendanceSystem.Tests",
            ["Jwt:Audience"] = "AttendanceSystem.Tests",
            ["Jwt:Key"] = $"test-jwt-{Guid.NewGuid():N}-{Guid.NewGuid():N}",
            ["Jwt:ExpiryMinutes"] = "480"
        }).Build();

    private static string HashFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"owner-{Guid.NewGuid():N}", OwnerCredentialFile.DefaultFileName);
        OwnerCredentialFile.Write(path, Credential);
        return path;
    }

    private (LicenseService License, OwnerSubscriptionService Subscriptions, RecordingAudit Audit, AppDbContext Db)
        Build(AppDbContext db, IConfiguration config, RecordingAudit? audit = null)
    {
        audit ??= new RecordingAudit();
        var license = new LicenseService(db, config, audit, NullLogger<LicenseService>.Instance);
        var subscriptions = new OwnerSubscriptionService(db, config, license, audit, NullLogger<OwnerSubscriptionService>.Instance);
        return (license, subscriptions, audit, db);
    }

    private (OnboardingService Onboarding, AuthService Auth, LicenseService License) Onboarding(AppDbContext db, IConfiguration config, RecordingAudit audit)
    {
        var license = new LicenseService(db, config, audit, NullLogger<LicenseService>.Instance);
        var subscriptions = new OwnerSubscriptionService(db, config, license, audit, NullLogger<OwnerSubscriptionService>.Instance);
        var onboarding = new OnboardingService(db, license, license, subscriptions, new BcryptPasswordHasher(),
            audit, config, NullLogger<OnboardingService>.Instance);
        var auth = new AuthService(db, new BcryptPasswordHasher(), config, new Microsoft.AspNetCore.Http.HttpContextAccessor(),
            NullLogger<AuthService>.Instance);
        return (onboarding, auth, license);
    }

    private static async Task ResetAsync(AppDbContext db)
        => await db.Database.ExecuteSqlRawAsync(
            "TRUNCATE TABLE subscription_events, subscriptions, licenses, renewal_requests, users, installation_state, audit_logs, app_settings, employees, attendance_logs, attendance_summaries, devices, departments, shifts, punch_policies RESTART IDENTITY CASCADE");

    [Fact(Timeout = 120000)]
    public async Task IncorrectCredential_IsRejected_AndCorrectCredentialCreatesSixMonthSubscription()
    {
        if (!fixture.Enabled) return;
        var config = Config(HashFile());
        await using var db = fixture.NewContext();
        await ResetAsync(db);
        var (license, subscriptions, audit, _) = Build(db, config);

        Assert.Equal("NoLicense", (await license.GetStatusAsync()).Status);
        var rejected = await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = "wrong-credential-value", RequestId = Guid.NewGuid() }, null, "127.0.0.1");
        Assert.Equal(SubscriptionApplyOutcome.InvalidCredential, rejected.Outcome);
        Assert.False(await db.Subscriptions.AnyAsync());
        Assert.Contains(audit.Events, x => x.Action == "license.activation-failed");
        Assert.DoesNotContain(audit.Events, x => x.Details?.ToString()?.Contains("wrong-credential-value") == true);

        var activated = await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = Guid.NewGuid() }, null, "127.0.0.1");
        Assert.Equal(SubscriptionApplyOutcome.Activated, activated.Outcome);
        Assert.NotNull(activated.ExpiresAt);
        Assert.InRange(activated.ExpiresAt!.Value, DateTimeOffset.UtcNow.AddMonths(6).AddMinutes(-1), DateTimeOffset.UtcNow.AddMonths(6).AddMinutes(1));

        var status = await license.GetStatusAsync();
        Assert.Equal("Active", status.Status);
        Assert.True(status.HasSubscription);
        Assert.InRange(status.DaysRemaining, 180, 184);

        var subscription = await db.Subscriptions.AsNoTracking().SingleAsync();
        Assert.Equal(0, subscription.RenewalCount);
        Assert.Null(subscription.LastRenewedAt);
        var activationEvent = await db.SubscriptionEvents.AsNoTracking().SingleAsync();
        Assert.Equal("activation", activationEvent.Kind);
        Assert.Equal("127.0.0.1", activationEvent.IpAddress);
        Assert.Contains(audit.Events, x => x.Action == "license.subscription-activated");

        // Restart: a new service instance and DbContext reads the same persisted term.
        await using var restartedDb = fixture.NewContext();
        var (restartedLicense, _, _, _) = Build(restartedDb, config);
        var persisted = await restartedLicense.GetStatusAsync();
        Assert.Equal("Active", persisted.Status);
        Assert.Equal(status.ExpiresAt, persisted.ExpiresAt);
    }

    [Fact(Timeout = 120000)]
    public async Task Signup_IsBlockedBeforeActivation_RemoteIsRejected_OneTimeOnly()
    {
        if (!fixture.Enabled) return;
        var config = Config(HashFile());
        await using var db = fixture.NewContext();
        await ResetAsync(db);
        var audit = new RecordingAudit();
        var (onboarding, auth, license) = Onboarding(db, config, audit);

        var request = new InitialAdministratorRequest { FullName = "Sprint F Admin", Username = "sprintf-admin", Password = AdminPassword };
        await Assert.ThrowsAsync<SubscriptionInactiveException>(() => onboarding.CreateInitialAdministratorAsync(request, "127.0.0.1"));
        Assert.False(await db.Users.AnyAsync());

        var (_, subscriptions, _, _) = Build(db, config, audit);
        await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = Guid.NewGuid() }, null, "127.0.0.1");

        await Assert.ThrowsAsync<RemoteSignupForbiddenException>(() => onboarding.CreateInitialAdministratorAsync(request, "10.20.30.40"));
        Assert.False(await db.Users.AnyAsync());

        var userId = await onboarding.CreateInitialAdministratorAsync(request, "127.0.0.1");
        Assert.NotEqual(Guid.Empty, userId);
        Assert.True(await db.Users.AnyAsync(x => x.Role == "admin" && x.Username == "sprintf-admin"));
        var state = await db.InstallationStates.AsNoTracking().SingleAsync(x => x.Id == 1);
        Assert.NotNull(state.BootstrapCompletedAt);

        await Assert.ThrowsAsync<SignupClosedException>(() => onboarding.CreateInitialAdministratorAsync(
            new InitialAdministratorRequest { FullName = "Second Admin", Username = "sprintf-admin2", Password = SecondAdminPassword }, "127.0.0.1"));
        Assert.Equal(1, await db.Users.CountAsync());

        var login = await auth.LoginAsync(new LoginRequest { Username = "sprintf-admin", Password = AdminPassword }, default);
        Assert.True(login.IsSuccess);
        Assert.Equal("admin", login.Value.User.Role);
        Assert.Equal("Active", (await license.GetStatusAsync()).Status);

        var info = await onboarding.GetInfoAsync();
        Assert.False(info.SignupAllowed);
        Assert.True(info.AdminExists);
        Assert.True(info.OwnerCredentialConfigured);
        Assert.Equal("Acme Software", info.Vendor.ProviderName);
    }

    [Fact(Timeout = 120000)]
    public async Task WarningGraceExpiry_ClockRollback_AndExpiredLogin()
    {
        if (!fixture.Enabled) return;
        var config = Config(HashFile());
        await using var db = fixture.NewContext();
        await ResetAsync(db);
        var audit = new RecordingAudit();
        var (onboarding, auth, license) = Onboarding(db, config, audit);
        var (_, subscriptions, _, _) = Build(db, config, audit);
        await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = Guid.NewGuid() }, null, "127.0.0.1");
        await onboarding.CreateInitialAdministratorAsync(new InitialAdministratorRequest { FullName = "Expiry Admin", Username = "expiry-admin", Password = "ExpiryPass1!" }, "127.0.0.1");

        var subscription = await db.Subscriptions.SingleAsync();
        subscription.ExpiresAt = DateTimeOffset.UtcNow.AddDays(10);
        await db.SaveChangesAsync();
        var warning = await license.GetStatusAsync();
        Assert.Equal("Active", warning.Status);
        Assert.Equal(10, warning.DaysRemaining);
        Assert.Contains("10 day", warning.Message);
        Assert.True(warning.IsWarning);

        subscription.ExpiresAt = DateTimeOffset.UtcNow.AddDays(-3);
        await db.SaveChangesAsync();
        var grace = await license.GetStatusAsync();
        Assert.Equal("Grace", grace.Status);
        Assert.False(grace.IsReadOnly);
        Assert.True(grace.InGrace);
        Assert.NotNull(grace.GraceEndsAt);

        subscription.ExpiresAt = DateTimeOffset.UtcNow.AddDays(-10);
        await db.SaveChangesAsync();
        var expired = await license.GetStatusAsync();
        Assert.Equal("Expired", expired.Status);
        Assert.True(expired.IsReadOnly);
        Assert.Contains("Reports", expired.Message);

        var login = await auth.LoginAsync(new LoginRequest { Username = "expiry-admin", Password = "ExpiryPass1!" }, default);
        Assert.True(login.IsSuccess);

        var state = await db.InstallationStates.SingleAsync(x => x.Id == 1);
        state.LastObservedUtc = DateTimeOffset.UtcNow.AddMinutes(30);
        await db.SaveChangesAsync();
        var rollback = await license.GetStatusAsync();
        Assert.Equal("ClockRollback", rollback.Status);
        Assert.True(rollback.IsReadOnly);
        var blocked = await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = Guid.NewGuid() }, null, "127.0.0.1");
        Assert.Equal(SubscriptionApplyOutcome.ClockRollback, blocked.Outcome);
        state.LastObservedUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal("Expired", (await license.GetStatusAsync()).Status);
    }

    [Fact(Timeout = 120000)]
    public async Task EarlyRenewal_ExtendsFromExistingExpiry_AndReplayIsIdempotent()
    {
        if (!fixture.Enabled) return;
        var config = Config(HashFile());
        await using var db = fixture.NewContext();
        await ResetAsync(db);
        var (license, subscriptions, _, _) = Build(db, config);
        var activated = await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = Guid.NewGuid() }, null, "127.0.0.1");
        var previousExpiry = activated.ExpiresAt!.Value;

        var requestId = Guid.NewGuid();
        var renewed = await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = requestId }, null, "127.0.0.1");
        Assert.Equal(SubscriptionApplyOutcome.Renewed, renewed.Outcome);
        Assert.Equal(previousExpiry.AddMonths(6), renewed.ExpiresAt);

        var duplicate = await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = requestId }, null, "127.0.0.1");
        Assert.Equal(SubscriptionApplyOutcome.Duplicate, duplicate.Outcome);
        Assert.Equal(renewed.ExpiresAt, duplicate.ExpiresAt);

        var subscription = await db.Subscriptions.AsNoTracking().SingleAsync();
        Assert.Equal(1, subscription.RenewalCount);
        Assert.NotNull(subscription.LastRenewedAt);
        Assert.Equal(2, await db.SubscriptionEvents.CountAsync());
        Assert.Equal("Active", (await license.GetStatusAsync()).Status);
    }

    [Fact(Timeout = 120000)]
    public async Task ExpiredRenewal_ExtendsFromRenewalDate_AndPreservesCustomerData()
    {
        if (!fixture.Enabled) return;
        var config = Config(HashFile());
        await using var db = fixture.NewContext();
        await ResetAsync(db);
        var audit = new RecordingAudit();
        var (license, subscriptions, _, _) = Build(db, config, audit);

        // Representative customer data that must survive expiry and renewal.
        var department = new AppDepartment { Id = Guid.NewGuid(), Name = "Operations" };
        var employee = new AppEmployee { Id = Guid.NewGuid(), EmpCode = "F-001", FullName = "Preserved Worker", DepartmentId = department.Id, Status = "active" };
        var userBefore = new AppUser { Id = Guid.NewGuid(), Username = "existing-admin", PasswordHash = "unchanged-hash", Role = "admin", IsActive = true };
        db.Departments.Add(department);
        db.Employees.Add(employee);
        db.Users.Add(userBefore);
        db.AttendanceLogs.Add(new AppAttendanceLog { Id = Guid.NewGuid(), EmployeeId = employee.Id, PunchTime = DateTimeOffset.UtcNow.AddDays(-2), Direction = "in", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = Guid.NewGuid() }, userBefore.Id, "127.0.0.1");
        var subscription = await db.Subscriptions.SingleAsync();
        subscription.ExpiresAt = DateTimeOffset.UtcNow.AddDays(-9);
        await db.SaveChangesAsync();
        Assert.Equal("Expired", (await license.GetStatusAsync()).Status);

        var denied = await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = Guid.NewGuid() }, null, "127.0.0.1");
        Assert.Equal(SubscriptionApplyOutcome.AdministratorRequired, denied.Outcome);
        Assert.Equal("Expired", (await license.GetStatusAsync()).Status);

        var renewed = await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = Guid.NewGuid() }, userBefore.Id, "127.0.0.1");
        Assert.Equal(SubscriptionApplyOutcome.Renewed, renewed.Outcome);
        Assert.InRange(renewed.ExpiresAt!.Value, DateTimeOffset.UtcNow.AddMonths(6).AddMinutes(-1), DateTimeOffset.UtcNow.AddMonths(6).AddMinutes(1));
        Assert.Equal("Active", (await license.GetStatusAsync()).Status);

        Assert.Equal("Preserved Worker", (await db.Employees.AsNoTracking().SingleAsync()).FullName);
        Assert.Equal(1, await db.AttendanceLogs.CountAsync());
        Assert.Equal("unchanged-hash", (await db.Users.AsNoTracking().SingleAsync()).PasswordHash);
        Assert.Single(await db.Departments.AsNoTracking().ToListAsync());
        Assert.Contains(audit.Events, x => x.Action == "license.subscription-renewed");
    }

    [Fact(Timeout = 120000)]
    public async Task H122A_ConcurrentAdminDemotionsLeaveOneActiveAdministrator()
    {
        Assert.True(fixture.Enabled, "Disposable PostgreSQL required.");
        await using var seed = fixture.NewContext();
        await ResetAsync(seed);
        var first = new AppUser { Id = Guid.NewGuid(), Username = "race-a", PasswordHash = "synthetic", Role = "admin", IsActive = true };
        var second = new AppUser { Id = Guid.NewGuid(), Username = "race-b", PasswordHash = "synthetic", Role = "admin", IsActive = true };
        seed.Users.AddRange(first, second);
        await seed.SaveChangesAsync();
        async Task<bool> Demote(Guid id)
        {
            await using var db = fixture.NewContext();
            var service = new UserService(db, new BcryptPasswordHasher(), new RecordingAudit(), NullLogger<UserService>.Instance);
            return (await service.UpdateAsync(id, new AttendanceSystem.Application.DTOs.MasterData.UpdateUserRequest { Role = "user", IsActive = true, FullName = "Synthetic" }, default)).IsSuccess;
        }
        var results = await Task.WhenAll(Demote(first.Id), Demote(second.Id));
        Assert.Single(results.Where(x => x));
        Assert.Equal(1, await seed.Users.AsNoTracking().CountAsync(x => x.Role == "admin" && x.IsActive));
    }

    [Fact(Timeout = 120000)]
    public async Task H122A_AnonymousActivationCannotRenewAfterConcurrentBootstrap()
    {
        Assert.True(fixture.Enabled, "Disposable PostgreSQL required.");
        var config = Config(HashFile());
        await using (var seed = fixture.NewContext())
        {
            await ResetAsync(seed);
            var (_, owner, _, _) = Build(seed, config);
            Assert.Equal(SubscriptionApplyOutcome.Activated, (await owner.ApplyAsync(new OwnerCredentialRequest { Credential = Credential }, null, "127.0.0.1")).Outcome);
        }
        async Task<Guid> Bootstrap()
        {
            await using var db = fixture.NewContext();
            var (onboarding, _, _) = Onboarding(db, config, new RecordingAudit());
            return await onboarding.CreateInitialAdministratorAsync(new InitialAdministratorRequest
            { Username = "race-bootstrap", FullName = "Race Bootstrap", Password = AdminPassword }, "127.0.0.1");
        }
        async Task<SubscriptionApplyOutcome> AnonymousRenew()
        {
            await using var db = fixture.NewContext();
            var (_, owner, _, _) = Build(db, config);
            return (await owner.ApplyAsync(new OwnerCredentialRequest { Credential = Credential }, null, "127.0.0.1")).Outcome;
        }
        var bootstrap = Bootstrap();
        var renewal = AnonymousRenew();
        await Task.WhenAll(bootstrap, renewal);
        Assert.NotEqual(Guid.Empty, await bootstrap);
        var renewalOutcome = await renewal;
        Assert.Contains(renewalOutcome, new[] { SubscriptionApplyOutcome.Renewed, SubscriptionApplyOutcome.AdministratorRequired });
        Assert.Equal(SubscriptionApplyOutcome.AdministratorRequired, await AnonymousRenew());
        await using var verify = fixture.NewContext();
        Assert.Single(await verify.Users.AsNoTracking().Where(x => x.Role == "admin").ToListAsync());
        Assert.Equal(renewalOutcome == SubscriptionApplyOutcome.Renewed ? 2 : 1, await verify.SubscriptionEvents.CountAsync());
    }

    [Fact(Timeout = 120000)]
    public async Task ConcurrentDuplicateRenewal_IsAppliedOnce()
    {
        if (!fixture.Enabled) return;
        var config = Config(HashFile());
        await using (var setupDb = fixture.NewContext())
        {
            await ResetAsync(setupDb);
            var (_, setupSubscriptions, _, _) = Build(setupDb, config);
            await setupSubscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = Guid.NewGuid() }, null, "127.0.0.1");
        }

        var requestId = Guid.NewGuid();
        async Task<SubscriptionApplyResult> Run()
        {
            await using var db = fixture.NewContext();
            var (_, subscriptions, _, _) = Build(db, config);
            return await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = requestId }, null, "127.0.0.1");
        }
        var results = await Task.WhenAll(Run(), Run());
        Assert.Single(results, x => x.Outcome == SubscriptionApplyOutcome.Renewed);
        Assert.Single(results, x => x.Outcome == SubscriptionApplyOutcome.Duplicate);

        await using var verify = fixture.NewContext();
        Assert.Equal(1, (await verify.Subscriptions.AsNoTracking().SingleAsync()).RenewalCount);
        Assert.Equal(1, await verify.SubscriptionEvents.CountAsync(x => x.Kind == "renewal"));
    }

    [Fact(Timeout = 120000)]
    public async Task ConcurrentBootstrap_OnlyOneAdministratorIsCreated()
    {
        if (!fixture.Enabled) return;
        var config = Config(HashFile());
        await using (var setupDb = fixture.NewContext())
        {
            await ResetAsync(setupDb);
            var (_, subscriptions, _, _) = Build(setupDb, config);
            await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = Guid.NewGuid() }, null, "127.0.0.1");
        }

        async Task<string> Run(string username)
        {
            await using var db = fixture.NewContext();
            var (onboarding, _, _) = Onboarding(db, config, new RecordingAudit());
            try
            {
                await onboarding.CreateInitialAdministratorAsync(
                    new InitialAdministratorRequest { FullName = $"Admin {username}", Username = username, Password = "ConcurrentPass1!" }, "127.0.0.1");
                return "created";
            }
            catch (SignupClosedException) { return "closed"; }
        }

        var results = await Task.WhenAll(Run("concurrent-a"), Run("concurrent-b"));
        Assert.Single(results, x => x == "created");
        Assert.Single(results, x => x == "closed");
        await using var verify = fixture.NewContext();
        Assert.Equal(1, await verify.Users.CountAsync(x => x.Role == "admin"));
    }

    [Fact(Timeout = 120000)]
    public async Task PreviouslyIssuedRsaLicense_StillActivates_AndSubscriptionDoesNotBreakIt()
    {
        if (!fixture.Enabled) return;
        using var rsa = RSA.Create(2048);
        var config = Config(HashFile(), rsa.ExportSubjectPublicKeyInfoPem());
        await using var db = fixture.NewContext();
        await ResetAsync(db);
        var (license, subscriptions, _, _) = Build(db, config);

        var issued = DateTime.UtcNow;
        var payload = new
        {
            licenseId = Guid.NewGuid(), hwid = Hwid,
            customer = new { name = "Legacy Customer", email = "legacy@example.test" },
            issuedAt = issued, validityStart = issued, expiresAt = issued.AddMonths(6), graceDays = 7,
            features = new { maxDevices = 10, maxDoors = 5, maxEmployees = 500, accessControl = true, advancedReports = true, licenseTier = "commercial" },
            productName = "Attendance System"
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var envelope = new
        {
            format = "attendance-license-v1",
            payload = Convert.ToBase64String(bytes),
            signature = Convert.ToBase64String(rsa.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)),
            keyId = "legacy-key"
        };
        await license.ImportAsync(new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(envelope)), default);
        Assert.Equal("Active", (await license.GetStatusAsync()).Status);

        // Owner activation coexists with the signed license; the effective expiry is the later of the two.
        var activated = await subscriptions.ApplyAsync(new OwnerCredentialRequest { Credential = Credential, RequestId = Guid.NewGuid() }, null, "127.0.0.1");
        Assert.Equal(SubscriptionApplyOutcome.Activated, activated.Outcome);
        var status = await license.GetStatusAsync();
        Assert.Equal("Active", status.Status);
        Assert.True(status.HasSubscription);
        Assert.Equal(1, await db.Licenses.CountAsync());
    }
}

public sealed class OwnerCredentialFileTests
{
    [Fact]
    public void HashIsSalted_VerifiesCorrectly_AndPrintsRedactedRequest()
    {
        var path = Path.Combine(Path.GetTempPath(), $"owner-unit-{Guid.NewGuid():N}", OwnerCredentialFile.DefaultFileName);
        var credential = $"unit-test-owner-{Guid.NewGuid():N}";
        OwnerCredentialFile.Write(path, credential);
        var hash = File.ReadAllText(path).Trim();
        Assert.DoesNotContain(credential, hash);
        Assert.StartsWith("$2", hash);
        Assert.True(OwnerCredentialFile.VerifyFile(path, credential));
        Assert.False(OwnerCredentialFile.VerifyFile(path, credential + "x"));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

        var request = new OwnerCredentialRequest { Credential = credential, RequestId = Guid.NewGuid() };
        Assert.DoesNotContain(credential, request.ToString());
        Assert.Contains("[redacted]", request.ToString());
        Assert.Throws<ArgumentException>(() => OwnerCredentialFile.Hash("too-short"));
        Assert.Throws<ArgumentException>(() => OwnerCredentialFile.Hash(new string('a', OwnerCredentialFile.MaximumBytes + 1)));
        Assert.False(OwnerCredentialFile.VerifyFile(path, new string('a', OwnerCredentialFile.MaximumBytes + 1)));
    }

    [Fact]
    public void RateLimiter_BlocksAfterRepeatedFailures_AndResets()
    {
        var limiter = new OwnerActivationLimiter(maxFailures: 2);
        Assert.False(limiter.IsBlocked("ip"));
        limiter.RegisterFailure("ip");
        Assert.False(limiter.IsBlocked("ip"));
        limiter.RegisterFailure("ip");
        Assert.True(limiter.IsBlocked("ip"));
        limiter.Reset("ip");
        Assert.False(limiter.IsBlocked("ip"));
    }
}
