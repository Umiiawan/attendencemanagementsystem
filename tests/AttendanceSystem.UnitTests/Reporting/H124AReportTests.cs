using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AttendanceSystem.Api.Controllers;
using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AttendanceSystem.UnitTests.Reporting;

public sealed class H124AReportTests
{
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2026, 12, 31);
    private static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static AppEmployee Employee(AppDbContext db, string code, string name)
    {
        var employee = new AppEmployee { Id = Guid.NewGuid(), EmpCode = code, FullName = name, CreatedAt = DateTime.UtcNow };
        db.Employees.Add(employee);
        return employee;
    }
    private static void Day(AppDbContext db, AppEmployee employee, int day, string status, int work = 0, int late = 0, int overtime = 0) =>
        db.AttendanceSummaries.Add(new AppAttendanceSummary
        {
            Id = Guid.NewGuid(), EmployeeId = employee.Id, Date = new DateOnly(2026, 12, day),
            Status = status, TotalWorkMinutes = work, LateMinutes = late, OvertimeMinutes = overtime
        });

    [Fact]
    public async Task ObservedTotalsMatchUiPreviewAndExcel()
    {
        await using var db = Db();
        var employee = Employee(db, "001", "Test");
        Day(db, employee, 21, AttendanceStatus.Late, 57, late: 1);
        for (var day = 22; day <= 26; day++) Day(db, employee, day, AttendanceStatus.Absent);
        Day(db, employee, 27, AttendanceStatus.Present, 24, overtime: 24);
        db.Settings.Add(new AppSetting { Key = "CompanyName", Value = "Test Organization" });
        await db.SaveChangesAsync();
        var attendance = new AttendanceService(db, null!, null!, null!, null!);
        var ui = Assert.Single((await attendance.GetMonthlyAsync(2026, 12, null, employee.Id, default)).Rows);
        Assert.Equal((7, 2, 5, 1, 81, 24), (ui.RecordedDays, ui.PresentDays, ui.AbsentDays, ui.LateDays, ui.WorkMinutes, ui.OvertimeMinutes));
        var report = new ReportService(db);
        var preview = await report.PreviewAsync("monthly", From, To, null, employee.Id, 1, 10, default);
        var expected = new[] { "2026-12", "001", "Test", "", "7", "2", "5", "1", "81", "24", "0", "0", "0" };
        Assert.Equal(expected, Assert.Single(preview.Rows));
        Assert.Equal(expected, Assert.Single((await report.GenerateAsync("monthly", From, To, null, employee.Id, default)).Rows));
        var controller = new ReportsController(report);
        var xlsx = Assert.IsType<FileContentResult>(await controller.Export("monthly", From, To, employeeId: employee.Id));
        using var zip = new ZipArchive(new MemoryStream(xlsx.FileContents));
        using var stream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var sheet = XDocument.Load(stream);
        XElement Cell(string address) => sheet.Descendants(Sheet + "c").Single(c => (string?)c.Attribute("r") == address);
        Assert.Equal("001", Cell("B6").Value);
        Assert.Equal("inlineStr", (string?)Cell("B6").Attribute("t"));
        for (var i = 4; i < expected.Length; i++)
        {
            var column = (char)('A' + i);
            Assert.Equal(expected[i], Cell($"{column}6").Value);
            Assert.Equal("n", (string?)Cell($"{column}6").Attribute("t"));
            Assert.Equal(expected[i], Cell($"{column}4").Value);
        }
        Assert.Contains("Test Organization", Cell("A2").Value);
        Assert.Equal("A5:M6", (string?)sheet.Descendants(Sheet + "autoFilter").Single().Attribute("ref"));
        Assert.Equal("5", (string?)sheet.Descendants(Sheet + "pane").Single().Attribute("ySplit"));
        var pdf = Assert.IsType<FileContentResult>(await controller.Export("monthly", From, To, employeeId: employee.Id, format: "pdf"));
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdf.FileContents));
        SaveSample("monthly.pdf", pdf.FileContents);
        SaveSample("monthly.xlsx", xlsx.FileContents);
    }

    [Fact]
    public async Task AllStatusesAndFiltersUseSameAttendanceSemantics()
    {
        await using var db = Db();
        var employee = Employee(db, "002", "Statuses");
        for (var i = 0; i < AttendanceStatus.All.Length; i++)
            Day(db, employee, i + 1, AttendanceStatus.All[i], late: AttendanceStatus.All[i] == AttendanceStatus.Late ? 10 : 0);
        Day(db, Employee(db, "003", "Other"), 1, AttendanceStatus.Present);
        await db.SaveChangesAsync();
        var ui = Assert.Single((await new AttendanceService(db, null!, null!, null!, null!).GetMonthlyAsync(2026, 12, null, employee.Id, default)).Rows);
        Assert.Equal((6, 3, 1, 1, 1, 1, 1), (ui.RecordedDays, ui.PresentDays, ui.AbsentDays, ui.LateDays, ui.IncompleteDays, ui.HalfDayDays, ui.HolidayDays));
        var report = new ReportService(db);
        var result = Assert.Single((await report.GenerateAsync("monthly", From, To, null, employee.Id, default)).Rows);
        Assert.Equal(new[] { "6", "3", "1", "1", "0", "0", "1", "1", "1" }, result.Skip(4));
        var page = await report.PreviewAsync("monthly", From, To, null, null, 2, 1, default);
        Assert.Equal(2, page.TotalRecords);
        Assert.Single(page.Rows);
    }

    [Fact]
    public async Task MultiPagePdfAndSpreadsheetWithUntrustedLongNames()
    {
        await using var db = Db();
        const string malicious = "=HYPERLINK(\"https://invalid.example\",\"click\")";
        var name = malicious + " " + string.Join(" ", Enumerable.Repeat("Long employee name", 12));
        var employee = Employee(db, "000007", name);
        for (var day = 1; day <= 31; day++) Day(db, employee, day, AttendanceStatus.Present, 480);
        await db.SaveChangesAsync();
        var controller = new ReportsController(new ReportService(db));
        var pdf = Assert.IsType<FileContentResult>(await controller.Export("daily", From, To, format: "pdf"));
        var raw = Encoding.Latin1.GetString(pdf.FileContents);
        Assert.True(Regex.Matches(raw, @"/Type\s*/Page\b").Count > 1);
        // The opaque AAA logo is one immutable PDF resource, shared across all pages.
        Assert.Single(Regex.Matches(raw, @"/Subtype\s*/Image\b").Cast<Match>());
        var xlsx = Assert.IsType<FileContentResult>(await controller.Export("daily", From, To));
        using var zip = new ZipArchive(new MemoryStream(xlsx.FileContents));
        using var stream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var sheet = XDocument.Load(stream);
        Assert.Empty(sheet.Descendants(Sheet + "f"));
        var code = sheet.Descendants(Sheet + "c").Single(c => (string?)c.Attribute("r") == "B6");
        var nameCell = sheet.Descendants(Sheet + "c").Single(c => (string?)c.Attribute("r") == "C6");
        Assert.Equal("000007", code.Value);
        Assert.Equal(name, nameCell.Value);
        Assert.Equal("inlineStr", (string?)nameCell.Attribute("t"));
        Assert.NotNull(zip.GetEntry("xl/styles.xml"));
        SaveSample("daily-multipage.pdf", pdf.FileContents);
        SaveSample("daily-multipage.xlsx", xlsx.FileContents);
    }

    [Fact]
    public void MonthlyQueryTranslatesToPostgresWithoutConnecting()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=h124a_no_db;Username=h124a_no_db").Options);
        var queryType = typeof(ReportService).Assembly.GetType("AttendanceSystem.Infrastructure.Services.MonthlyAttendanceQuery")!;
        var query = (IQueryable)queryType.GetMethod("Create", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object?[] { db, From, To, null, null })!;
        var sql = query.ToQueryString();
        Assert.Contains("GROUP BY", sql);
        Assert.Contains("half_day", sql);
        Assert.Contains("late", sql);
        Assert.Contains("present", sql);
    }

    private static void SaveSample(string name, byte[] bytes)
    {
        var directory = Environment.GetEnvironmentVariable("H124A_SYNTHETIC_EXPORT_DIR");
        if (!string.IsNullOrEmpty(directory)) File.WriteAllBytes(Path.Combine(directory, name), bytes);
    }
}
