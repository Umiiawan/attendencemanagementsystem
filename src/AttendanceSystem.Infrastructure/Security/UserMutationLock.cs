using AttendanceSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AttendanceSystem.Infrastructure.Security;

// The PostgreSQL installation-wide transaction lock serializes account security mutations and bootstrap.
internal static class UserMutationLock
{
    internal static async Task<IDbContextTransaction?> AcquireAsync(AppDbContext db, CancellationToken ct)
    {
        // Unit fixtures use EF InMemory. Production uses PostgreSQL.
        if (!db.Database.IsRelational()) return null;
        var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(526052, 3)", ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
