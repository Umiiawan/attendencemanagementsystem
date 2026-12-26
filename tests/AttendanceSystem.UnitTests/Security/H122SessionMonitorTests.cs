using System.Security.Claims;
using AttendanceSystem.Application.Security;
using AttendanceSystem.Realtime.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AttendanceSystem.UnitTests.Security;

public sealed class H122SessionMonitorTests
{
    private sealed class TestHub : RoleGroupHub<IAttendanceClient>
    {
        public static Task Monitor(HubCallerContext context, IServiceScopeFactory factory)
            => RevalidateForConnectionLifetimeAsync(context, factory, TimeSpan.FromMilliseconds(20));
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("inactive")]
    [InlineData("error")]
    [InlineData("missing-reader")]
    [InlineData("expired")]
    [InlineData("missing-version")]
    [InlineData("timeout")]
    [InlineData("uncooperative-timeout")]
    public async Task Unverifiable_session_is_aborted(string scenario)
    {
        var context = new Mock<HubCallerContext>();
        var claims = new List<Claim>
        {
            new("sub", Guid.NewGuid().ToString()),
            new("exp", DateTimeOffset.UtcNow.AddMinutes(scenario == "expired" ? -1 : 1).ToUnixTimeSeconds().ToString())
        };
        if (scenario != "missing-version") claims.Add(new("tv", "3"));
        context.SetupGet(x => x.User).Returns(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
        var reader = new Mock<IUserSessionVersionReader>();
        var call = reader.Setup(x => x.GetActiveTokenVersionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()));
        if (scenario == "error") call.ThrowsAsync(new InvalidOperationException("synthetic store failure"));
        else if (scenario == "uncooperative-timeout") call.Returns(new TaskCompletionSource<int?>().Task);
        else if (scenario == "timeout") call.Returns(async (Guid _, CancellationToken ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return 3;
        });
        else call.ReturnsAsync(scenario == "inactive" ? (int?)null : 4);
        var services = new ServiceCollection();
        if (scenario != "missing-reader") services.AddSingleton(reader.Object);
        using var provider = services.BuildServiceProvider();
        await TestHub.Monitor(context.Object, provider.GetRequiredService<IServiceScopeFactory>()).WaitAsync(TimeSpan.FromSeconds(5));
        context.Verify(x => x.Abort(), Times.Once);
    }

    [Fact]
    public async Task Valid_connection_is_rechecked_and_aborted_when_version_changes()
    {
        var context = new Mock<HubCallerContext>();
        context.SetupGet(x => x.User).Returns(new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("sub", Guid.NewGuid().ToString()), new Claim("tv", "3"),
            new Claim("exp", DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds().ToString())
        }, "test")));
        var reader = new Mock<IUserSessionVersionReader>();
        reader.SetupSequence(x => x.GetActiveTokenVersionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(3).ReturnsAsync(4);
        using var provider = new ServiceCollection().AddSingleton(reader.Object).BuildServiceProvider();
        await TestHub.Monitor(context.Object, provider.GetRequiredService<IServiceScopeFactory>()).WaitAsync(TimeSpan.FromSeconds(5));
        reader.Verify(x => x.GetActiveTokenVersionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        context.Verify(x => x.Abort(), Times.Once);
    }
}
