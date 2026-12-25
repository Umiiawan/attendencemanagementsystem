using System;
using System.ComponentModel.DataAnnotations;
using System.Threading;
using System.Threading.Tasks;

namespace AttendanceSystem.Application.DTOs.Images;

public sealed record ImagePrivacySettingsDto(
    bool SnapshotCollectionEnabled,
    int SnapshotRetentionDays,
    DateTimeOffset UpdatedAt);

public sealed record SaveImagePrivacySettingsRequest
{
    public bool SnapshotCollectionEnabled { get; init; }
    [Range(1, 3650)] public int SnapshotRetentionDays { get; init; } = 30;
}

public interface IImagePrivacySettingsService
{
    Task<ImagePrivacySettingsDto> GetAsync(CancellationToken cancellationToken = default);
    Task<ImagePrivacySettingsDto> SaveAsync(SaveImagePrivacySettingsRequest request, CancellationToken cancellationToken = default);
}

public interface IAttendanceSnapshotService
{
    Task RetrievePendingAsync(CancellationToken cancellationToken = default);
    Task<System.IO.Stream?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<int> CleanupExpiredAsync(CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid snapshotId, Guid? actorUserId, CancellationToken cancellationToken = default);
}
