using AttendanceSystem.Application.DTOs.Devices;
using AttendanceSystem.Application.DTOs.Notifications;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.UnitTests.Fleet;

public sealed class DeviceFleetTests
{
    private static AppDbContext Database() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Theory]
    [InlineData("AuthenticationFailed", "auth-failed")]
    [InlineData("InvalidCredentials", "auth-failed")]
    [InlineData("NetworkUnreachable", "offline")]
    [InlineData("Timeout", "offline")]
    [InlineData("InvalidResponse", "degraded")]
    [InlineData("UnsupportedOperation", "degraded")]
    public void HealthUsesRecordedErrorRatherThanGuessing(string code, string expected)
    {
        var device = new AppDevice { Status = "error", LastErrorCode = code };
        Assert.Equal(expected, FleetHealth.Status(device));
        device.IsEnabled = false;
        Assert.Equal("disabled", FleetHealth.Status(device));
    }

    [Fact]
    public async Task OperationGuardRejectsConflictsAndReleasesOnDispose()
    {
        await using var db = Database();
        var id = Guid.NewGuid();
        var other = Guid.NewGuid();
        await using (var sync = await DeviceFleetOperation.TryAcquireAsync(db, id, default, synchronization: true))
        {
            Assert.NotNull(sync);
            Assert.Null(await DeviceFleetOperation.TryAcquireAsync(db, id, default));
            Assert.Contains(DeviceFleetOperation.Key(id), await DeviceFleetOperation.ActiveKeysAsync(db, default, true));
            await using var independent = await DeviceFleetOperation.TryAcquireAsync(db, other, default);
            Assert.NotNull(independent);
            Assert.DoesNotContain(DeviceFleetOperation.Key(other), await DeviceFleetOperation.ActiveKeysAsync(db, default, true));
        }
        await using var next = await DeviceFleetOperation.TryAcquireAsync(db, id, default);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task OperationalAlertDedupPersistsUntilResolvedAndAcknowledgementIsSeparateFromRead()
    {
        await using var db = Database();
        var service = new DeviceNotificationService(db);
        var user = Guid.NewGuid();
        var device = Guid.NewGuid();
        var alert = new DeviceNotificationCreate(NotificationCategories.AuthenticationFailure, "critical", "Authentication failed", "Verify credentials.", device);
        var first = await service.CreateAsync(alert);
        Assert.NotNull(first);
        var row = await db.DeviceNotifications.SingleAsync();
        row.CreatedAt = DateTimeOffset.UtcNow.AddDays(-2);
        await db.SaveChangesAsync();
        Assert.Null(await service.CreateAsync(alert));
        Assert.True(await service.AcknowledgeAsync(user, row.Id));
        Assert.True(await service.AcknowledgeAsync(user, row.Id));
        Assert.Single(await db.AuditLogs.ToListAsync());
        Assert.Empty(await db.DeviceNotificationReads.ToListAsync());
        var page = await service.ListAsync(user, 1, 10, null, null, null, null);
        Assert.NotNull(Assert.Single(page.Items).AcknowledgedAt);
        Assert.True(await service.MarkReadAsync(user, row.Id));
        row.ResolvedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.NotNull(await service.CreateAsync(alert));
    }

    [Fact]
    public async Task CancellationWatcherObservesPersistedRequestFromIndependentScope()
    {
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection().AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name));
        await using var provider = services.BuildServiceProvider();
        var id = Guid.NewGuid();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.DeviceSyncRuns.Add(new AppDeviceSyncRun { Id = id, DeviceId = Guid.NewGuid(), StartedAt = DateTimeOffset.UtcNow, CancelRequestedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        using var active = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await DeviceSyncCancellation.WatchAsync(provider.GetRequiredService<IServiceScopeFactory>(), id, active, timeout.Token, NullLogger.Instance);
        Assert.True(active.IsCancellationRequested);
    }

    [Fact]
    public void RetryDelayIsBoundedAndMiddlewareRecoveryIsExplicit()
    {
        Assert.Equal(TimeSpan.FromMinutes(30), DeviceSyncService.NextDelay(99, 3600));
        Assert.Contains("middleware", FleetHealth.Recovery(DeviceErrorCode.Timeout, "anviz-local"));
        Assert.DoesNotContain("middleware", FleetHealth.Recovery(DeviceErrorCode.Timeout, "zkteco"));
    }
}
