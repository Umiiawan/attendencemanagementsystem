using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AttendanceSystem.IntegrationTests.Postgres;

/// <summary>Regression: dashboard totals come from server-side aggregation, not the first 100-row page.</summary>
public sealed class SprintDDashboardTests(SprintBFixture fixture) : IClassFixture<SprintBFixture>
{
    [Fact(Timeout = 90000)]
    public async Task Dashboard_CountsEverySummaryBeyondTheFirstHundredRows()
    {
        if (!fixture.Enabled) return;
        await using var db = fixture.NewContext();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var date = new DateOnly(2019, 3, 5);
        await db.AttendanceSummaries.Where(x => x.Date == date).ExecuteDeleteAsync();
        var department = new AppDepartment { Id = Guid.NewGuid(), Name = $"Dash {suffix}", IsActive = true };
        db.Departments.Add(department);
        var employees = Enumerable.Range(0, 150).Select(index => new AppEmployee
        {
            Id = Guid.NewGuid(), EmpCode = $"D-{suffix}-{index:D3}", FullName = $"Dashboard Worker {index:D3}",
            DepartmentId = department.Id, Status = "active", CreatedAt = DateTime.UtcNow
        }).ToList();
        db.Employees.AddRange(employees);
        var summaries = employees.Select((employee, index) => new AppAttendanceSummary
        {
            Id = Guid.NewGuid(), EmployeeId = employee.Id, Date = date,
            Status = (index % 5) switch { 0 => "absent", 1 => "late", 3 => "incomplete", 4 => "half_day", _ => "present" },
            LateMinutes = index % 5 == 1 ? 12 : 0,
            EarlyOutMinutes = index % 5 == 4 ? 20 : 0,
            ComputedAt = DateTimeOffset.UtcNow
        }).ToList();
        db.AttendanceSummaries.AddRange(summaries);
        await db.SaveChangesAsync();

        var service = new AttendanceService(db, null!, new SprintBRegressionTests.NullAudit(), new SprintBRegressionTests.FixedZone(),
            NullLogger<AttendanceService>.Instance);
        var dashboard = await service.GetDashboardAsync(date, date, default);
        var week = await service.GetDashboardAsync(date.AddDays(-6), date, default);
        Assert.Equal(7, week.Days.Count);
        Assert.Equal(150, week.Days[^1].Total);
        Assert.Equal(0, week.Days[0].Total);

        var day = Assert.Single(dashboard.Days);
        Assert.Equal(150, day.Total);
        Assert.Equal(90, day.Present); // present + late + half_day
        Assert.Equal(30, day.Late);
        Assert.Equal(30, day.Absent);
        Assert.Equal(30, day.EarlyDepartures);
        Assert.Equal(30, day.Incomplete);
        var dept = Assert.Single(dashboard.Departments);
        Assert.Equal(department.Name, dept.Department);
        Assert.Equal(150, dept.Total);
        Assert.Equal(90, dept.Present);

        // The page endpoint still caps at 100; the dashboard must not share that limit.
        var page = await service.GetDailyAsync(date, department.Id, null, null, 1, 100, default);
        Assert.Equal(150, page.Total);
        Assert.Equal(100, page.Items.Count);
    }
}
