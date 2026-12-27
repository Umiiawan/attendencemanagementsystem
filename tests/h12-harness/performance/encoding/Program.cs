using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using AttendanceSystem.Api.Reporting;
using AttendanceSystem.Application.DTOs.Reports;

// This standalone process links only the actual encoder and table DTO. No API host,
// database provider, devices, authentication configuration, or live data dependency.
var from = new DateOnly(2026, 11, 1);
var to = from.AddDays(29);
var results = new List<object>();
var proc = Process.GetCurrentProcess();
foreach (var n in new[] { 100, 500, 1000 })
{
    var monthly = new ReportTable("monthly", ["Month", "Employee Code", "Employee", "Department", "Recorded Days", "Present Days", "Absent Days", "Late Days", "Work Minutes", "Overtime Minutes", "Incomplete Days", "Half Day Days", "Holiday Days"],
        Enumerable.Range(1, n).Select(i => (IReadOnlyList<string>)["2026-11", $"PERF{i:0000}", $"Synthetic Employee {i:0000}", "Synthetic", "30", "24", "6", "0", "11520", "0", "0", "0", "0"]).ToArray());
    var daily = new ReportTable("daily", ["Date", "Employee Code", "Employee", "Department", "First In", "Last Out", "Work Minutes", "Break Minutes", "Late Minutes", "Early Out Minutes", "Overtime Minutes", "Status"],
        Enumerable.Range(1, n).SelectMany(i => Enumerable.Range(0, 30).Select(d => (IReadOnlyList<string>)[from.AddDays(d).ToString("yyyy-MM-dd"), $"PERF{i:0000}", $"Synthetic Employee {i:0000}", "Synthetic", d % 5 == 4 ? "" : "09:00", d % 5 == 4 ? "" : "17:00", d % 5 == 4 ? "0" : "480", "0", "0", "0", "0", d % 5 == 4 ? "absent" : "present"])).ToArray());
    Measure(monthly, "pdf", n); Measure(monthly, "xlsx", n); Measure(daily, "xlsx", n);
}
Console.WriteLine(JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));

void Measure(ReportTable table, string format, int n)
{
    var times = new List<double>(); var cpu = new List<double>(); var allocations = new List<long>();
    long bytes = 0; long maxRss = 0;
    // First observation includes any JIT/native initialization; all three samples retained.
    for (var i = 0; i < 3; i++)
    {
        proc.Refresh(); var cpuBefore = proc.TotalProcessorTime; var allocBefore = GC.GetTotalAllocatedBytes(true);
        var clock = Stopwatch.StartNew();
        var data = format == "pdf" ? ReportFileWriter.Pdf(table, from, to) : ReportFileWriter.Xlsx(table, from, to);
        clock.Stop(); proc.Refresh(); times.Add(clock.Elapsed.TotalMilliseconds); cpu.Add((proc.TotalProcessorTime - cpuBefore).TotalMilliseconds);
        allocations.Add(GC.GetTotalAllocatedBytes(true) - allocBefore); maxRss = Math.Max(maxRss, proc.WorkingSet64); bytes = Math.Max(bytes, data.LongLength);
        if (format == "pdf") { if (!data.AsSpan().StartsWith("%PDF-"u8)) throw new InvalidDataException("PDF signature missing"); }
        else { using var stream = new MemoryStream(data); using var zip = new ZipArchive(stream); if (zip.GetEntry("xl/worksheets/sheet1.xml") is null) throw new InvalidDataException("XLSX worksheet missing"); }
    }
    var sorted = times.Order().ToArray();
    results.Add(new { employees = n, rows = table.Rows.Count, report = table.Type, format, samples = times, p50_ms = sorted[1], p95_ms = sorted[2], max_ms = sorted[2], throughput_per_second = 3000 / times.Sum(), error_count = 0, cpu_ms = cpu, allocated_bytes = allocations, output_bytes = bytes, rss_max_sample_bytes = maxRss });
}
