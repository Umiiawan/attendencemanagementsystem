namespace AttendanceSystem.Application.Security;

/// <summary>Reads the current active token version for a user; null when the account is missing or inactive.</summary>
public interface IUserSessionVersionReader
{
    Task<int?> GetActiveTokenVersionAsync(Guid userId, CancellationToken cancellationToken = default);
}
