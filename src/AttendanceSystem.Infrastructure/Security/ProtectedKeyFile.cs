using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Extensions.Configuration;

namespace AttendanceSystem.Infrastructure.Security;

/// <summary>Explicitly provisioned 256-bit keys; never creates a replacement on read.</summary>
public static class ProtectedKeyFile
{
    private static readonly UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private static readonly UnixFileMode PrivateDirectory = PrivateFile | UnixFileMode.UserExecute;

    public static string BackupKeyPath(IConfiguration config) =>
        Path.GetFullPath(config["Backup:EncryptionKeyPath"] ??
            Path.Combine(Path.GetDirectoryName(OwnerCredentialFile.ResolvePath(config))!, "backup-encryption.key"));

    public static void RequireSeparateKey(string keyPath, string backupDirectory)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(backupDirectory), Path.GetFullPath(keyPath));
        if (!Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new IOException("Encryption keys must be stored separately from backup archives.");
    }

    public static void PreparePrivateDirectory(string path)
    {
        path = Path.GetFullPath(path);
        if (!Directory.Exists(path))
        {
            if (OperatingSystem.IsWindows())
            {
                var acl = new DirectorySecurity();
                acl.SetAccessRuleProtection(true, false);
                foreach (var sid in AllowedWindowsSids())
                    acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid), FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                new DirectoryInfo(path).Create(acl);
            }
            else Directory.CreateDirectory(path, PrivateDirectory);
        }
        CheckPrivate(path, true);
    }

    public static FileStream CreatePrivate(string path)
    {
        CheckPrivate(Path.GetDirectoryName(Path.GetFullPath(path))!, true);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = PrivateFile;
        return new FileStream(path, options);
    }

    public static void Provision(string path)
    {
        PreparePrivateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            using (var f = CreatePrivate(path)) { f.Write("ATTKEY01"u8); f.Write(key); f.Write(SHA256.HashData(key)); f.Flush(true); }
            if (OperatingSystem.IsWindows())
            {
                var acl = new FileSecurity();
                acl.SetAccessRuleProtection(true, false);
                foreach (var sid in AllowedWindowsSids())
                    acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid),
                        sid == "S-1-5-19" ? FileSystemRights.Read : FileSystemRights.FullControl, AccessControlType.Allow));
                new FileInfo(path).SetAccessControl(acl);
            }
            CheckPrivate(path, false);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public static byte[] Read(string path)
    {
        CheckPrivate(Path.GetDirectoryName(Path.GetFullPath(path))!, true);
        CheckPrivate(path, false);
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (f.Length != 72) throw new CryptographicException("Recovery key format is invalid.");
        Span<byte> magic = stackalloc byte[8];
        f.ReadExactly(magic);
        if (!magic.SequenceEqual("ATTKEY01"u8)) throw new CryptographicException("Recovery key version is invalid.");
        var key = new byte[32];
        try
        {
            f.ReadExactly(key);
            Span<byte> checksum = stackalloc byte[32];
            f.ReadExactly(checksum);
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(key), checksum))
                throw new CryptographicException("Recovery key file is corrupted.");
            return key;
        }
        catch { CryptographicOperations.ZeroMemory(key); throw; }
    }

    public static void CheckPrivate(string path, bool directory)
    {
        var attrs = File.GetAttributes(path);
        if (attrs.HasFlag(FileAttributes.ReparsePoint) || attrs.HasFlag(FileAttributes.Directory) != directory)
            throw new IOException("Protected storage path is not a regular file or directory.");
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(path);
            if ((mode & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                         UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
                throw new IOException("Protected storage requires owner-only Unix permissions.");
            return;
        }
        var security = directory ? (FileSystemSecurity)new DirectoryInfo(path).GetAccessControl() : new FileInfo(path).GetAccessControl();
        var allowed = AllowedWindowsSids();
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow && !allowed.Contains(rule.IdentityReference.Value))
                throw new IOException("Protected storage ACL grants access to an unexpected Windows principal.");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static HashSet<string> AllowedWindowsSids()
    {
        // Installed API and worker run as LocalService or LocalSystem; operator provisioning is elevated.
        return new HashSet<string> { "S-1-5-18", "S-1-5-19", "S-1-5-32-544" };
    }
}
