using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Common.Network;
using AttendanceSystem.Application.Common.Network.Discovery;

namespace AttendanceSystem.Application.DeviceDiscovery;

public interface IDiscoveryCoordinator
{
    Task<DiscoveryScanResult> StartScanAsync(
        IEnumerable<NetworkInterfaceInfo> interfaces,
        CancellationToken cancellationToken,
        IReadOnlyCollection<IPAddress>? knownAddresses = null);

    Task CancelScanAsync();

    DiscoveryScanStatus GetScanStatus();

    IEnumerable<NetworkCandidate> GetScanResults();
}

public record DiscoveryScanResult
{
    public bool Success { get; }
    public string? Message { get; }

    public DiscoveryScanResult(bool success, string? message = null)
    {
        Success = success;
        Message = message;
    }
}

public record DiscoveryScanStatus
{
    public ScanState State { get; }
    public int Progress { get; }
    public DateTime? StartedAt { get; }
    public DateTime? CompletedAt { get; }

    public DiscoveryScanStatus(ScanState state, int progress, DateTime? startedAt, DateTime? completedAt)
    {
        State = state;
        Progress = progress;
        StartedAt = startedAt;
        CompletedAt = completedAt;
    }
}

public enum ScanState
{
    Idle,
    Scanning,
    Completed,
    Cancelled,
    Failed,
    Incomplete
}
