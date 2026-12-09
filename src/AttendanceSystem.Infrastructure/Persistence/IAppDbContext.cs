using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
namespace AttendanceSystem.Infrastructure.Persistence;
public interface IAppDbContext
{
 DbSet<AppEmployee> Employees { get; }
 DbSet<AppAttendanceLog> AttendanceLogs { get; }
 DbSet<AppAttendanceSummary> AttendanceSummaries { get; }
 DbSet<AppAttendancePunchPair> AttendancePunchPairs { get; }
 DbSet<AppPunchPolicy> PunchPolicies { get; }
 DbSet<AppOutboxEvent> OutboxEvents { get; }
 DatabaseFacade Database { get; }
 Task<int> SaveChangesAsync(CancellationToken cancellationToken=default);
}
