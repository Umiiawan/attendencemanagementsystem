using AttendanceSystem.Application.Security;
using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Infrastructure.Security;

public sealed class UserSessionVersionReader(AppDbContext db) : IUserSessionVersionReader
{
    public Task<int?> GetActiveTokenVersionAsync(Guid userId, CancellationToken cancellationToken = default)
        => db.Users.AsNoTracking()
            .Where(x => x.Id == userId && x.IsActive)
            .Select(x => (int?)x.TokenVersion)
            .SingleOrDefaultAsync(cancellationToken);
}
