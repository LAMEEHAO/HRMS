using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace HrmsLogin.Services;

/// <summary>Validates, stores and locates claim attachments. Files live under App_Data, never wwwroot.</summary>
public static class ClaimReceipts
{
    public const long MaxBytes = 5 * 1024 * 1024;

    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
    };

    /// <summary>Reads and checks the upload. No file is not an error: all three results are null.</summary>
    public static async Task<(string? Error, byte[]? Bytes, string? Ext)> ReadAsync(IFormFile? file)
    {
        if (file == null || file.Length == 0)
            return (null, null, null);
        if (file.Length > MaxBytes)
            return ("The attachment is larger than 5 MB.", null, null);

        var ext = Path.GetExtension(file.FileName ?? "").ToLowerInvariant();
        if (!Types.ContainsKey(ext))
            return ("Attach a PDF, JPG or PNG file.", null, null);

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();

        if (!LooksLike(ext, bytes))
            return ("That file is not a valid PDF, JPG or PNG.", null, null);

        return (null, bytes, ext);
    }

    private static bool LooksLike(string ext, byte[] b) =>
        ext switch
        {
            ".pdf" => b.Length > 4 && b[0] == 0x25 && b[1] == 0x50 && b[2] == 0x44 && b[3] == 0x46,
            ".jpg" or ".jpeg" => b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF,
            ".png" => b.Length > 8
                && b[0] == 0x89
                && b[1] == 0x50
                && b[2] == 0x4E
                && b[3] == 0x47
                && b[4] == 0x0D
                && b[5] == 0x0A
                && b[6] == 0x1A
                && b[7] == 0x0A,
            _ => false,
        };

    /// <summary>Saves the file and returns its relative path (forward slashes) to store on the claim.</summary>
    public static async Task<string> SaveAsync(
        IWebHostEnvironment env,
        long companyId,
        byte[] bytes,
        string ext
    ) => await SavePrivateAsync(env, "claims", companyId, bytes, ext);

    internal static async Task<string> SavePrivateAsync(IWebHostEnvironment env, string folder,
        long companyId, byte[] bytes, string ext)
    {
        var relative = $"{folder}/{companyId}/{Guid.NewGuid():N}{ext}";
        var full = Resolve(env, relative)!;
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, bytes);
        return relative;
    }

    /// <summary>The file's full path, or null if the stored path is empty or points outside App_Data.</summary>
    public static string? Resolve(IWebHostEnvironment env, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
            return null;

        var root = Path.GetFullPath(Path.Combine(env.ContentRootPath, "App_Data"));
        var full = Path.GetFullPath(
            Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar))
        );
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? full
            : null;
    }

    public static string ContentType(string? relative) =>
        Types.TryGetValue(Path.GetExtension(relative ?? ""), out var type)
            ? type
            : "application/octet-stream";

    public static void Delete(IWebHostEnvironment env, string? relative)
    {
        try
        {
            var full = Resolve(env, relative);
            if (full != null && File.Exists(full))
                File.Delete(full);
        }
        catch (IOException) { }
    }

    public static string SafeName(string? fileName)
    {
        var name = Path.GetFileName(fileName ?? "attachment");
        name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length == 0)
            name = "attachment";
        return name.Length > 200 ? name[^200..] : name;
    }
}
