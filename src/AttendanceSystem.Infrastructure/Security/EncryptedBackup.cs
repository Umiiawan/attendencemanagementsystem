using System.Buffers.Binary;
using System.Security.Cryptography;

namespace AttendanceSystem.Infrastructure.Security;

/// <summary>Version 1 authenticated backup container. AES-256-GCM with independent HKDF-derived
/// archive keys, indexed 96-bit nonces, authenticated lengths and mandatory terminal tag.
/// A container holds the database and optional paired media archive in one authenticated stream.</summary>
public static class EncryptedBackup
{
    private static ReadOnlySpan<byte> Magic => "ATTBKP01"u8;
    private const int HeaderSize = 56; // magic, 32-byte salt, two int64 lengths (-1 media for DB-only)
    private const int BlockSize = 1024 * 1024;
    private const int TagSize = 16;
    public const string Extension = ".dump.enc";
    public const string DumpName = "database.dump";

    public static bool HasMagic(string path)
    {
        using var input = File.OpenRead(path);
        Span<byte> magic = stackalloc byte[8];
        return input.ReadAtLeast(magic, magic.Length, false) == magic.Length && magic.SequenceEqual(Magic);
    }

    public static async Task EncryptAsync(string database, string? media, string output, byte[] key, CancellationToken ct = default, Action? recordCompleted = null)
    {
        if (key.Length != 32) throw new CryptographicException("Invalid backup key.");
        using var dump = File.OpenRead(database);
        using var assets = media is null ? null : File.OpenRead(media);
        var header = new byte[HeaderSize];
        Magic.CopyTo(header);
        RandomNumberGenerator.Fill(header.AsSpan(8, 32));
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(40), dump.Length);
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(48), assets?.Length ?? -1);
        if (dump.Length <= 0 || assets?.Length == 0) throw new InvalidDataException("Backup input is empty.");
        var created = false;
        try
        {
            await using var file = ProtectedKeyFile.CreatePrivate(output);
            created = true;
            await file.WriteAsync(header, ct);
            await TransformAsync(file, dump, assets, header, key, encrypt: true, ct, recordCompleted);
            await file.FlushAsync(ct);
            file.Flush(true);
        }
        catch { if (created) File.Delete(output); throw; }
    }

    public static async Task<bool> DecryptAsync(string archive, string destination, byte[] key, CancellationToken ct = default, Action? recordCompleted = null)
    {
        if (key.Length != 32) throw new CryptographicException("Invalid backup key.");
        ProtectedKeyFile.CheckPrivate(destination, true);
        await using var input = File.OpenRead(archive);
        var header = new byte[HeaderSize];
        await input.ReadExactlyAsync(header, ct);
        if (!header.AsSpan(0, 8).SequenceEqual(Magic)) throw new InvalidDataException("Unsupported encrypted backup version.");
        var dumpLength = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(40));
        var mediaLength = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(48));
        if (dumpLength <= 0 || mediaLength < -1 || mediaLength == 0) throw new InvalidDataException("Invalid encrypted backup lengths.");
        // Reject impossible lengths before allocating or writing anything; checked arithmetic rejects overflow.
        static long Blocks(long n) => n / BlockSize + (n % BlockSize == 0 ? 0 : 1);
        var mediaBytes = Math.Max(0, mediaLength);
        long expected;
        try { expected = checked(HeaderSize + dumpLength + mediaBytes + TagSize * (Blocks(dumpLength) + Blocks(mediaBytes) + 1)); }
        catch (OverflowException) { throw new InvalidDataException("Encrypted backup lengths overflow."); }
        if (input.Length != expected) throw new InvalidDataException("Encrypted backup is truncated or contains trailing data.");
        var dumpPath = Path.Combine(destination, DumpName);
        var mediaPath = dumpPath + ".assets.zip";
        var dumpCreated = false;
        var mediaCreated = false;
        try
        {
            await using var dump = ProtectedKeyFile.CreatePrivate(dumpPath);
            dumpCreated = true;
            await using var media = mediaLength < 0 ? null : ProtectedKeyFile.CreatePrivate(mediaPath);
            mediaCreated = media is not null;
            await TransformAsync(input, dump, media, header, key, encrypt: false, ct, recordCompleted);
            await dump.FlushAsync(ct);
            if (media is not null) await media.FlushAsync(ct);
            return media is not null;
        }
        catch
        {
            if (dumpCreated) File.Delete(dumpPath);
            if (mediaCreated) File.Delete(mediaPath);
            throw;
        }
    }

    private static async Task TransformAsync(Stream container, Stream dump, Stream? media, byte[] header, byte[] key, bool encrypt, CancellationToken ct, Action? recordCompleted)
    {
        var derived = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 32, header.AsSpan(8, 32).ToArray(), "Attendance backup v1"u8.ToArray());
        var plain = new byte[BlockSize];
        var cipher = new byte[BlockSize];
        var tag = new byte[TagSize];
        var nonce = new byte[12];
        var aad = new byte[HeaderSize + 8];
        header.CopyTo(aad, 0);
        ulong index = 0;
        using var aes = new AesGcm(derived, TagSize);
        try
        {
            await Part(dump, BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(40)));
            if (media is not null) await Part(media, BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(48)));
            await Record(null, 0); // authenticates completion, including the header for every archive.
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derived);
            CryptographicOperations.ZeroMemory(plain);
        }
        async Task Part(Stream part, long len)
        {
            while (len > 0)
            {
                ct.ThrowIfCancellationRequested();
                var count = (int)Math.Min(BlockSize, len);
                await Record(part, count);
                len -= count;
            }
        }
        async Task Record(Stream? part, int count)
        {
            ct.ThrowIfCancellationRequested();
            BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), index);
            BinaryPrimitives.WriteUInt64BigEndian(aad.AsSpan(HeaderSize), index++);
            if (encrypt)
            {
                if (part is not null) await part.ReadExactlyAsync(plain.AsMemory(0, count), ct);
                aes.Encrypt(nonce, plain.AsSpan(0, count), cipher.AsSpan(0, count), tag, aad);
                await container.WriteAsync(cipher.AsMemory(0, count), ct);
                await container.WriteAsync(tag, ct);
            }
            else
            {
                await container.ReadExactlyAsync(cipher.AsMemory(0, count), ct);
                await container.ReadExactlyAsync(tag, ct);
                aes.Decrypt(nonce, cipher.AsSpan(0, count), tag, plain.AsSpan(0, count), aad);
                if (part is not null) await part.WriteAsync(plain.AsMemory(0, count), ct);
            }
            if (part is not null) recordCompleted?.Invoke();
        }
    }
}
