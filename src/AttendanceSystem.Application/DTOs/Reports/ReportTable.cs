namespace AttendanceSystem.Application.DTOs.Reports;

public sealed record ReportTable(string Type, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows)
{
    public string Organization { get; init; } = "AAA Safety & Security";
}
public sealed record ReportPreviewDto(string Type, DateOnly From, DateOnly To, int TotalRecords, int Page, int PageSize, int TotalPages,
    IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);
