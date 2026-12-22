using System;

namespace AttendanceSystem.Application.Abstractions;

public interface IEmployeePhotoStorage
{
    /// <summary>
    /// Store an employee photo and return the storage key.
    /// </summary>
    Task<string> StoreAsync(Guid employeeId, Stream stream, string contentType, CancellationToken cancellationToken);

    /// <summary>
    /// Get the photo stream for an employee.
    /// </summary>
    Task<Stream?> GetAsync(Guid employeeId, string storageKey, CancellationToken cancellationToken);

    /// <summary>
    /// Delete an employee's photo.
    /// </summary>
    Task<bool> DeleteAsync(Guid employeeId, string storageKey, CancellationToken cancellationToken);

    /// <summary>
    /// Get the public URL for an employee's photo.
    /// </summary>
    string GetPublicUrl(Guid employeeId, string storageKey);

    /// <summary>
    /// Check if a photo exists for an employee.
    /// </summary>
    Task<bool> ExistsAsync(Guid employeeId, string storageKey, CancellationToken cancellationToken);
}

public sealed record PhotoValidationResult(
    bool IsValid,
    string? ErrorMessage,
    int Width,
    int Height,
    long SizeBytes,
    string ContentType);