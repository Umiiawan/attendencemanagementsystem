using System;

namespace AttendanceSystem.Application.Devices;

public enum DeviceLifecycleState
{
    NotConfigured,
    Disabled,
    Connecting,
    Online,
    Offline,
    Reconnecting,
    AuthenticationRequired,
    AuthenticationFailed,
    Synchronizing,
    SynchronizationFailed,
    Degraded
}

public record DeviceHealthStatus(
    Guid DeviceId,
    DeviceLifecycleState State,
    DateTime? LastConnectedAt,
    DateTime? LastSeenAt,
    DateTime? LastSynchronizedAt,
    int ConsecutiveFailures,
    DateTime? NextRetryAt,
    string? LastError,
    int RecordsRetrievedTotal,
    int RecordsAcceptedTotal
);
