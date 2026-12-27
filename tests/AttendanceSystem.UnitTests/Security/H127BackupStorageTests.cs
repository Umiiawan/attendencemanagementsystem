using AttendanceSystem.Infrastructure.Security;
using Xunit;

namespace AttendanceSystem.UnitTests.Security;

public sealed class H127BackupStorageTests
{
    [Fact]
    public void NewUnixDirectoryIsPrivateAndExistingInsecureModeIsRejected()
    {
        if (OperatingSystem.IsWindows()) return; // Windows ACLs require deployment-specific acceptance.
        var root = Path.Combine(Path.GetTempPath(), "h127-" + Guid.NewGuid().ToString("N"));
        try
        {
            BackupStoragePolicy.PrepareDirectory(root);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(root));
            var unsafeMode = File.GetUnixFileMode(root) | UnixFileMode.GroupWrite;
            File.SetUnixFileMode(root, unsafeMode);
            Assert.Throws<IOException>(() => BackupStoragePolicy.PrepareDirectory(root));
            Assert.Equal(unsafeMode, File.GetUnixFileMode(root)); // Do not silently alter operator ACLs/modes.
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root); }
    }

    [Fact]
    public void LinkedUnixPublicationDirectoryIsRejected()
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "h127-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            var target = Path.Combine(root, "actual");
            var link = Path.Combine(root, "link");
            Directory.CreateDirectory(target);
            Directory.CreateSymbolicLink(link, target);
            Assert.Throws<IOException>(() => BackupStoragePolicy.PrepareDirectory(link + Path.DirectorySeparatorChar));
            Assert.Empty(Directory.EnumerateFileSystemEntries(target));
            Directory.Delete(link);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
