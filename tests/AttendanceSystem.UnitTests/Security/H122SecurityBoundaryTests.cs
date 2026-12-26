using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using System.Security.Cryptography;
using AttendanceSystem.Api.Controllers;
using AttendanceSystem.Api.Extensions;
using AttendanceSystem.Infrastructure.Security;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace AttendanceSystem.UnitTests.Security;

public sealed class H122SecurityBoundaryTests
{
    [Fact]
    public void Password_hashes_are_salted_and_wrong_passwords_are_rejected()
    {
        var hasher = new BcryptPasswordHasher();
        var password = "SyntheticExample9!";
        var first = hasher.Hash(password);
        var second = hasher.Hash(password);
        Assert.NotEqual(first, second);
        Assert.NotEqual(password, first);
        Assert.True(hasher.Verify(password, first));
        Assert.False(hasher.Verify(password + "x", first));
    }

    [Fact]
    public void Login_throttle_blocks_fifth_failure_and_normalizes_username()
    {
        var limiter = new LoginAttemptLimiter();
        const string ip = "192.0.2.10";
        for (var i = 0; i < 4; i++) limiter.RegisterFailure(" Synthetic ", ip);
        Assert.False(limiter.IsBlocked("synthetic", ip));
        limiter.RegisterFailure("SYNTHETIC", ip);
        Assert.True(limiter.IsBlocked("synthetic", ip));
        Assert.False(limiter.IsBlocked("other", ip));
        limiter.Reset("synthetic", ip);
        Assert.False(limiter.IsBlocked("synthetic", ip));
    }

    [Fact]
    public void Jwt_validation_rejects_wrong_signature_issuer_audience_algorithm_and_expiry()
    {
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = "synthetic-issuer", ["Jwt:Audience"] = "synthetic-audience",
            ["Jwt:Key"] = key, ["Jwt:ExpiryMinutes"] = "10"
        }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddJwtAuthentication(config);
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        var handler = new JwtSecurityTokenHandler();
        string Token(string issuer = "synthetic-issuer", string audience = "synthetic-audience",
            string? alternateKey = null, string algorithm = SecurityAlgorithms.HmacSha256, bool expired = false, bool omitExpiry = false)
        {
            var secret = new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(alternateKey ?? key));
            return handler.WriteToken(new JwtSecurityToken(issuer, audience,
                expires: omitExpiry ? null : DateTime.UtcNow.AddMinutes(expired ? -5 : 5),
                signingCredentials: new SigningCredentials(secret, algorithm)));
        }
        Assert.NotNull(handler.ValidateToken(Token(), options.TokenValidationParameters, out _));
        Assert.ThrowsAny<SecurityTokenException>(() => handler.ValidateToken(Token(alternateKey: Convert.ToHexString(RandomNumberGenerator.GetBytes(32))), options.TokenValidationParameters, out _));
        Assert.ThrowsAny<SecurityTokenException>(() => handler.ValidateToken(Token(issuer: "wrong"), options.TokenValidationParameters, out _));
        Assert.ThrowsAny<SecurityTokenException>(() => handler.ValidateToken(Token(audience: "wrong"), options.TokenValidationParameters, out _));
        Assert.ThrowsAny<SecurityTokenException>(() => handler.ValidateToken(Token(algorithm: SecurityAlgorithms.HmacSha384), options.TokenValidationParameters, out _));
        Assert.ThrowsAny<SecurityTokenException>(() => handler.ValidateToken(Token(expired: true), options.TokenValidationParameters, out _));
        Assert.ThrowsAny<SecurityTokenException>(() => handler.ValidateToken(Token(omitExpiry: true), options.TokenValidationParameters, out _));
    }

    [Fact]
    public void All_controller_http_actions_require_authentication_except_explicit_onboarding_and_login()
    {
        var anonymous = new List<string>();
        var controllers = typeof(AuthController).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t));
        var count = 0;
        foreach (var controller in controllers)
        foreach (var action in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                     .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any()))
        {
            count++;
            var name = controller.Name + "." + action.Name;
            if (controller.IsDefined(typeof(AllowAnonymousAttribute)) || action.IsDefined(typeof(AllowAnonymousAttribute)))
                anonymous.Add(name);
            else Assert.True(controller.IsDefined(typeof(AuthorizeAttribute)) || action.IsDefined(typeof(AuthorizeAttribute)), name);
        }
        Assert.True(count > 100);
        Assert.Equal(new[] { "AuthController.Login", "PublicOnboardingController.Activate", "PublicOnboardingController.Administrator", "PublicOnboardingController.Info" }, anonymous.OrderBy(n => n, StringComparer.Ordinal));
    }
}
