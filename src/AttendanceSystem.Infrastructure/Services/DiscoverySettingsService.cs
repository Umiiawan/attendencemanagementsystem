using System.Text.Json;
using AttendanceSystem.Application.DeviceDiscovery;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class DiscoverySettingsService(AppDbContext db) : IDiscoverySettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<DiscoverySettingsDto> GetAsync(CancellationToken cancellationToken = default)
    {
        var setting = await db.DiscoverySettings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        if (setting is null)
        {
            setting = new AppDiscoverySetting { Id = 1, UpdatedAt = DateTimeOffset.UtcNow };
            db.DiscoverySettings.Add(setting);
            await db.SaveChangesAsync(cancellationToken);
        }
        return ToDto(setting);
    }

    public async Task<DiscoverySettingsDto> SaveAsync(SaveDiscoverySettingsRequest request, CancellationToken cancellationToken = default)
    {
        if (request.PeriodicIntervalSeconds is < 10 or > 3600)
            throw new ArgumentOutOfRangeException(nameof(request), "Periodic discovery interval must be between 10 and 3600 seconds.");
        var ids = (request.AuthorizedInterfaceIds ?? Array.Empty<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .Take(64)
            .ToArray();
        if (ids.Any(id => id.Length > 100))
            throw new ArgumentException("Authorized interface identifiers must be at most 100 characters.", nameof(request));

        var setting = await db.DiscoverySettings.SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        if (setting is null)
        {
            setting = new AppDiscoverySetting { Id = 1 };
            db.DiscoverySettings.Add(setting);
        }
        setting.AutoDiscoveryEnabled = request.AutoDiscoveryEnabled;
        setting.ScanOnStartup = request.ScanOnStartup;
        setting.ScanOnNetworkChanges = request.ScanOnNetworkChanges;
        setting.PeriodicDiscoveryEnabled = request.PeriodicDiscoveryEnabled;
        setting.PeriodicIntervalSeconds = request.PeriodicIntervalSeconds;
        setting.AuthorizedInterfaceIds = JsonSerializer.Serialize(ids, JsonOptions);
        setting.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(setting);
    }

    public async Task RecordScanStateAsync(string state, DateTimeOffset? completedAt, int resultCount, CancellationToken cancellationToken = default)
    {
        var setting = await db.DiscoverySettings.SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);
        if (setting is null)
        {
            setting = new AppDiscoverySetting { Id = 1 };
            db.DiscoverySettings.Add(setting);
        }
        setting.LastScanState = string.IsNullOrWhiteSpace(state) ? "Idle" : state;
        setting.LastScanResultCount = Math.Max(0, resultCount);
        if (string.Equals(setting.LastScanState, "Completed", StringComparison.OrdinalIgnoreCase))
            setting.LastCompletedScanAt = completedAt ?? DateTimeOffset.UtcNow;
        setting.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private static DiscoverySettingsDto ToDto(AppDiscoverySetting setting)
    {
        string[] ids;
        try { ids = JsonSerializer.Deserialize<string[]>(setting.AuthorizedInterfaceIds, JsonOptions) ?? Array.Empty<string>(); }
        catch (JsonException) { ids = Array.Empty<string>(); }
        return new(setting.AutoDiscoveryEnabled, setting.ScanOnStartup, setting.ScanOnNetworkChanges,
            setting.PeriodicDiscoveryEnabled, Math.Clamp(setting.PeriodicIntervalSeconds, 10, 3600),
            ids, setting.UpdatedAt, setting.LastCompletedScanAt, setting.LastScanState, setting.LastScanResultCount);
    }
}
