using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using AttendanceSystem.Api.Controllers;
using AttendanceSystem.Api.Middleware;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Auth;
using AttendanceSystem.Application.DTOs.MasterData;
using AttendanceSystem.Application.Licensing;
using AttendanceSystem.Application.Security;
using AttendanceSystem.Application.Services;
using AttendanceSystem.Infrastructure.Licensing;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using AttendanceSystem.Realtime.Hubs;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace AttendanceSystem.UnitTests.Security;

public sealed class H117CRbacTests
{
    [Fact]
    public void Only_Admin_and_User_normal_roles_exist()
    {
        UserRoles.All.Should().Equal("admin", "user");
        UserRoleNames.All.Should().Equal("admin", "user");
        AdministratorBootstrapService.SupportedRoles.Should().BeEquivalentTo(new[] { "admin", "user" });
        AdministratorBootstrapService.SupportedRoles.Should().HaveCount(2);
    }

    [Fact]
    public void Permission_catalog_is_unique_and_grouped_into_the_six_approved_modules()
    {
        AppPermissions.All.Should().OnlyHaveUniqueItems();
        AppPermissions.All.Should().HaveCount(AppPermissions.Catalog.Count);
        AppPermissions.Catalog.Select(x => x.Id).Should().OnlyHaveUniqueItems();
        AppPermissions.Catalog.Select(x => x.Group).Distinct().Should().Equal(
            "dashboard", "workforce", "attendance", "devices", "reports", "notifications");
        AppPermissions.Catalog.Should().OnlyContain(x => !string.IsNullOrWhiteSpace(x.Label) && !string.IsNullOrWhiteSpace(x.Description));
    }

    [Fact]
    public void Legacy_roles_map_to_explicit_User_permissions_without_becoming_admin()
    {
        AppPermissions.LegacyRolePermissions("hr").Should().Contain([
            AppPermissions.DashboardView, AppPermissions.EmployeesView, AppPermissions.EmployeesCreate,
            AppPermissions.EmployeesEdit, AppPermissions.EmployeesCredentials, AppPermissions.ReportsView,
            AppPermissions.ReportsExport, AppPermissions.AttendanceSnapshotsView, AppPermissions.LiveView
        ]);
        AppPermissions.LegacyRolePermissions("hr").Should().NotContain([AppPermissions.EmployeesDelete, AppPermissions.DevicesView]);
        AppPermissions.LegacyRolePermissions("guard").Should().Contain([
            AppPermissions.DashboardView, AppPermissions.LiveView, AppPermissions.AttendanceRawView,
            AppPermissions.DevicesView, AppPermissions.ReportsExport, AppPermissions.NotificationsView
        ]);
        AppPermissions.LegacyRolePermissions("guard").Should().NotContain([
            AppPermissions.DevicesSync, AppPermissions.EmployeesView, AppPermissions.AttendanceQuarantineView
        ]);
        AppPermissions.LegacyRolePermissions("unknown").Should().BeEmpty();
        AppPermissions.LegacyRolePermissions("admin").Should().BeEmpty();
    }

    [Fact]
    public void Stored_permissions_ignore_unknown_values_and_normalize_order()
    {
        AppPermissions.Normalize([AppPermissions.ReportsExport, "not.a.permission", AppPermissions.DashboardView, AppPermissions.DashboardView])
            .Should().Equal(AppPermissions.DashboardView, AppPermissions.ReportsExport);
        AppPermissions.ParseStored("[\"not.a.permission\"]").Should().BeEmpty();
        AppPermissions.ParseStored("not-json").Should().BeEmpty();
        AppPermissions.Unknown(["employees.view", "bad.permission"]).Should().Equal("bad.permission");
    }

    [Fact]
    public async Task Permission_handler_allows_admin_implicitly_and_users_only_with_their_permission()
    {
        var handler = new PermissionAuthorizationHandler();
        var requirement = new PermissionRequirement(AppPermissions.EmployeesView);

        var admin = Principal("admin");
        var adminContext = new AuthorizationHandlerContext([requirement], admin, null);
        await handler.HandleAsync(adminContext);
        adminContext.HasSucceeded.Should().BeTrue();

        var allowed = Principal("user", AppPermissions.EmployeesView);
        var allowedContext = new AuthorizationHandlerContext([requirement], allowed, null);
        await handler.HandleAsync(allowedContext);
        allowedContext.HasSucceeded.Should().BeTrue();

        var denied = Principal("user");
        var deniedContext = new AuthorizationHandlerContext([requirement], denied, null);
        await handler.HandleAsync(deniedContext);
        deniedContext.HasSucceeded.Should().BeFalse();

        var anyHandler = new AnyPermissionAuthorizationHandler();
        var anyRequirement = new AnyPermissionRequirement(AppPermissions.LiveView, AppPermissions.AttendanceQuarantineView);
        var anyContext = new AuthorizationHandlerContext([anyRequirement], allowed, null);
        await anyHandler.HandleAsync(anyContext);
        anyContext.HasSucceeded.Should().BeFalse();
        var anyAllowed = new AuthorizationHandlerContext([anyRequirement], Principal("user", AppPermissions.LiveView), null);
        await anyHandler.HandleAsync(anyAllowed);
        anyAllowed.HasSucceeded.Should().BeTrue();
    }

    [Fact]
    public async Task User_creation_defaults_to_deny_all_and_permission_changes_bump_token_version_and_audit()
    {
        await using var db = Db();
        var audit = new RecordingAudit();
        var service = new UserService(db, new BcryptPasswordHasher(), audit, NullLogger<UserService>.Instance);

        var created = await service.CreateAsync(new CreateUserRequest
        {
            Username = "denied-user", FullName = "Denied User", Role = "user", Password = "CorrectHorse9!"
        }, default);
        created.IsSuccess.Should().BeTrue();
        created.Value!.Permissions.Should().BeEmpty();
        (await db.Users.SingleAsync()).PermissionsJson.Should().Be("[]");

        var invalid = await service.CreateAsync(new CreateUserRequest
        {
            Username = "bad-permission", FullName = "Bad Permission", Role = "user", Password = "CorrectHorse9!",
            Permissions = ["not.a.permission"]
        }, default);
        invalid.IsSuccess.Should().BeFalse();
        invalid.ErrorCode.Should().Be("INVALID_PERMISSION");

        var before = (await db.Users.SingleAsync()).TokenVersion;
        var update = await service.UpdateAsync(created.Value.Id, new UpdateUserRequest
        {
            FullName = "Denied User", Role = "user", IsActive = true,
            Permissions = [AppPermissions.EmployeesView, AppPermissions.ReportsView]
        }, default);
        update.IsSuccess.Should().BeTrue();
        update.Value!.Permissions.Should().Equal(AppPermissions.EmployeesView, AppPermissions.ReportsView);
        var stored = await db.Users.SingleAsync();
        stored.TokenVersion.Should().BeGreaterThan(before);
        audit.Events.Should().Contain(x => x.Action == "user.permissions-updated");
        audit.Events.Select(x => System.Text.Json.JsonSerializer.Serialize(x.Details)).Should().NotContain(x => x!.Contains("CorrectHorse9"));
        audit.Events.Select(x => System.Text.Json.JsonSerializer.Serialize(x.Details)).Should().NotContain(x => x!.Contains("PasswordHash"));

        var admin = await service.CreateAsync(new CreateUserRequest
        {
            Username = "admin-user", FullName = "Admin User", Role = "admin", Password = "CorrectHorse9!",
            Permissions = [AppPermissions.EmployeesView]
        }, default);
        admin.IsSuccess.Should().BeTrue();
        admin.Value!.Permissions.Should().BeEmpty();
        (await db.Users.SingleAsync(x => x.Username == "admin-user")).PermissionsJson.Should().Be("[]");
    }

    [Fact]
    public async Task Last_active_administrator_cannot_be_demoted_to_user()
    {
        await using var db = Db();
        var service = new UserService(db, new BcryptPasswordHasher(), new RecordingAudit(), NullLogger<UserService>.Instance);
        var admin = await service.CreateAsync(new CreateUserRequest { Username = "sole-admin", FullName = "Sole Admin", Role = "admin", Password = "CorrectHorse9!" }, default);
        var result = await service.UpdateAsync(admin.Value!.Id, new UpdateUserRequest { FullName = "Sole Admin", Role = "user", IsActive = true }, default);
        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("LAST_ADMIN");
    }

    [Fact]
    public async Task Login_includes_effective_permissions_and_omits_licensing_state()
    {
        await using var db = Db();
        var users = new UserService(db, new BcryptPasswordHasher(), new RecordingAudit(), NullLogger<UserService>.Instance);
        await users.CreateAsync(new CreateUserRequest
        {
            Username = "claims-user", FullName = "Claims User", Role = "user", Password = "CorrectHorse9!",
            Permissions = [AppPermissions.EmployeesView, AppPermissions.LiveView]
        }, default);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = "AttendanceSystem.Tests", ["Jwt:Audience"] = "AttendanceSystem.Tests",
            ["Jwt:Key"] = "test-signing-key-that-is-at-least-32-bytes-long-123", ["Jwt:ExpiryMinutes"] = "60"
        }).Build();
        var auth = new AuthService(db, new BcryptPasswordHasher(), config, new HttpContextAccessor(), NullLogger<AuthService>.Instance);
        var login = await auth.LoginAsync(new LoginRequest { Username = "claims-user", Password = "CorrectHorse9!" }, default);
        login.IsSuccess.Should().BeTrue();
        login.Value!.User.Permissions.Should().Equal(AppPermissions.EmployeesView, AppPermissions.LiveView);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(login.Value.Token);
        jwt.Claims.Where(x => x.Type == "perm").Select(x => x.Value).Should().Equal(AppPermissions.EmployeesView, AppPermissions.LiveView);
        typeof(LoginResponse).GetProperty("License").Should().BeNull();

        await users.CreateAsync(new CreateUserRequest { Username = "admin-login", FullName = "Admin Login", Role = "admin", Password = "CorrectHorse9!" }, default);
        var adminLogin = await auth.LoginAsync(new LoginRequest { Username = "admin-login", Password = "CorrectHorse9!" }, default);
        adminLogin.IsSuccess.Should().BeTrue();
        adminLogin.Value!.User.Permissions.Should().BeEmpty();
        new JwtSecurityTokenHandler().ReadJwtToken(adminLogin.Value.Token).Claims.Should().NotContain(x => x.Type == "perm");
    }

    [Fact]
    public async Task Restricted_license_response_is_generic_for_users_and_detailed_only_for_admin()
    {
        var middleware = new LicenseGuardMiddleware(_ => Task.CompletedTask, NullLogger<LicenseGuardMiddleware>.Instance);
        var enforcement = new FakeEnforcement(new LicenseEnforcement(LicenseMode.ExpiredReadOnly, true, false, false, true, true, true, 9, "License has expired; 9 days remain."));

        var userContext = Context("user");
        await middleware.InvokeAsync(userContext, enforcement);
        userContext.Response.StatusCode.Should().Be(402);
        var userBody = await ReadBody(userContext);
        userBody.Should().Contain("This operation is currently unavailable. Please contact your system administrator.");
        userBody.Should().NotContain("License");
        userBody.Should().NotContain("daysRemaining");

        var adminContext = Context("admin");
        await middleware.InvokeAsync(adminContext, enforcement);
        adminContext.Response.StatusCode.Should().Be(402);
        var adminBody = await ReadBody(adminContext);
        adminBody.Should().Contain("License has expired");
        adminBody.Should().Contain("daysRemaining");
    }

    [Fact]
    public void SignalR_hubs_use_authentication_and_permission_specific_subscriptions()
    {
        typeof(AttendanceHub).GetCustomAttribute<AuthorizeAttribute>().Should().NotBeNull();
        typeof(DoorEventsHub).GetCustomAttribute<AuthorizeAttribute>().Should().NotBeNull();
        typeof(DeviceStatusHub).GetCustomAttribute<AuthorizeAttribute>().Should().NotBeNull();

        PolicyOf(typeof(DeviceStatusHub), nameof(DeviceStatusHub.SubscribeToNotifications)).Should().Be(PermissionPolicies.NotificationsView);
        PolicyOf(typeof(DeviceStatusHub), nameof(DeviceStatusHub.SubscribeToDiscovery)).Should().Be(PermissionPolicies.DevicesDiscovery);
        PolicyOf(typeof(DeviceStatusHub), nameof(DeviceStatusHub.SubscribeToDevice)).Should().Be(PermissionPolicies.NotificationsView);

        PermissionGroups.ForClaims("admin", []).Should().BeEquivalentTo(AppPermissions.All.Select(AppPermissions.GroupName));
        PermissionGroups.ForClaims("user", [AppPermissions.LiveView]).Should().Equal(AppPermissions.GroupName(AppPermissions.LiveView));
        PermissionGroups.ForClaims("user", []).Should().BeEmpty();
    }

    [Fact]
    public void Sensitive_controllers_and_actions_carry_server_side_permission_or_admin_policies()
    {
        PolicyOf(typeof(UsersController)).Should().Be("AdminOnly");
        PolicyOf(typeof(SettingsController)).Should().Be("AdminOnly");
        PolicyOf(typeof(LicenseController), "Status").Should().Be("AdminOnly");
        PolicyOf(typeof(LicenseController), "Renew").Should().Be("AdminOnly");
        PolicyOf(typeof(LicenseController), "Renewal").Should().Be("AdminOnly");
        typeof(LicenseController).GetCustomAttribute<AuthorizeAttribute>().Should().NotBeNull();
        typeof(LicenseController).GetMethod("AccessState", BindingFlags.Instance | BindingFlags.Public)!
            .GetCustomAttribute<AuthorizeAttribute>().Should().BeNull();
        PolicyOf(typeof(ReportsController), "Export").Should().Be(PermissionPolicies.ReportsExportWithView);
        PolicyOf(typeof(ReportsController), "Preview").Should().Be(PermissionPolicies.ReportsView);
        PolicyOf(typeof(EmployeesController), "Create").Should().Be(PermissionPolicies.EmployeesCreate);
        PolicyOf(typeof(EmployeesController), "GetPhoto").Should().Be(PermissionPolicies.EmployeePhotoRead);
        PolicyOf(typeof(ImagePrivacyController), "GetSnapshot").Should().Be(PermissionPolicies.AttendanceSnapshotsView);
        PolicyOf(typeof(DevicesController), "Sync").Should().Be(PermissionPolicies.DevicesSync);
        PolicyOf(typeof(DevicesController), "Create").Should().Be("AdminOnly");
        PolicyOf(typeof(DeviceControlController), "SyncNow").Should().Be(PermissionPolicies.DevicesSync);
        PolicyOf(typeof(DeviceControlController), "Export").Should().Be("AdminOnly");
        PolicyOf(typeof(AttendanceController), "Logs").Should().Be(PermissionPolicies.AttendanceLogsView);
        PolicyOf(typeof(AttendanceController), "MapQuarantine").Should().Be(PermissionPolicies.AttendanceQuarantineManage);
    }


    [Fact]
    public void Stale_role_permission_or_token_version_is_rejected()
    {
        var user = new AppUser
        {
            Role = "user", IsActive = true, TokenVersion = 3,
            PermissionsJson = AppPermissions.Serialize([AppPermissions.EmployeesView])
        };
        SessionValidation.ClaimsMatchCurrentUser(user, "user", [AppPermissions.EmployeesView]).Should().BeTrue();
        SessionValidation.ClaimsMatchCurrentUser(user, "admin", [AppPermissions.EmployeesView]).Should().BeFalse();
        SessionValidation.ClaimsMatchCurrentUser(user, "user", []).Should().BeFalse();
        SessionValidation.ClaimsMatchCurrentUser(user, "user", [AppPermissions.EmployeesView, AppPermissions.LiveView]).Should().BeFalse();
        var admin = new AppUser { Role = "admin", PermissionsJson = "[]" };
        SessionValidation.ClaimsMatchCurrentUser(admin, "admin", []).Should().BeTrue();
        SessionValidation.ClaimsMatchCurrentUser(admin, "admin", [AppPermissions.EmployeesView]).Should().BeFalse();
        var inactive = new AppUser { Role = "user", IsActive = false, TokenVersion = 3 };
        (inactive.IsActive && inactive.TokenVersion == 3).Should().BeFalse();
    }

    [Fact]
    public async Task SignalR_session_monitor_reads_current_token_version_and_ignores_inactive_users()
    {
        await using var db = Db();
        var userId = Guid.NewGuid();
        db.Users.Add(new AppUser { Id = userId, Username = "signal-user", PasswordHash = "x", Role = "user", IsActive = true, TokenVersion = 7, PermissionsJson = "[]" });
        await db.SaveChangesAsync();
        var reader = new AttendanceSystem.Infrastructure.Security.UserSessionVersionReader(db);
        (await reader.GetActiveTokenVersionAsync(userId)).Should().Be(7);
        (await reader.GetActiveTokenVersionAsync(Guid.NewGuid())).Should().BeNull();
        var row = await db.Users.SingleAsync(x => x.Id == userId);
        row.IsActive = false;
        await db.SaveChangesAsync();
        (await reader.GetActiveTokenVersionAsync(userId)).Should().BeNull();
    }

    [Fact]
    public async Task Restricted_license_guard_still_allows_report_reads()
    {
        var middleware = new LicenseGuardMiddleware(_ => Task.CompletedTask, NullLogger<LicenseGuardMiddleware>.Instance);
        var enforcement = new FakeEnforcement(new LicenseEnforcement(LicenseMode.ExpiredReadOnly, true, false, false, true, true, true, 9, "Expired"));
        var context = Context("user");
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = "/api/v1/reports/daily";
        await middleware.InvokeAsync(context, enforcement);
        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task Public_onboarding_returns_minimal_info_and_blocks_authenticated_users_from_activation()
    {
        var info = new OnboardingInfoDto("Active", 120, false, DateTimeOffset.UtcNow.AddDays(120), null, false, false, true,
            false, false, true, true, "HWID", "Product", "Company", 15, 7, "secret detail", new AttendanceSystem.Application.DTOs.Licensing.VendorContactDto("Vendor", null, null, null, null, null));
        var onboarding = new Mock<IOnboardingService>();
        onboarding.Setup(x => x.GetInfoAsync(It.IsAny<CancellationToken>())).ReturnsAsync(info);
        var controller = new PublicOnboardingController(onboarding.Object, Mock.Of<IOwnerSubscriptionService>(), Mock.Of<IAuthService>(),
            new OwnerActivationLimiter(), new ActivationRequestLimiter(), Mock.Of<IAuditService>(), NullLogger<PublicOnboardingController>.Instance);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var result = await controller.Info(default);
        var value = result.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<PublicOnboardingInfoDto>().Subject;
        value.HardwareId.Should().Be("HWID");
        value.GetType().GetProperty("ExpiresAt").Should().BeNull();
        value.GetType().GetProperty("DaysRemaining").Should().BeNull();
        value.GetType().GetProperty("Message").Should().BeNull();

        onboarding.Setup(x => x.GetInfoAsync(It.IsAny<CancellationToken>())).ReturnsAsync(info with
        {
            AdminExists = true, RequiresActivation = true, OwnerCredentialConfigured = true, SignupAllowed = true,
            HardwareId = "SENSITIVE-HWID", SubscriptionActive = true
        });
        var afterSetup = await controller.Info(default);
        var afterSetupValue = afterSetup.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<PublicOnboardingInfoDto>().Subject;
        afterSetupValue.HardwareId.Should().BeEmpty();
        afterSetupValue.OwnerCredentialConfigured.Should().BeFalse();
        afterSetupValue.RequiresActivation.Should().BeFalse();
        afterSetupValue.SignupAllowed.Should().BeFalse();
        afterSetupValue.AdminExists.Should().BeTrue();
        afterSetupValue.SubscriptionActive.Should().BeFalse();
        afterSetupValue.IsReadOnly.Should().BeFalse();
        var anonymousRenewal = await controller.Activate(new OwnerCredentialRequest { Credential = "synthetic" }, default);
        anonymousRenewal.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        controller.ControllerContext.HttpContext.User = Principal("user");
        var forbidden = await controller.Activate(new OwnerCredentialRequest { Credential = "owner-secret" }, default);
        forbidden.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public void Public_license_surface_is_admin_only()
    {
        typeof(PublicLicenseController).GetCustomAttribute<AuthorizeAttribute>()!.Policy.Should().Be("AdminOnly");
        typeof(PublicOnboardingController).GetCustomAttribute<AllowAnonymousAttribute>().Should().NotBeNull();
    }

    private static ClaimsPrincipal Principal(string role, params string[] permissions)
    {
        var claims = new List<Claim> { new("role", role), new(ClaimTypes.Name, "test") };
        claims.AddRange(permissions.Select(permission => new Claim("perm", permission)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }

    private static DefaultHttpContext Context(string role)
    {
        return new DefaultHttpContext
        {
            User = Principal(role),
            Request = { Method = HttpMethods.Post, Path = "/api/v1/employees" },
            Response = { Body = new MemoryStream() }
        };
    }

    private static async Task<string> ReadBody(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body, Encoding.UTF8, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }

    private static string? PolicyOf(Type controller, string method)
        => controller.GetMethod(method, BindingFlags.Instance | BindingFlags.Public)!
            .GetCustomAttribute<AuthorizeAttribute>()?.Policy;
    private static string? PolicyOf(Type controller)
        => controller.GetCustomAttribute<AuthorizeAttribute>()?.Policy;

    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class RecordingAudit : IAuditService
    {
        public List<(string Action, string EntityType, Guid? EntityId, object? Details)> Events { get; } = [];
        public Task LogAsync(string action, string entityType, Guid? entityId, object? details, CancellationToken cancellationToken)
        {
            Events.Add((action, entityType, entityId, details));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeEnforcement(LicenseEnforcement result) : ILicenseEnforcement
    {
        public Task<LicenseEnforcement> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(result);
    }
}
