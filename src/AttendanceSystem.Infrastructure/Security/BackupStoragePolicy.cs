namespace AttendanceSystem.Infrastructure.Security;

/// <summary>Protects the publication directory against ordinary local replacement of backup pairs.
/// It is not encryption, a substitute for OS ownership/ACLs, or privileged-host tamper resistance.</summary>
public static class BackupStoragePolicy
{
    public static void PrepareDirectory(string directory)
    {
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(directory); // Installer provisions service-only ACLs; deployment must verify them.
        else
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Linked backup directories are not supported.");
        if (!OperatingSystem.IsWindows() &&
            (File.GetUnixFileMode(directory) & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
            throw new IOException("Backup directory must not be writable by group or other users.");
    }
}
