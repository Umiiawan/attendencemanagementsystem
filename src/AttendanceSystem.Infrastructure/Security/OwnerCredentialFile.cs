using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace AttendanceSystem.Infrastructure.Security;

/// <summary>
/// Owner activation credential storage. Only a salted BCrypt hash is written to a protected local file; the
/// plaintext is never stored, logged, returned by the API or written to PostgreSQL. The file is read on every
/// verification, so rotating the credential does not require an application restart.
/// </summary>
public static class OwnerCredentialFile
{
    public const string DefaultFileName = "owner-credential.hash";
    public const int MinimumLength = 24;
    /// <summary>BCrypt only considers the first 72 bytes; a longer credential would be silently truncated.</summary>
    public const int MaximumBytes = 72;
    private const int WorkFactor = 12;

    public static string ResolvePath(IConfiguration configuration)
    {
        var configured = configuration["License:OwnerCredentialHashPath"];
        if (!string.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(configured.Trim());
        return OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AttendanceSystem", "secrets", DefaultFileName)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "attendance-system", DefaultFileName);
    }

    public static bool IsConfigured(string path)
    {
        try { return File.Exists(path) && new FileInfo(path).Length > 0; }
        catch (IOException) { return false; }
    }

    public static bool VerifyFile(string path, string credential)
    {
        if (string.IsNullOrEmpty(credential) || Encoding.UTF8.GetByteCount(credential) > MaximumBytes) return false;
        try
        {
            var hash = File.ReadAllText(path).Trim();
            return hash.Length > 0 && BCrypt.Net.BCrypt.Verify(credential, hash);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or BCrypt.Net.SaltParseException or ArgumentException)
        {
            return false;
        }
    }

    public static string Hash(string credential)
    {
        var length = Encoding.UTF8.GetByteCount(credential);
        if (length < MinimumLength)
            throw new ArgumentException($"The owner activation credential must contain at least {MinimumLength} characters.", nameof(credential));
        if (length > MaximumBytes)
            throw new ArgumentException($"The owner activation credential must be at most {MaximumBytes} UTF-8 bytes.", nameof(credential));
        return BCrypt.Net.BCrypt.HashPassword(credential, WorkFactor);
    }

    public static void Write(string path, string credential)
    {
        var hash = Hash(credential);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        var directoryExisted = !string.IsNullOrEmpty(directory) && Directory.Exists(directory);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(path, hash + Environment.NewLine);
        if (OperatingSystem.IsWindows())
        {
            // Localized Windows group names are unreliable; use the well-known SIDs for SYSTEM and Administrators.
            RestrictWindowsAcl(directory, isDirectory: true);
            RestrictWindowsAcl(path, isDirectory: false);
            return;
        }
        if (!directoryExisted && !string.IsNullOrEmpty(directory))
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    private static void RestrictWindowsAcl(string? path, bool isDirectory)
    {
        if (string.IsNullOrEmpty(path)) return;
        var startInfo = new ProcessStartInfo("icacls") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        startInfo.ArgumentList.Add(path);
        startInfo.ArgumentList.Add("/inheritance:r");
        startInfo.ArgumentList.Add("/grant:r");
        var suffix = isDirectory ? ":(OI)(CI)F" : ":F";
        startInfo.ArgumentList.Add($"*S-1-5-18{suffix}");
        startInfo.ArgumentList.Add($"*S-1-5-32-544{suffix}");
        using var process = Process.Start(startInfo) ?? throw new IOException("icacls could not start.");
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new IOException($"Could not restrict permissions on {path} (icacls exit code {process.ExitCode}). Run the owner credential command as an administrator.");
    }
}
