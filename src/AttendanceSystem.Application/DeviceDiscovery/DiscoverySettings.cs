using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AttendanceSystem.Application.DeviceDiscovery;

public sealed record DiscoverySettingsDto(
    bool AutoDiscoveryEnabled,
    bool ScanOnStartup,
    bool ScanOnNetworkChanges,
    bool PeriodicDiscoveryEnabled,
    int PeriodicIntervalSeconds,
    IReadOnlyList<string> AuthorizedInterfaceIds,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastCompletedScanAt,
    string LastScanState,
    int LastScanResultCount);

public sealed record SaveDiscoverySettingsRequest
{
    public bool AutoDiscoveryEnabled { get; init; } = true;
    public bool ScanOnStartup { get; init; } = true;
    public bool ScanOnNetworkChanges { get; init; } = true;
    public bool PeriodicDiscoveryEnabled { get; init; } = true;
    public int PeriodicIntervalSeconds { get; init; } = 60;
    public IReadOnlyList<string>? AuthorizedInterfaceIds { get; init; }
}

public interface IDiscoverySettingsService
{
    Task<DiscoverySettingsDto> GetAsync(CancellationToken cancellationToken = default);
    Task<DiscoverySettingsDto> SaveAsync(SaveDiscoverySettingsRequest request, CancellationToken cancellationToken = default);
    Task RecordScanStateAsync(string state, DateTimeOffset? completedAt, int resultCount, CancellationToken cancellationToken = default);
}
