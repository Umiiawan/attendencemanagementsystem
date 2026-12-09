using System.IO.Compression;
using System.Security;
using System.Text;

namespace AttendanceSystem.Api.Reporting;

internal static class ReportFileWriter
{
    public static byte[] Xlsx(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            Add(zip, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
            Add(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Add(zip, "xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Report\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add(zip, "xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            WriteRow(sb, 1, headers);
            for (var i = 0; i < rows.Count; i++) WriteRow(sb, i + 2, rows[i]);
            sb.Append("</sheetData></worksheet>"); Add(zip, "xl/worksheets/sheet1.xml", sb.ToString());
        }
        return output.ToArray();
    }

    public static byte[] Pdf(string title, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var lines = new List<string> { title, string.Join(" | ", headers) };
        lines.AddRange(rows.Select(x => string.Join(" | ", x)));
        var pages = lines.Chunk(48).ToArray();
        var objects = new List<byte[]>();
        objects.Add(Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"));
        var pageRefs = Enumerable.Range(0, pages.Length).Select(i => $"{3 + i * 2} 0 R");
        objects.Add(Encoding.ASCII.GetBytes($"<< /Type /Pages /Kids [{string.Join(' ', pageRefs)}] /Count {pages.Length} >>"));
        for (var i = 0; i < pages.Length; i++)
        {
            var pageObj = 3 + i * 2; var streamObj = pageObj + 1;
            var content = new StringBuilder("BT /F1 8 Tf 36 756 Td 11 TL\n");
            foreach (var line in pages[i]) content.Append('(').Append(PdfText(line.Length > 150 ? line[..150] : line)).Append(") Tj T*\n");
            content.Append("ET"); var data = Encoding.ASCII.GetBytes(content.ToString());
            objects.Add(Encoding.ASCII.GetBytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Courier >> >> >> /Contents {streamObj} 0 R >>"));
            var streamHeader = Encoding.ASCII.GetBytes($"<< /Length {data.Length} >>\nstream\n"); var stream = streamHeader.Concat(data).Concat(Encoding.ASCII.GetBytes("\nendstream")).ToArray(); objects.Add(stream);
        }
        using var ms = new MemoryStream(); WriteAscii(ms, "%PDF-1.4\n"); var offsets = new List<long> { 0 };
        for (var i = 0; i < objects.Count; i++) { offsets.Add(ms.Position); WriteAscii(ms, $"{i + 1} 0 obj\n"); ms.Write(objects[i]); WriteAscii(ms, "\nendobj\n"); }
        var xref = ms.Position; WriteAscii(ms, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1)) WriteAscii(ms, $"{offset:0000000000} 00000 n \n");
        WriteAscii(ms, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF"); return ms.ToArray();
    }

    private static void WriteRow(StringBuilder sb, int index, IReadOnlyList<string> values)
    {
        sb.Append("<row r=\"").Append(index).Append("\">");
        for (var i = 0; i < values.Count; i++) sb.Append("<c r=\"").Append(Column(i + 1)).Append(index).Append("\" t=\"inlineStr\"><is><t xml:space=\"preserve\">").Append(SecurityElement.Escape(values[i]) ?? "").Append("</t></is></c>");
        sb.Append("</row>");
    }
    private static string Column(int n) { var s = ""; while (n > 0) { n--; s = (char)('A' + n % 26) + s; n /= 26; } return s; }
    private static void Add(ZipArchive zip, string name, string content) { using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); writer.Write(content); }
    private static string PdfText(string value) => new(value.Select(c => c is >= ' ' and <= '~' ? c : '?').SelectMany(c => c is '(' or ')' or '\\' ? new[] { '\\', c } : new[] { c }).ToArray());
    private static void WriteAscii(Stream stream, string value) { var bytes = Encoding.ASCII.GetBytes(value); stream.Write(bytes); }
}
