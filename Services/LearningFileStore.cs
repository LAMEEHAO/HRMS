using System.Text;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Http;

namespace HrmsLogin.Services;

public sealed record LearningFileUploadResult(
    bool Succeeded,
    string? Url,
    string? DisplayFileName,
    long FileSizeBytes,
    string? ErrorMessage)
{
    public static LearningFileUploadResult Ok(string url, string displayFileName, long sizeBytes) =>
        new(true, url, displayFileName, sizeBytes, null);

    public static LearningFileUploadResult Fail(string errorMessage) =>
        new(false, null, null, 0, errorMessage);
}

public interface ILearningFileStore
{
    Task<LearningFileUploadResult> SaveBlockFileAsync(IFormFile? file, string blockType, CancellationToken ct = default);
}

public sealed partial class LearningFileStore : ILearningFileStore
{
    public const long MaxPdfBytes = 20L * 1024 * 1024;
    public const long MaxSlideBytes = 25L * 1024 * 1024;
    public const long MaxImageBytes = 10L * 1024 * 1024;

    private readonly string _storageRoot;
    private readonly HrmsDbContext? _db;

    [ActivatorUtilitiesConstructor]
    public LearningFileStore(IWebHostEnvironment env, HrmsDbContext db)
        : this(Path.Combine(env.ContentRootPath, "App_Data"), db)
    {
    }

    public LearningFileStore(string webRootPath, HrmsDbContext? db = null)
    {
        _storageRoot = webRootPath;
        _db = db;
    }

    public async Task<LearningFileUploadResult> SaveBlockFileAsync(IFormFile? file, string blockType, CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
        {
            return LearningFileUploadResult.Fail(Loc.T("Please choose a file to upload."));
        }

        var normalizedType = (blockType ?? string.Empty).Trim();
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();

        string subfolder;
        string fallbackBase;
        long maxBytes;

        if (string.Equals(normalizedType, "Pdf", StringComparison.OrdinalIgnoreCase))
        {
            subfolder = "pdf";
            fallbackBase = "document";
            maxBytes = MaxPdfBytes;
            if (file.Length > maxBytes)
            {
                return LearningFileUploadResult.Fail(Loc.T("PDF file exceeds the 20 MB size limit."));
            }
            if (ext != ".pdf")
            {
                return LearningFileUploadResult.Fail(Loc.T("Only PDF files (.pdf) are accepted for PDF blocks."));
            }
        }
        else if (string.Equals(normalizedType, "Ppt", StringComparison.OrdinalIgnoreCase))
        {
            subfolder = "slides";
            fallbackBase = "slides";
            maxBytes = MaxSlideBytes;
            if (file.Length > maxBytes)
            {
                return LearningFileUploadResult.Fail(Loc.T("Slide file exceeds the 25 MB size limit."));
            }
            if (ext is not (".pdf" or ".ppt" or ".pptx"))
            {
                return LearningFileUploadResult.Fail(Loc.T("Only PDF, PPT, or PPTX files are accepted for Slide blocks."));
            }
        }
        else if (string.Equals(normalizedType, "Image", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedType, "Thumbnail", StringComparison.OrdinalIgnoreCase))
        {
            var isThumbnail = string.Equals(normalizedType, "Thumbnail", StringComparison.OrdinalIgnoreCase);
            subfolder = isThumbnail ? "thumbnails" : "images";
            fallbackBase = isThumbnail ? "thumbnail" : "image";
            maxBytes = MaxImageBytes;
            if (file.Length > maxBytes)
            {
                return LearningFileUploadResult.Fail(Loc.T("Image file exceeds the 10 MB size limit."));
            }
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".gif"))
            {
                return LearningFileUploadResult.Fail(Loc.T("Only PNG, JPG, JPEG, WEBP, or GIF images are accepted."));
            }
        }
        else
        {
            return LearningFileUploadResult.Fail(Loc.T("Unsupported file upload block type."));
        }

        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        if (bytes.Length == 0 || bytes.Length > maxBytes)
        {
            return LearningFileUploadResult.Fail(Loc.T("Uploaded file size is invalid or exceeds the allowed limit."));
        }

        if (!HasValidMagicBytes(normalizedType, ext, bytes))
        {
            return LearningFileUploadResult.Fail(Loc.T("The uploaded file content does not match the selected file format."));
        }

        var safeBase = SanitizeBaseName(Path.GetFileNameWithoutExtension(file.FileName), fallbackBase);
        var assetId = Guid.NewGuid();
        var storedName = $"{assetId:N}_{safeBase}{ext}";
        var url = $"/uploads/learning/{subfolder}/{storedName}";
        var displayName = $"{safeBase}{ext}";

        if (_db is not null)
        {
            _db.LearningAssets.Add(new LearningAsset
            {
                Id = assetId,
                Url = url,
                Folder = subfolder,
                StoredName = storedName,
                ContentType = ResolveContentType(ext),
                SizeBytes = bytes.Length,
                Content = bytes,
                CreatedAt = DateTimeOffset.UtcNow
            });
            await _db.SaveChangesAsync(ct);
        }
        else
        {
            var targetDir = Path.Combine(_storageRoot, "uploads", "learning", subfolder);
            Directory.CreateDirectory(targetDir);

            var targetPath = Path.Combine(targetDir, storedName);
            await File.WriteAllBytesAsync(targetPath, bytes, ct);
        }

        return LearningFileUploadResult.Ok(url, displayName, bytes.Length);
    }

    public static string GetDisplayFileName(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return string.Empty;
        var clean = url.Trim();
        var qIdx = clean.IndexOfAny(['?', '#']);
        if (qIdx >= 0) clean = clean[..qIdx];

        var slashIdx = clean.LastIndexOf('/');
        var segment = slashIdx >= 0 ? clean[(slashIdx + 1)..] : clean;
        if (string.IsNullOrWhiteSpace(segment)) return url.Trim();

        try
        {
            segment = Uri.UnescapeDataString(segment);
        }
        catch
        {
            // Keep raw segment if unescape fails
        }

        var name = Path.GetFileName(segment);
        if (name.Length > 33 && name[32] == '_' && HexPrefix().IsMatch(name.AsSpan(0, 32)))
        {
            return name[33..];
        }

        return name;
    }

    private static bool HasValidMagicBytes(string blockType, string ext, byte[] bytes)
    {
        if (ext == ".pdf")
        {
            return bytes.Length >= 5 && Encoding.ASCII.GetString(bytes, 0, 5) == "%PDF-";
        }

        if (string.Equals(blockType, "Ppt", StringComparison.OrdinalIgnoreCase))
        {
            if (ext == ".ppt")
            {
                return bytes.Length >= 8
                    && bytes[0] == 0xD0 && bytes[1] == 0xCF && bytes[2] == 0x11 && bytes[3] == 0xE0;
            }
            if (ext == ".pptx")
            {
                return bytes.Length >= 4
                    && bytes[0] == 0x50 && bytes[1] == 0x4B
                    && ((bytes[2] == 0x03 && bytes[3] == 0x04) || (bytes[2] == 0x05 && bytes[3] == 0x06));
            }
            return false;
        }

        if (string.Equals(blockType, "Image", StringComparison.OrdinalIgnoreCase)
            || string.Equals(blockType, "Thumbnail", StringComparison.OrdinalIgnoreCase))
        {
            return ext switch
            {
                ".png" => bytes.Length >= 8
                    && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
                    && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A,
                ".jpg" or ".jpeg" => bytes.Length >= 3
                    && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
                ".gif" => bytes.Length >= 4 && Encoding.ASCII.GetString(bytes, 0, 4) == "GIF8",
                ".webp" => bytes.Length >= 12
                    && Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF"
                    && Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP",
                _ => false
            };
        }

        return false;
    }

    private static string SanitizeBaseName(string? rawName, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return fallback;
        var safe = InvalidFilenameChars().Replace(rawName.Trim(), "-");
        safe = MultipleDashes().Replace(safe, "-").Trim('-', '.');
        if (string.IsNullOrWhiteSpace(safe)) return fallback;
        return safe.Length > 80 ? safe[..80].Trim('-', '.') : safe;
    }

    private static string ResolveContentType(string ext) => ext switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".pdf" => "application/pdf",
        ".ppt" => "application/vnd.ms-powerpoint",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        _ => "application/octet-stream"
    };

    [GeneratedRegex("[^A-Za-z0-9._-]+")]
    private static partial Regex InvalidFilenameChars();

    [GeneratedRegex("-{2,}")]
    private static partial Regex MultipleDashes();

    [GeneratedRegex("^[0-9a-fA-F]{32}$")]
    private static partial Regex HexPrefix();
}
