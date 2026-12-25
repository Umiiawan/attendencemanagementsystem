using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.DeviceFingerprinting;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.Infrastructure.DeviceFingerprinting;

/// <summary>
/// Offline MAC manufacturer lookup with an administrator-controlled local database import.
/// Supports MA-L (24-bit), MA-M (28-bit) and MA-S (36-bit) prefixes (longest-prefix match) and the
/// IEEE CSV shape, plus simple <c>prefix,vendor</c> lines. No bundled database is shipped and no
/// network lookup is performed. Results are manufacturer HINTS, never protocol verification.
/// A locally administered (randomized) MAC returns null.
/// </summary>
public sealed class LocalMacOuiProvider : IMacOuiRegistry
{
    private const long MaxFileBytes = 5_000_000;
    private const int MaxEntries = 200_000;
    private static readonly int[] PrefixLengths = { 9, 7, 6 };

    private readonly ILogger<LocalMacOuiProvider> _logger;
    private readonly string _path;
    private readonly object _gate = new();
    private Dictionary<string, string> _entries = new(StringComparer.Ordinal);

    public LocalMacOuiProvider(string path, ILogger<LocalMacOuiProvider> logger)
    {
        _path = path;
        _logger = logger;
        LoadFromDisk();
    }

    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    public string? Lookup(string? macAddress)
    {
        var normalized = Normalize(macAddress);
        if (normalized is null || IsLocallyAdministered(normalized)) return null;

        lock (_gate)
        {
            foreach (var length in PrefixLengths)
            {
                var prefix = normalized[..Math.Min(length, normalized.Length)];
                if (_entries.TryGetValue(prefix, out var manufacturer)) return manufacturer;
            }
        }
        return null;
    }

    public async Task<int> ImportAsync(Stream file, CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var count = await file.ReadAsync(chunk, cancellationToken);
            if (count == 0) break;
            if (buffer.Length + count > MaxFileBytes)
                throw new ArgumentException("The manufacturer database must be at most 5 MB.");
            buffer.Write(chunk, 0, count);
        }
        if (buffer.Length is 0 or > MaxFileBytes)
            throw new ArgumentException("The manufacturer database must be a non-empty CSV file of at most 5 MB.");

        var text = Encoding.UTF8.GetString(buffer.ToArray());
        var parsed = Parse(text);
        if (parsed.Count == 0)
            throw new ArgumentException("The manufacturer database contained no valid entries; the existing database was left unchanged.");

        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temp = _path + ".tmp";
        await File.WriteAllTextAsync(temp, text, cancellationToken);
        File.Move(temp, _path, overwrite: true);

        lock (_gate) _entries = parsed;
        _logger.LogInformation("Imported {Count} MAC OUI entries", parsed.Count);
        return parsed.Count;
    }

    private void LoadFromDisk()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var info = new FileInfo(_path);
            if (info.Length is 0 or > MaxFileBytes) return;
            var parsed = Parse(File.ReadAllText(_path));
            lock (_gate) _entries = parsed;
            _logger.LogInformation("Loaded {Count} MAC OUI entries from local database", parsed.Count);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Unable to load local MAC OUI database");
        }
    }

    /// <summary>Parses IEEE-style (Registry,Assignment,Organization Name,...) or <c>prefix,vendor</c> CSV.</summary>
    public static Dictionary<string, string> Parse(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(text)) return map;

        foreach (var rawLine in text.Split('\n'))
        {
            if (map.Count >= MaxEntries) break;
            var line = rawLine.Trim('\r', ' ', '\t');
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var fields = SplitCsv(line);
            if (fields.Count < 2) continue;

            string prefixField;
            string manufacturerField;
            if ((fields[0].StartsWith("MA-L", StringComparison.OrdinalIgnoreCase)
                 || fields[0].StartsWith("MA-M", StringComparison.OrdinalIgnoreCase)
                 || fields[0].StartsWith("MA-S", StringComparison.OrdinalIgnoreCase))
                && fields.Count >= 3)
            {
                prefixField = fields[1];
                manufacturerField = fields[2];
            }
            else
            {
                prefixField = fields[0];
                manufacturerField = fields[1];
            }

            var prefix = NormalizePrefix(prefixField);
            var manufacturer = manufacturerField.Trim();
            if (prefix is null || manufacturer.Length is 0 or > 200) continue;
            map[prefix] = manufacturer;
        }
        return map;
    }

    public static string? Normalize(string? mac)
    {
        if (string.IsNullOrWhiteSpace(mac)) return null;
        var hex = new StringBuilder(12);
        foreach (var character in mac)
            if (Uri.IsHexDigit(character)) hex.Append(char.ToLowerInvariant(character));
        return hex.Length == 12 ? hex.ToString() : null;
    }

    public static bool IsLocallyAdministered(string normalizedMac)
    {
        if (normalizedMac.Length < 2) return false;
        return (Convert.ToByte(normalizedMac[..2], 16) & 0x02) != 0;
    }

    private static string? NormalizePrefix(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var hex = new StringBuilder(10);
        foreach (var character in value.Trim())
            if (Uri.IsHexDigit(character)) hex.Append(char.ToLowerInvariant(character));
        // MA-L 6, MA-M 7, MA-S 9 hex digits.
        return hex.Length is 6 or 7 or 9 ? hex.ToString() : null;
    }

    private static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var character = line[i];
            if (character == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                else inQuotes = !inQuotes;
            }
            else if (character == ',' && !inQuotes)
            {
                fields.Add(current.ToString());
                current.Clear();
                if (fields.Count >= 8) break;
            }
            else current.Append(character);
        }
        if (fields.Count < 8) fields.Add(current.ToString());
        return fields;
    }
}
