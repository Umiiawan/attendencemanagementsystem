namespace AttendanceSystem.Application.Abstractions;

public interface IAuditService
{
    Task LogAsync(
        string action,
        string entityType,
        Guid? entityId,
        object? details,
        CancellationToken cancellationToken);
}
