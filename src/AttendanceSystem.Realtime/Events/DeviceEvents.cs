using System;

namespace AttendanceSystem.Realtime.Events;

public record DeviceConnectionStateChangedEvent(
    Guid DeviceId,
    string DeviceName,
    string Brand,
    string State,
    DateTimeOffset Timestamp,
    Guid? EventId = null);

public record DeviceHealthUpdatedEvent(
    Guid DeviceId,
    string State,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? LastSynchronizedAt,
    int ConsecutiveFailures,
    DateTimeOffset? NextRetryAt,
    string? LastError,
    int RecordsRetrieved,
    int RecordsAccepted,
    Guid? EventId = null);

public record DeviceDiscoveryStartedEvent(
    Guid ScanId,
    string InitiatedBy,
    DateTimeOffset StartedAt);

public record DeviceDiscoveryProgressEvent(
    Guid ScanId,
    int Progress,
    int DevicesFound,
    string CurrentStage,
    DateTimeOffset Timestamp);

public record DeviceDiscoveredEvent(
    Guid ScanId,
    string IpAddress,
    int? Port,
    string? Protocol,
    string? Manufacturer,
    string? Model,
    string? SerialNumber,
    string Status,
    DateTimeOffset Timestamp);

public record DeviceDiscoveryCompletedEvent(
    Guid ScanId,
    int TotalDevices,
    DateTimeOffset CompletedAt,
    bool Success);

public record DeviceSynchronizationStartedEvent(
    Guid DeviceId,
    string DeviceName,
    DateTimeOffset StartedAt,
    Guid? EventId = null);

public record DeviceSynchronizationProgressEvent(
    Guid DeviceId,
    int RecordsProcessed,
    int RecordsAccepted,
    int DuplicatesIgnored,
    int Quarantined,
    string CurrentStage,
    DateTimeOffset Timestamp);

public record DeviceSynchronizationCompletedEvent(
    Guid DeviceId,
    string DeviceName,
    bool Succeeded,
    int RecordsAccepted,
    int DuplicatesIgnored,
    int Quarantined,
    int Failed,
    string? ErrorMessage,
    DateTimeOffset CompletedAt,
    Guid? EventId = null,
    DateTimeOffset? StartedAt = null);

public record DeviceSynchronizationFailedEvent(
    Guid DeviceId,
    string DeviceName,
    string ErrorMessage,
    DateTimeOffset FailedAt,
    Guid? EventId = null);

public record AttendanceRecordAcceptedEvent(
    Guid DeviceId,
    string EmployeeCode,
    DateTimeOffset PunchTime,
    string Direction,
    Guid? AttendanceLogId);

public record DeviceNotificationCreatedEvent(
    Guid NotificationId,
    Guid DeviceId,
    string DeviceName,
    string Severity,
    string Title,
    string Message,
    DateTimeOffset Timestamp,
    Guid? EventId = null);
