using System.Text;
using Microsoft.AspNetCore.Http;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed class AccFileStore(IWebHostEnvironment env)
{
    public const long MaxBytes = 10 * 1024 * 1024;

    private string Folder(long companyId)
    {
        var path = Path.Combine(env.ContentRootPath, "App_Data", "accounting", companyId.ToString());
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Reads and validates an uploaded PDF. Returns the bytes, or an error message.</summary>
    public static async Task<(byte[]? Bytes, string? Error)> ReadPdfAsync(IFormFile? file)
    {
        if (file == null || file.Length == 0) return (null, Loc.T("Choose a PDF file."));
        if (file.Length > MaxBytes) return (null, Loc.T("The file is larger than 10 MB."));
        if (!string.Equals(Path.GetExtension(file.FileName), ".pdf", StringComparison.OrdinalIgnoreCase))
            return (null, Loc.T("Only PDF files are accepted."));

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        return bytes.Length > 5 && Encoding.ASCII.GetString(bytes, 0, 5) == "%PDF-"
            ? (bytes, null)
            : (null, Loc.T("That file is not a valid PDF."));
    }

    public async Task<string> SaveAsync(long companyId, byte[] bytes)
    {
        var stored = Guid.NewGuid().ToString("N") + ".pdf";
        await File.WriteAllBytesAsync(Path.Combine(Folder(companyId), stored), bytes);
        return stored;
    }

    public string PathOf(long companyId, string stored) =>
        Path.Combine(Folder(companyId), Path.GetFileName(stored));

    public void Delete(long companyId, string stored)
    {
        try
        {
            var path = PathOf(companyId, stored);
            if (File.Exists(path)) File.Delete(path);
        }
        catch { /* a leftover file is harmless */ }
    }
}