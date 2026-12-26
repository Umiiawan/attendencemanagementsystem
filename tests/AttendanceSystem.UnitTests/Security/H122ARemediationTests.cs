using System.Security.Claims;
using AttendanceSystem.Api.Extensions;
using AttendanceSystem.Application.Security;
using AttendanceSystem.Application.DTOs.Auth;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace AttendanceSystem.UnitTests.Security;

public sealed class H122ARemediationTests
{
    [Fact]
    public void Atomic_throttle_reserves_only_five_concurrent_attempts()
    {
        var limiter = new LoginAttemptLimiter();
        var admitted = 0;
        Parallel.For(0, 50, _ => { if (limiter.TryBeginAttempt("same", "192.0.2.1")) Interlocked.Increment(ref admitted); });
        Assert.Equal(5, admitted);
        for (var i = 0; i < 50; i++) Assert.True(limiter.TryBeginAttempt($"other-{i}", "192.0.2.2"));
        Assert.False(limiter.TryBeginAttempt("new", "192.0.2.2"));
        for (var i = 0; i < 20; i++) Assert.True(limiter.TryBeginAttempt("shared", $"192.0.2.{i+30}"));
        Assert.False(limiter.TryBeginAttempt("shared", "192.0.2.99"));
    }

    [Fact]
    public async Task Logout_revokes_existing_account_version_and_weak_password_changes_are_rejected()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var hasher = new BcryptPasswordHasher();
        const string password = "SyntheticPass9!";
        var user = new AppUser { Id = Guid.NewGuid(), IsActive = true, Username = "synthetic", Role = "user", TokenVersion = 7, PasswordHash = hasher.Hash(password) };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", user.Id.ToString()), new Claim("tv", "7") }, "test")) };
        var service = new AuthService(db, hasher, new ConfigurationBuilder().Build(), new HttpContextAccessor { HttpContext = context }, NullLogger<AuthService>.Instance);
        Assert.False((await service.ChangePasswordAsync(new ChangePasswordRequest { OldPassword = password, NewPassword = "weakpass" }, default)).IsSuccess);
        Assert.NotNull(PasswordPolicy.Validate("Aa1!" + new string('é', 40)));
        Assert.True((await service.LogoutAsync(default)).IsSuccess);
        Assert.Equal(8, await new UserSessionVersionReader(db).GetActiveTokenVersionAsync(user.Id));
        Assert.False((await service.LogoutAsync(default)).IsSuccess);
    }

    [Fact]
    public async Task Restricted_license_still_permits_authenticated_logout_endpoint()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/api/v1/auth/logout";
        var enforcement = new Mock<AttendanceSystem.Application.Licensing.ILicenseEnforcement>();
        enforcement.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            new AttendanceSystem.Application.Licensing.LicenseEnforcement(AttendanceSystem.Application.Licensing.LicenseMode.ExpiredReadOnly,
                true, false, false, true, true, true, 0, "Expired"));
        var invoked = false;
        var middleware = new AttendanceSystem.Api.Middleware.LicenseGuardMiddleware(_ =>
        {
            invoked = true;
            return Task.CompletedTask;
        }, NullLogger<AttendanceSystem.Api.Middleware.LicenseGuardMiddleware>.Instance);
        await middleware.InvokeAsync(context, enforcement.Object);
        Assert.True(invoked);
        Assert.Equal(200, context.Response.StatusCode);
    }

    [Fact]
    public void Fallback_policy_requires_authenticated_user()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["Jwt:Key"] = new string('s', 40), ["Jwt:Issuer"] = "synthetic", ["Jwt:Audience"] = "synthetic", ["Jwt:ExpiryMinutes"] = "5"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging().AddJwtAuthentication(cfg);
        using var provider = services.BuildServiceProvider();
        var fallback = provider.GetRequiredService<IOptions<AuthorizationOptions>>().Value.FallbackPolicy;
        Assert.NotNull(fallback);
        Assert.Contains(fallback!.Requirements, x => x is Microsoft.AspNetCore.Authorization.Infrastructure.DenyAnonymousAuthorizationRequirement);
    }

    [Fact]
    public async Task Photo_storage_rejects_symlink_and_cross_employee_key()
    {
        if (OperatingSystem.IsWindows()) return; // Windows reparse/ACL behavior requires installer acceptance.
        var root = Path.Combine(Path.GetTempPath(), "h122a-photo-" + Guid.NewGuid().ToString("N"));
        var outside = Path.Combine(root, "outside");
        var storage = Path.Combine(root, "storage");
        Directory.CreateDirectory(outside);
        Directory.CreateDirectory(storage);
        try
        {
            var employee = Guid.NewGuid();
            var name = Guid.NewGuid() + ".jpg";
            var target = Path.Combine(outside, name);
            await File.WriteAllTextAsync(target, "synthetic");
            Directory.CreateSymbolicLink(Path.Combine(storage, employee.ToString()), outside);
            var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["EmployeePhotoStorage:Path"] = storage }).Build();
            var service = new EmployeePhotoStorage(cfg, Mock.Of<IHostEnvironment>(), NullLogger<EmployeePhotoStorage>.Instance);
            var key = $"{employee}/{name}";
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetAsync(employee, key, default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.DeleteAsync(employee, key, default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetAsync(Guid.NewGuid(), key, default));
            Assert.Equal("synthetic", await File.ReadAllTextAsync(target));
        }
        finally { Directory.Delete(root, true); }
    }
}
