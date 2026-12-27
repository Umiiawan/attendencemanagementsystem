using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using AttendanceSystem.Application.DTOs.Reports;
using SkiaSharp;

namespace AttendanceSystem.Api.Reporting;

internal static class ReportFileWriter
{
    private const string Brand = "AAA Safety & Security";
    private static readonly SKColor Red = SKColor.Parse("#B71926");
    private static readonly SKColor Ink = SKColor.Parse("#202124");
    private static readonly SKColor Muted = SKColor.Parse("#55585E");
    private static readonly SKColor Pale = SKColor.Parse("#F4F5F6");
    private static readonly SKColor Line = SKColor.Parse("#D7D9DC");

    // Only known numeric columns are typed as numbers. Codes, names and all other
    // untrusted strings remain inline strings (never Excel formulas).
    private static bool Numeric(string header) => header.EndsWith(" Minutes", StringComparison.Ordinal)
        || header.EndsWith(" Days", StringComparison.Ordinal);
    private static string Title(ReportTable report) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase(report.Type.Replace('-', ' ')) + " report";
    private static string Period(DateOnly from, DateOnly to) => $"{from:yyyy-MM-dd} to {to:yyyy-MM-dd}";
    private static long? Total(ReportTable report, int column) => Numeric(report.Columns[column])
        ? report.Rows.Sum(row => long.Parse(row[column], CultureInfo.InvariantCulture)) : null;

    public static byte[] Xlsx(ReportTable report, DateOnly from, DateOnly to)
    {
        var headers = report.Columns;
        var rows = report.Rows;
        var last = Column(headers.Count);
        const int headerRow = 5;
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            Add(zip, "[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
            Add(zip, "_rels/.rels", """<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Add(zip, "xl/workbook.xml", """<?xml version="1.0" encoding="UTF-8"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Report" sheetId="1" r:id="rId1"/></sheets></workbook>""");
            Add(zip, "xl/_rels/workbook.xml.rels", """<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
            Add(zip, "xl/styles.xml", Styles);
            var sb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetViews><sheetView showGridLines="0" workbookViewId="0"><pane ySplit="5" topLeftCell="A6" activePane="bottomLeft" state="frozen"/><selection pane="bottomLeft" activeCell="A6" sqref="A6"/></sheetView></sheetViews><sheetFormatPr defaultRowHeight="18"/><cols>""");
            for (var i = 0; i < headers.Count; i++)
            {
                var width = headers[i] switch
                {
                    "Employee" => 36, "Department" => 28, "Employee Code" => 18,
                    "Reason" => 36, "Event Time" or "First In" or "Last Out" or "Actual Arrival" => 28,
                    _ => Math.Max(14, headers[i].Length + 3)
                };
                sb.Append($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{width}\" customWidth=\"1\"/>");
            }
            sb.Append("</cols><sheetData>");
            WriteRow(sb, 1, [$"{Brand} | {Title(report)}"], 1, height: 29);
            WriteRow(sb, 2, [$"Organization: {report.Organization}"], 2, height: 23);
            WriteRow(sb, 3, [$"Period: {Period(from, to)} | {rows.Count} records"], 2, height: 23);
            var totals = headers.Select((_, i) => Total(report, i)?.ToString(CultureInfo.InvariantCulture) ?? (i == 0 ? "Totals" : "")).ToArray();
            WriteRow(sb, 4, totals, 3, headers, 23);
            WriteRow(sb, headerRow, headers, 1, height: 32);
            for (var i = 0; i < rows.Count; i++)
            {
                // Wrapped body text, with extra height for long employee names.
                var lines = rows[i].Select((v, c) => Math.Max(1, (int)Math.Ceiling(v.Length / (headers[c] == "Employee" ? 32d : 13d)))).DefaultIfEmpty(1).Max();
                WriteRow(sb, i + headerRow + 1, rows[i], i % 2 == 0 ? 4 : 5, headers, Math.Min(409, Math.Max(20, lines * 16)));
            }
            sb.Append($"</sheetData><autoFilter ref=\"A{headerRow}:{last}{headerRow + rows.Count}\"/><mergeCells count=\"3\"><mergeCell ref=\"A1:{last}1\"/><mergeCell ref=\"A2:{last}2\"/><mergeCell ref=\"A3:{last}3\"/></mergeCells><pageMargins left=\"0.3\" right=\"0.3\" top=\"0.5\" bottom=\"0.5\" header=\"0.2\" footer=\"0.2\"/></worksheet>");
            Add(zip, "xl/worksheets/sheet1.xml", sb.ToString());
        }
        return output.ToArray();
    }

    public static byte[] Pdf(ReportTable report, DateOnly from, DateOnly to)
    {
        // Landscape A4 for narrow, printable columns; A3 for the wide monthly report.
        float width = report.Columns.Count > 10 ? 1191 : 842;
        float height = report.Columns.Count > 10 ? 842 : 595;
        const float margin = 32, padding = 5, lineHeight = 13;
        using var output = new MemoryStream();
        using var document = SKDocument.CreatePdf(output);
        using var normal = SKTypeface.FromFamilyName("sans-serif", SKFontStyle.Normal);
        using var bold = SKTypeface.FromFamilyName("sans-serif", SKFontStyle.Bold);
        using var paint = new SKPaint { IsAntialias = true, Typeface = normal, TextSize = 10, Color = Ink };
        using var logoStream = typeof(ReportFileWriter).Assembly.GetManifestResourceStream("AttendanceSystem.Api.Reporting.AaaLogo.png")
            ?? throw new InvalidOperationException("Embedded AAA logo unavailable.");
        using var logo = SKBitmap.Decode(logoStream) ?? throw new InvalidOperationException("AAA logo is invalid.");
        // A stable immutable image lets the PDF backend reuse the same resource on every page.
        using var logoImage = SKImage.FromBitmap(logo) ?? throw new InvalidOperationException("AAA logo image is invalid.");
        var headers = report.Columns;
        var weights = headers.Select(h => h switch
        {
            "Employee" => 2.0f, "Department" or "Reason" => 1.55f,
            "Event Time" or "First In" or "Last Out" or "Actual Arrival" => 1.45f,
            "Employee Code" => 1.15f, _ when Numeric(h) => .78f, _ => 1f
        }).ToArray();
        var widths = weights.Select(w => w / weights.Sum() * (width - 2 * margin)).ToArray();
        var totals = headers.Select((_, i) => Total(report, i)?.ToString(CultureInfo.InvariantCulture) ?? (i == 0 ? "Totals" : "")).ToArray();
        SKCanvas canvas = null!;
        float y = 0;
        int page = 0;

        void Text(string value, float x, float baseline, float size, SKColor color, bool strong = false)
        {
            paint.Typeface = strong ? bold : normal; paint.TextSize = size; paint.Color = color;
            canvas.DrawText(value, x, baseline, paint);
        }
        void Rect(float x, float top, float w, float h, SKColor color)
        {
            paint.Color = color; canvas.DrawRect(x, top, w, h, paint);
        }
        List<string> Wrap(string value, float maxWidth, bool strong)
        {
            paint.Typeface = strong ? bold : normal; paint.TextSize = 10;
            var result = new List<string>();
            foreach (var paragraph in value.Replace("\r", "").Split('\n'))
            {
                var current = new StringBuilder();
                var elements = StringInfo.GetTextElementEnumerator(paragraph);
                while (elements.MoveNext())
                {
                    var next = elements.GetTextElement();
                    if (current.Length > 0 && paint.MeasureText(current.ToString() + next) > maxWidth)
                    {
                        // Prefer a word boundary; a long uninterrupted name still wraps.
                        var line = current.ToString();
                        var split = line.LastIndexOf(' ');
                        if (split > 0)
                        {
                            result.Add(line[..split]); current.Clear(); current.Append(line[(split + 1)..]);
                        }
                        else { result.Add(line); current.Clear(); }
                        if (current.Length > 0 && paint.MeasureText(current.ToString() + next) > maxWidth)
                        { result.Add(current.ToString()); current.Clear(); }
                    }
                    current.Append(next);
                }
                result.Add(current.ToString());
            }
            return result;
        }
        List<string>[] Cells(IReadOnlyList<string> row, bool strong) =>
            headers.Select((_, c) => Wrap(row[c], widths[c] - 2 * padding, strong)).ToArray();
        List<string>[] headerCells = null!;
        void DrawCells(List<string>[] cells, int start, int count, SKColor background, bool strong, SKColor foreground)
        {
            var rowHeight = count * lineHeight + 2 * padding;
            Rect(margin, y, width - 2 * margin, rowHeight, background);
            var x = margin;
            for (var c = 0; c < cells.Length; c++)
            {
                for (var l = 0; l < count && start + l < cells[c].Count; l++)
                {
                    var value = cells[c][start + l];
                    paint.Typeface = strong ? bold : normal; paint.TextSize = 10;
                    var left = Numeric(headers[c]) && !ReferenceEquals(cells, headerCells)
                        ? x + widths[c] - padding - paint.MeasureText(value) : x + padding;
                    Text(value, left, y + padding + 10 + l * lineHeight, 10, foreground, strong);
                }
                x += widths[c];
            }
            Rect(margin, y + rowHeight - .5f, width - 2 * margin, .5f, Line);
            y += rowHeight;
        }
        // Materialize header layout once; all pages use the same widths and repeated headings.
        headerCells = Cells(headers, true);
        void EndPage()
        {
            Rect(margin, height - 34, width - 2 * margin, 1, Line);
            Text(Brand, margin, height - 19, 9, Muted);
            Text($"Page {page}", width - margin - 53, height - 19, 9, Muted);
            document.EndPage();
        }
        void BeginPage()
        {
            canvas = document.BeginPage(width, height); page++;
            canvas.Clear(SKColors.White);
            Rect(margin, margin, width - 2 * margin, 4, Red);
            var scale = Math.Min(76f / logo.Width, 50f / logo.Height);
            canvas.DrawImage(logoImage, SKRect.Create(margin, margin + 12, logo.Width * scale, logo.Height * scale));
            Text(Title(report), margin + 90, margin + 28, 22, Ink, true);
            var organization = Wrap(report.Organization, width - 2 * margin - 90, false);
            for (var i = 0; i < organization.Count; i++)
                Text(organization[i], margin + 90, margin + 44 + i * lineHeight, 10, Ink);
            y = Math.Max(margin + 70, margin + 52 + organization.Count * lineHeight);
            Text($"Reporting period: {Period(from, to)}   |   {report.Rows.Count} records", margin, y, 11, Muted);
            y += 12;
            DrawCells(headerCells, 0, headerCells.Max(c => c.Count), Red, true, SKColors.White);
        }
        BeginPage();
        var summaryCells = Cells(totals, true);
        DrawCells(summaryCells, 0, summaryCells.Max(c => c.Count), Pale, true, Ink);
        if (report.Rows.Count == 0)
        {
            Text("No records match this period.", margin + padding, y + 20, 11, Muted);
        }
        for (var r = 0; r < report.Rows.Count; r++)
        {
            var cells = Cells(report.Rows[r], false);
            var lines = cells.Max(c => c.Count);
            var start = 0;
            while (start < lines)
            {
                var capacity = (int)Math.Floor((height - 50 - y - 2 * padding) / lineHeight);
                if (capacity < 1 || (start == 0 && lines > capacity && y > margin + 180))
                { EndPage(); BeginPage(); capacity = (int)Math.Floor((height - 50 - y - 2 * padding) / lineHeight); }
                if (capacity < 1) throw new InvalidOperationException("Report header exceeds printable area.");
                var count = Math.Min(lines - start, capacity);
                DrawCells(cells, start, count, r % 2 == 0 ? SKColors.White : Pale, false, Ink);
                start += count;
                if (start < lines) { EndPage(); BeginPage(); }
            }
        }
        EndPage(); document.Close();
        return output.ToArray();
    }

    private static void WriteRow(StringBuilder sb, int index, IReadOnlyList<string> values, int style,
        IReadOnlyList<string>? headers = null, int height = 20)
    {
        sb.Append($"<row r=\"{index}\" ht=\"{height}\" customHeight=\"1\">");
        for (var i = 0; i < values.Count; i++)
        {
            var address = Column(i + 1) + index;
            if (headers != null && Numeric(headers[i]) && long.TryParse(values[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                sb.Append($"<c r=\"{address}\" s=\"{style}\" t=\"n\"><v>{number.ToString(CultureInfo.InvariantCulture)}</v></c>");
            else
                sb.Append($"<c r=\"{address}\" s=\"{style}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Xml(values[i])}</t></is></c>");
        }
        sb.Append("</row>");
    }
    private static string Xml(string value) => SecurityElement.Escape(string.Concat(value.EnumerateRunes()
        .Where(r => r.Value is 9 or 10 or 13 || r.Value is >= 32 and <= 0xD7FF || r.Value is >= 0xE000 and <= 0xFFFD || r.Value >= 0x10000)
        .Select(r => r.ToString()))) ?? "";
    private static string Column(int n) { var s = ""; while (n > 0) { n--; s = (char)('A' + n % 26) + s; n /= 26; } return s; }
    private static void Add(ZipArchive zip, string name, string content) { using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); writer.Write(content); }

    private const string Styles = """
        <?xml version="1.0" encoding="UTF-8"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
        <fonts count="3"><font><sz val="11"/><color rgb="FF202124"/><name val="Calibri"/></font><font><b/><sz val="12"/><color rgb="FFFFFFFF"/><name val="Calibri"/></font><font><b/><sz val="11"/><color rgb="FF202124"/><name val="Calibri"/></font></fonts>
        <fills count="4"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFB71926"/><bgColor indexed="64"/></patternFill></fill><fill><patternFill patternType="solid"><fgColor rgb="FFF4F5F6"/><bgColor indexed="64"/></patternFill></fill></fills>
        <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
        <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
        <cellXfs count="6"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf><xf numFmtId="0" fontId="2" fillId="3" borderId="0" xfId="0" applyFont="1" applyFill="1"/><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf><xf numFmtId="0" fontId="0" fillId="3" borderId="0" xfId="0" applyFill="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf></cellXfs>
        <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;
}
