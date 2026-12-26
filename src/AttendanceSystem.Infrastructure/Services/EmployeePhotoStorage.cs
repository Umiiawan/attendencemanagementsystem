using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace AttendanceSystem.Infrastructure.Services;

public sealed class EmployeePhotoStorage : IEmployeePhotoStorage
{
    private readonly string _storageRoot;
    private readonly ILogger<EmployeePhotoStorage> _logger;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _hostEnvironment;
    private const long MaxFileSizeBytes = 5 * 1024 * 1024; // 5 MB
    private const int MaxDimension = 2048;

    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp"
    };

    public EmployeePhotoStorage(
        IConfiguration configuration,
        IHostEnvironment hostEnvironment,
        ILogger<EmployeePhotoStorage> logger)
    {
        _configuration = configuration;
        _hostEnvironment = hostEnvironment;
        _logger = logger;

        var configuredPath = configuration["EmployeePhotoStorage:Path"];
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            _storageRoot = Path.IsPathRooted(configuredPath)
                ? configuredPath
                : Path.Combine(hostEnvironment.ContentRootPath, configuredPath);
        }
        else
        {
            _storageRoot = Path.Combine(hostEnvironment.ContentRootPath, "employee_photos");
        }

        RejectReparsePoint(_storageRoot);
        Directory.CreateDirectory(_storageRoot);
        RejectReparsePoint(_storageRoot);
        RestrictDirectory(_storageRoot);
        _logger.LogInformation("Employee photo storage initialized at {Path}", _storageRoot);
    }

    public async Task<string> StoreAsync(Guid employeeId, Stream stream, string contentType, CancellationToken cancellationToken)
    {
        if (!AllowedContentTypes.Contains(contentType))
            throw new InvalidOperationException($"Unsupported image format: {contentType}. Allowed: {string.Join(", ", AllowedContentTypes)}");

        if (!stream.CanSeek)
        {
            var ms = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken)) != 0)
            {
                if (ms.Length + read > MaxFileSizeBytes) throw new InvalidOperationException("Photo exceeds 5 MB.");
                ms.Write(buffer, 0, read);
            }
            stream = ms;
        }

        if (stream.Length > MaxFileSizeBytes)
            throw new InvalidOperationException($"File size exceeds maximum of {MaxFileSizeBytes / (1024 * 1024)} MB");

        // Validate image dimensions
        var validation = ValidateImageAsync(stream, contentType, cancellationToken);
        if (!validation.IsValid)
            throw new InvalidOperationException(validation.ErrorMessage ?? "Invalid image");

        // Generate storage key
        var extension = GetExtension(contentType);
        var storageKey = $"{employeeId}/{Guid.NewGuid()}{extension}";
        var fullPath = GetFullPath(employeeId, storageKey);

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        RejectReparsePoint(Path.GetDirectoryName(fullPath)!);
        RejectReparsePoint(fullPath);
        RestrictDirectory(Path.GetDirectoryName(fullPath)!);

        // Save the original
        stream.Position = 0;
        await using (var fileStream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await stream.CopyToAsync(fileStream, cancellationToken);
        }
        RestrictFile(fullPath);

        // Generate thumbnail
        await GenerateThumbnailAsync(fullPath, cancellationToken);

        _logger.LogInformation("Stored photo for employee {EmployeeId} at {StorageKey}", employeeId, storageKey);
        return storageKey;
    }

    public async Task<Stream?> GetAsync(Guid employeeId, string storageKey, CancellationToken cancellationToken)
    {
        var fullPath = GetFullPath(employeeId, storageKey);
        if (!File.Exists(fullPath))
            return null;

        var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true);
        return stream;
    }

    public async Task<bool> DeleteAsync(Guid employeeId, string storageKey, CancellationToken cancellationToken)
    {
        var fullPath = GetFullPath(employeeId, storageKey);
        var thumbPath = GetThumbnailPath(fullPath);
        RejectReparsePoint(thumbPath);

        var deleted = false;
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
            deleted = true;
        }
        if (File.Exists(thumbPath))
        {
            File.Delete(thumbPath);
            deleted = true;
        }

        // Clean up empty directories
        var dir = Path.GetDirectoryName(fullPath);
        if (dir != null && Directory.Exists(dir))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(dir).Any())
                    Directory.Delete(dir);
            }
            catch { /* ignore */ }
        }

        return deleted;
    }

    public string GetPublicUrl(Guid employeeId, string storageKey)
    {
        return $"/api/v1/employees/{employeeId}/photo/{storageKey}";
    }

    public async Task<bool> ExistsAsync(Guid employeeId, string storageKey, CancellationToken cancellationToken)
    {
        var fullPath = GetFullPath(employeeId, storageKey);
        return File.Exists(fullPath);
    }

    private string GetFullPath(Guid employeeId, string storageKey)
    {
        // Validate storage key to prevent path traversal or escaped storage roots.
        var parts = storageKey.Split('/');
        if (parts.Length != 2 || !Guid.TryParse(parts[0], out var owner) || owner != employeeId ||
            !Guid.TryParse(Path.GetFileNameWithoutExtension(parts[1]), out _) ||
            Path.GetExtension(parts[1]) is not (".jpg" or ".png" or ".webp") ||
            parts[1].Contains('\\') || storageKey.Contains("..") || storageKey.StartsWith("/") || storageKey.StartsWith("\\"))
            throw new InvalidOperationException("Invalid storage key");

        var root = Path.GetFullPath(_storageRoot);
        var fullPath = Path.GetFullPath(Path.Combine(root, storageKey));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid storage key");
        // Check the configured root and every storage-key component, including a dangling link.
        RejectReparsePoint(root);
        RejectReparsePoint(Path.GetDirectoryName(fullPath)!);
        RejectReparsePoint(fullPath);
        return fullPath;
    }

    private static void RejectReparsePoint(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Photo storage cannot traverse symbolic links or reparse points.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private static void RestrictFile(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private static void RestrictDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private string GetThumbnailPath(string fullPath)
    {
        var dir = Path.GetDirectoryName(fullPath)!;
        var fileName = Path.GetFileNameWithoutExtension(fullPath);
        return Path.Combine(dir, $"{fileName}_thumb.jpg");
    }

    private string GetExtension(string contentType) => contentType switch
    {
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "image/webp" => ".webp",
        _ => ".bin"
    };

    private static PhotoValidationResult ValidateImageAsync(Stream stream, string contentType, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        stream.Position = 0;
        try
        {
            var bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
            using var skStream = new SKMemoryStream(bytes);
            using var codec = SKCodec.Create(skStream);
            if (codec is null)
                return new PhotoValidationResult(false, "Invalid image file: the image could not be decoded.", 0, 0, 0, contentType);
            var expected = contentType.ToLowerInvariant() switch { "image/jpeg" => SKEncodedImageFormat.Jpeg, "image/png" => SKEncodedImageFormat.Png, "image/webp" => SKEncodedImageFormat.Webp, _ => (SKEncodedImageFormat)(-1) };
            // Skia reports 0 frames for some static images; only multi-frame images are animated.
            if (codec.EncodedFormat != expected || codec.FrameCount > 1)
                return new PhotoValidationResult(false, "Image format does not match the declared type or is animated.", 0, 0, bytes.Length, contentType);
            var info = codec.Info;
            if (info.Width <= 0 || info.Height <= 0)
                return new PhotoValidationResult(false, "Invalid image file: image dimensions are invalid.", 0, 0, 0, contentType);
            if (info.Width > MaxDimension || info.Height > MaxDimension)
                return new PhotoValidationResult(false, $"Image dimensions exceed maximum of {MaxDimension}x{MaxDimension}", info.Width, info.Height, bytes.Length, contentType);
            using var decoded = SKBitmap.Decode(bytes);
            if (decoded is null || decoded.Width != info.Width || decoded.Height != info.Height)
                return new PhotoValidationResult(false, "Invalid image file: full image decoding failed.", info.Width, info.Height, bytes.Length, contentType);
            return new PhotoValidationResult(true, null, info.Width, info.Height, bytes.Length, contentType);
        }
        catch (Exception ex)
        {
            return new PhotoValidationResult(false, $"Invalid image file: {ex.Message}", 0, 0, 0, contentType);
        }
        finally
        {
            if (stream.CanSeek) stream.Position = 0;
        }
    }

    private Task GenerateThumbnailAsync(string fullPath, CancellationToken cancellationToken)
    {
        var thumbPath = GetThumbnailPath(fullPath);
        const int thumbSize = 160;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var original = SKBitmap.Decode(fullPath);
            if (original is null) return Task.CompletedTask;
            var ratio = Math.Min((double)thumbSize / original.Width, (double)thumbSize / original.Height);
            var newWidth = Math.Max(1, (int)(original.Width * ratio));
            var newHeight = Math.Max(1, (int)(original.Height * ratio));
            using var resized = original.Resize(new SKImageInfo(newWidth, newHeight), SKFilterQuality.High);
            if (resized is null) return Task.CompletedTask;
            using var image = SKImage.FromBitmap(resized);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 82);
            if (data is null) return Task.CompletedTask;
            RejectReparsePoint(thumbPath);
            using var output = new FileStream(thumbPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            data.SaveTo(output);
            RestrictFile(thumbPath);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to generate thumbnail for {Path}", fullPath);
        }
        return Task.CompletedTask;
    }
}