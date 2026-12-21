using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace TexasPortal.Api.Controllers;

public static class DocumentUploadHelper
{
    public const long MaxFileSizeBytes = 10 * 1024 * 1024; // 10 MB per file
    public const long MaxImageSizeBytes = 20 * 1024 * 1024; // 20 MB per image
    public const int MaxFilesPerRequest = 20;

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".jpg", ".jpeg", ".png", ".webp"
    };

    private static readonly Dictionary<string, string> ExtensionContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp"
    };

    public static async Task<SavedDocumentResult> SaveValidatedDocumentAsync(
        IFormFile file,
        string subFolder,
        string? webRootPath,
        CancellationToken ct = default)
    {
        if (file == null || file.Length == 0)
        {
            throw new ArgumentException("Empty files cannot be uploaded.");
        }

        if (file.Length > MaxFileSizeBytes)
        {
            throw new ArgumentException($"File '{Path.GetFileName(file.FileName)}' exceeds the 10 MB limit.");
        }

        var safeOriginalName = Path.GetFileName(file.FileName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(safeOriginalName))
        {
            safeOriginalName = "document";
        }
        if (safeOriginalName.Length > 255)
        {
            safeOriginalName = safeOriginalName[^255..];
        }

        var extension = Path.GetExtension(safeOriginalName);
        if (string.IsNullOrWhiteSpace(extension) || !AllowedExtensions.Contains(extension))
        {
            throw new ArgumentException($"Unsupported file type for '{safeOriginalName}'. Allowed: PDF, JPG, JPEG, PNG, WEBP.");
        }

        // Verify magic bytes so spoofed extensions are rejected
        await using var inputStream = file.OpenReadStream();
        var header = new byte[12];
        var bytesRead = await inputStream.ReadAsync(header.AsMemory(0, header.Length), ct);
        if (!MatchesSignature(extension, header, bytesRead))
        {
            throw new ArgumentException($"File '{safeOriginalName}' contents do not match its {extension} extension.");
        }

        inputStream.Position = 0;

        var webRoot = string.IsNullOrWhiteSpace(webRootPath)
            ? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot")
            : webRootPath;

        var uploadsFolder = Path.Combine(webRoot, "uploads", subFolder);
        if (!Directory.Exists(uploadsFolder))
        {
            Directory.CreateDirectory(uploadsFolder);
        }

        var normalizedExt = extension.ToLowerInvariant();
        var storedFileName = $"{Guid.NewGuid()}{normalizedExt}";
        var fullPath = Path.Combine(uploadsFolder, storedFileName);

        await using (var output = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await inputStream.CopyToAsync(output, ct);
        }

        var contentType = ExtensionContentTypes.TryGetValue(normalizedExt, out var mappedType)
            ? mappedType
            : file.ContentType;

        return new SavedDocumentResult(
            OriginalFileName: safeOriginalName,
            RelativePath: $"/uploads/{subFolder}/{storedFileName}",
            FullDiskPath: fullPath,
            ContentType: contentType,
            FileSizeBytes: file.Length
        );
    }

    public static void DeleteIfExists(string? relativePath, string? webRootPath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return;

        var webRoot = string.IsNullOrWhiteSpace(webRootPath)
            ? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot")
            : webRootPath;

        var trimmed = relativePath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(webRoot, trimmed));
        var uploadsRoot = Path.GetFullPath(Path.Combine(webRoot, "uploads"));

        if (fullPath.StartsWith(uploadsRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }
    }

    public static async Task<SavedDocumentResult> SaveValidatedImageAsync(
        IFormFile file,
        string subFolder,
        string? webRootPath,
        CancellationToken ct = default)
    {
        if (file == null || file.Length == 0)
        {
            throw new ArgumentException("No image file was uploaded.");
        }

        if (file.Length > MaxImageSizeBytes)
        {
            throw new ArgumentException($"Image '{Path.GetFileName(file.FileName)}' exceeds the 20 MB limit.");
        }

        var safeOriginalName = Path.GetFileName(file.FileName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(safeOriginalName))
        {
            safeOriginalName = "image";
        }
        if (safeOriginalName.Length > 255)
        {
            safeOriginalName = safeOriginalName[^255..];
        }

        await using var inputStream = file.OpenReadStream();
        using var buffer = new MemoryStream();
        await inputStream.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();

        var detected = DetectImageFormat(bytes);
        if (detected == null)
        {
            throw new ArgumentException($"Unsupported or invalid image file '{safeOriginalName}'. Allowed formats: JPG, PNG, WEBP, GIF.");
        }

        var (normalizedExt, contentType) = detected.Value;
        var webRoot = string.IsNullOrWhiteSpace(webRootPath)
            ? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot")
            : webRootPath;

        var uploadsFolder = Path.Combine(webRoot, "uploads", subFolder);
        if (!Directory.Exists(uploadsFolder))
        {
            Directory.CreateDirectory(uploadsFolder);
        }

        var storedFileName = $"{Guid.NewGuid()}{normalizedExt}";
        var fullPath = Path.Combine(uploadsFolder, storedFileName);
        await File.WriteAllBytesAsync(fullPath, bytes, ct);

        return new SavedDocumentResult(
            OriginalFileName: safeOriginalName,
            RelativePath: $"/uploads/{subFolder}/{storedFileName}",
            FullDiskPath: fullPath,
            ContentType: contentType,
            FileSizeBytes: bytes.LongLength
        );
    }

    private static (string Extension, string ContentType)? DetectImageFormat(byte[] header)
    {
        var len = header.Length;
        if (len >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
            && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A)
        {
            return (".png", "image/png");
        }
        if (len >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return (".jpg", "image/jpeg");
        }
        if (len >= 12
            && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
            && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50)
        {
            return (".webp", "image/webp");
        }
        if (len >= 6
            && header[0] == 0x47 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x38
            && (header[4] == 0x37 || header[4] == 0x39) && header[5] == 0x61)
        {
            return (".gif", "image/gif");
        }
        return null;
    }

    private static bool MatchesSignature(string extension, byte[] header, int len)
    {
        switch (extension.ToLowerInvariant())
        {
            case ".pdf":
                return len >= 4 && header[0] == 0x25 && header[1] == 0x50 && header[2] == 0x44 && header[3] == 0x46; // %PDF
            case ".png":
                return len >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
                    && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A;
            case ".jpg":
            case ".jpeg":
                return len >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
            case ".webp":
                return len >= 12
                    && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46 // RIFF
                    && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50; // WEBP
            default:
                return false;
        }
    }
}

public sealed record SavedDocumentResult(
    string OriginalFileName,
    string RelativePath,
    string FullDiskPath,
    string? ContentType,
    long FileSizeBytes);
