using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AttendanceSystem.VendorTool;

public sealed record IssuedLicenseRecord(Guid LicenseId, string CustomerName, string CustomerEmail, string Hwid,
    string ProductName, DateTime IssuedAt, DateTime ValidityStart, DateTime ExpiresAt, int GraceDays, string Tier,
    string Kind, string FileName);

/// <summary>Local, protected issuance history and private-key location for the vendor GUI.</summary>
public sealed class VendorStore
{
    private readonly string _directory;
    private readonly string _historyPath;

    public VendorStore(string? dataDirectory = null)
    {
        _directory = dataDirectory ?? Environment.GetEnvironmentVariable("VENDOR_DATA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".attendance-vendor");
        Directory.CreateDirectory(_directory);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _historyPath = Path.Combine(_directory, "history.json");
    }

    public string DataDirectory => _directory;
    public string HistoryPath => _historyPath;
    public static string DefaultPrivateKeyPath => Path.Combine(
        Environment.GetEnvironmentVariable("VENDOR_DATA_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".attendance-vendor"), "private.pem");

    public IReadOnlyList<IssuedLicenseRecord> Load()
    {
        if (!File.Exists(_historyPath)) return [];
        try { return JsonSerializer.Deserialize<List<IssuedLicenseRecord>>(File.ReadAllText(_historyPath), LicenseSigner.JsonOptions) ?? []; }
        catch (JsonException) { return []; }
    }

    public void Append(IssuedLicenseRecord record)
    {
        var records = Load().ToList();
        records.Add(record);
        var temp = _historyPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(records, LicenseSigner.JsonOptions));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temp, _historyPath, overwrite: true);
    }

    public IReadOnlyList<IssuedLicenseRecord> Search(string? query)
    {
        var records = Load();
        if (string.IsNullOrWhiteSpace(query)) return records.OrderByDescending(x => x.IssuedAt).ToList();
        var term = query.Trim();
        return records.Where(x => new[] { x.CustomerName, x.CustomerEmail, x.Hwid, x.ProductName, x.Kind, x.LicenseId.ToString() }
            .Any(value => value.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(x => x.IssuedAt).ToList();
    }

    public string ExportCsv()
    {
        var builder = new StringBuilder("license_id,customer,email,hwid,product,issued_at,validity_start,expires_at,grace_days,tier,kind,file\n");
        foreach (var x in Load().OrderByDescending(x => x.IssuedAt))
            builder.AppendJoin(',', Csv(x.LicenseId.ToString()), Csv(x.CustomerName), Csv(x.CustomerEmail), Csv(x.Hwid),
                Csv(x.ProductName), Csv(x.IssuedAt.ToString("O", CultureInfo.InvariantCulture)),
                Csv(x.ValidityStart.ToString("O", CultureInfo.InvariantCulture)), Csv(x.ExpiresAt.ToString("O", CultureInfo.InvariantCulture)),
                x.GraceDays.ToString(CultureInfo.InvariantCulture), Csv(x.Tier), Csv(x.Kind), Csv(x.FileName)).Append('\n');
        return builder.ToString();
    }

    private static string Csv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
}
