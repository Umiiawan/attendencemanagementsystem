using System.Text.Json;
using AttendanceSystem.Api.Controllers;
using AttendanceSystem.DAL;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using AttendanceSystem.IntegrationTests.Api;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.IntegrationTests.Fleet;

public sealed class DeviceFleetPostgresTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
{
    [Fact]
    public async Task DeviceLockAndCredentialSafeFleetProjection()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(fixture.ConnectionString).Options;
        await using var first = new AppDbContext(options);
        await using var second = new AppDbContext(options);
        await first.Database.MigrateAsync();
        var id = Guid.NewGuid();
        var device = new AppDevice { Id = id, Name = "Synthetic fleet fixture", Brand = "dahua", Model = "ASI6213J-MW",
            IpAddress = "192.168.100.222", Port = 443, Protocol = "https", CredentialsEncrypted = "synthetic-ciphertext-marker",
            ScheduledSyncEnabled = false, SyncCursor = "synthetic-opaque-cursor", Status = "error", LastErrorCode = "AuthenticationFailed" };
        first.Devices.Add(device);
        await first.SaveChangesAsync();
        try
        {
            var persisted = await second.Devices.AsNoTracking().SingleAsync(x => x.Id == id);
            Assert.False(persisted.ScheduledSyncEnabled);
            await using (var operation = await DeviceFleetOperation.TryAcquireAsync(first, id, default, synchronization: true))
            {
                Assert.NotNull(operation);
                Assert.Null(await DeviceFleetOperation.TryAcquireAsync(second, id, default));
                Assert.Contains(DeviceFleetOperation.Key(id), await DeviceFleetOperation.ActiveKeysAsync(second, default, true));
            }
            await using (var operation = await DeviceFleetOperation.TryAcquireAsync(second, id, default)) Assert.NotNull(operation);
            var controller = new DeviceControlController(second, null!, new DeviceDriverFactory(NullLoggerFactory.Instance));
            var result = Assert.IsType<JsonResult>(await controller.GetDevice(id, default));
            var json = JsonSerializer.Serialize(result.Value);
            Assert.DoesNotContain("synthetic-ciphertext-marker", json);
            Assert.DoesNotContain("synthetic-opaque-cursor", json);
            using var parsed = JsonDocument.Parse(json);
            Assert.True(parsed.RootElement.GetProperty("Device").GetProperty("CredentialsEncrypted").GetBoolean());
            Assert.Equal("auth-failed", parsed.RootElement.GetProperty("Device").GetProperty("Status").GetString());
            var export = Assert.IsType<JsonResult>(await controller.Export(id, default));
            Assert.DoesNotContain("synthetic-ciphertext-marker", JsonSerializer.Serialize(export.Value));
        }
        finally
        {
            first.Devices.Remove(device);
            await first.SaveChangesAsync();
        }
    }
}
