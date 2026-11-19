using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace HrmsLogin.Services;

public sealed record EmailTemplateImageItem(
    Guid Id,
    string FileName,
    string ContentType,
    int Width,
    int Height,
    bool IsGlobal,
    bool CanDelete,
    DateTimeOffset CreatedAt,
    string Token);

public sealed partial class EmailTemplateAdminService
{
    private const string ImageProtectorPurpose = "HRMS.EmailTemplateImages.v1";
    private const int MaxUploadBytes = 5 * 1024 * 1024;
    private const int MaxStoredBytes = 2_000_000;
    private const int MaxPixels = 16_000_000;
    private const int MaxOutputWidth = 600;
    private const int MaxOutputHeight = 2000;
    private static readonly SemaphoreSlim ImageSlots = new(2, 2);

    public Task<RenderedTemplate> RenderPreviewAsync(
        EmailTemplateDefinition definition,
        string subject,
        string body,
        IReadOnlyDictionary<string, string> values,
        bool companyScope,
        string? culture = null,
        CancellationToken ct = default)
        => Templates.RenderPreviewAsync(definition, subject, body, values, ScopeCompany(companyScope), culture, ct);

    private async Task EnsureImagesInScopeAsync(string body, long? company, CancellationToken ct)
    {
        var ids = EmailTemplateRenderer.ImageIds(body);
        if (ids.Count == 0) return;
        var found = await db.Set<SystemEmailTemplateImage>().AsNoTracking()
            .Where(x => ids.Contains(x.Id) && (x.CompanyId == null || (company != null && x.CompanyId == company)))
            .Select(x => x.Id)
            .ToListAsync(ct);
        if (found.Count != ids.Count)
            throw new EmailTemplateRuleException("One or more inline images were not found in this scope.");
    }

    public async Task<IReadOnlyList<EmailTemplateImageItem>> ListImagesAsync(CancellationToken ct = default, bool companyScope = false)
    {
        var access = await AccessAsync(ct, companyScope);
        var company = ScopeCompany(companyScope);
        try
        {
            var rows = await db.Set<SystemEmailTemplateImage>().AsNoTracking()
                .Where(x => x.CompanyId == null || (company != null && x.CompanyId == company))
                .OrderByDescending(x => x.CompanyId == company)
                .ThenByDescending(x => x.CreatedAt)
                .Take(60)
                .Select(x => new { x.Id, x.CompanyId, x.FileName, x.ContentType, x.Width, x.Height, x.CreatedAt })
                .ToListAsync(ct);
            return rows.Select(x => new EmailTemplateImageItem(
                x.Id,
                x.FileName,
                x.ContentType,
                x.Width,
                x.Height,
                x.CompanyId == null,
                access.CanEdit,
                x.CreatedAt,
                $"[[img:{x.Id:N}]]")).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            return [];
        }
    }

    public async Task<(string ContentType, byte[] Bytes)?> ReadImageBytesAsync(Guid id, CancellationToken ct = default, bool companyScope = false)
    {
        await AccessAsync(ct, companyScope);
        var company = ScopeCompany(companyScope);
        if (protection == null) return null;
        var row = await db.Set<SystemEmailTemplateImage>().AsNoTracking()
            .Where(x => x.Id == id && (x.CompanyId == null || (company != null && x.CompanyId == company)))
            .Select(x => new { x.Id, x.ContentType, x.Content })
            .SingleOrDefaultAsync(ct);
        if (row == null) return null;
        var bytes = protection.CreateProtector(ImageProtectorPurpose, row.Id.ToString("N")).Unprotect(row.Content);
        return (row.ContentType, bytes);
    }

    public async Task<EmailTemplateImageItem> UploadImageAsync(IFormFile file, CancellationToken ct = default, bool companyScope = false)
    {
        if (!(await AccessAsync(ct, companyScope)).CanEdit) throw new UnauthorizedAccessException();
        if (protection == null) throw new InvalidOperationException("Data protection is required for email template images.");
        var company = ScopeCompany(companyScope);
        var since = DateTimeOffset.UtcNow.AddHours(-1);
        if (await db.Set<SystemEmailTemplateImage>().AsNoTracking().CountAsync(x => x.CreatedBy == Actor && x.CreatedAt >= since, ct) >= 20)
            throw new EmailTemplateRuleException("Upload limit reached. Wait before uploading more images.");

        var (bytes, contentType, width, height, normalizedExt) = await ProcessEmailImageAsync(file, ct);
        var safeName = SanitizeFileName(file.FileName, normalizedExt);
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var protectedBytes = protection.CreateProtector(ImageProtectorPurpose, id.ToString("N")).Protect(bytes);

        db.Add(new SystemEmailTemplateImage
        {
            Id = id,
            CompanyId = company,
            FileName = safeName,
            ContentType = contentType,
            Content = protectedBytes,
            Width = width,
            Height = height,
            CreatedAt = now,
            CreatedBy = Actor
        });
        Audit("upload-image", 0, new { imageId = id, fileName = safeName, width, height, contentType }, company);
        await db.SaveChangesAsync(ct);
        return new EmailTemplateImageItem(id, safeName, contentType, width, height, company == null, true, now, $"[[img:{id:N}]]");
    }

    public async Task DeleteImageAsync(Guid id, CancellationToken ct = default, bool companyScope = false)
    {
        if (!(await AccessAsync(ct, companyScope)).CanEdit) throw new UnauthorizedAccessException();
        var company = ScopeCompany(companyScope);
        var image = await db.Set<SystemEmailTemplateImage>().SingleOrDefaultAsync(
                x => x.Id == id && (x.CompanyId == company || (company != null && x.CompanyId == null)),
                ct)
            ?? throw new EmailTemplateRuleException("Image not found or belongs to another scope.");
        db.Remove(image);
        Audit("delete-image", 0, new { imageId = id, image.FileName }, company);
        await db.SaveChangesAsync(ct);
    }

    private static string SanitizeFileName(string? rawName, string extension)
    {
        var stem = Path.GetFileNameWithoutExtension(rawName ?? "") ?? "";
        var cleaned = new string(stem.Where(c => !char.IsControl(c) && c is not ('<' or '>' or '"' or '\'' or '/' or '\\')).ToArray()).Trim();
        if (cleaned.Length == 0) cleaned = "image";
        if (cleaned.Length > 100) cleaned = cleaned[..100].Trim();
        return cleaned + extension;
    }

    private static async Task<(byte[] Bytes, string ContentType, int Width, int Height, string Extension)> ProcessEmailImageAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length is <= 0 or > MaxUploadBytes)
            throw new EmailTemplateRuleException("Choose an image up to 5 MB.");
        await ImageSlots.WaitAsync(ct);
        try
        {
            await using var stream = file.OpenReadStream();
            using var memory = new MemoryStream();
            var buffer = new byte[81920];
            int count;
            while ((count = await stream.ReadAsync(buffer, ct)) > 0)
            {
                if (memory.Length + count > MaxUploadBytes)
                    throw new EmailTemplateRuleException("Choose an image up to 5 MB.");
                await memory.WriteAsync(buffer.AsMemory(0, count), ct);
            }

            using var data = SKData.CreateCopy(memory.ToArray());
            using var codec = SKCodec.Create(data);
            if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp) || codec.FrameCount > 1)
                throw new EmailTemplateRuleException("Use a non-animated JPG, PNG or WebP image.");

            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            var validExt = codec.EncodedFormat switch
            {
                SKEncodedImageFormat.Jpeg => ext is ".jpg" or ".jpeg",
                SKEncodedImageFormat.Png => ext == ".png",
                _ => ext == ".webp"
            };
            if (!validExt)
                throw new EmailTemplateRuleException("The file extension does not match the image contents.");

            var info = codec.Info;
            if (info.Width < 16 || info.Height < 16 || info.Width > 8000 || info.Height > 8000 || (long)info.Width * info.Height > MaxPixels)
                throw new EmailTemplateRuleException("Choose an image at least 16 pixels on each side, up to 8,000 pixels per side and 16 megapixels.");

            ct.ThrowIfCancellationRequested();
            using var color = SKColorSpace.CreateSrgb();
            using var source = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, color));
            if (codec.GetPixels(source.Info, source.GetPixels()) != SKCodecResult.Success)
                throw new EmailTemplateRuleException("The image is incomplete or cannot be decoded.");

            var origin = (int)codec.EncodedOrigin;
            var swapped = origin >= 5;
            using var oriented = new SKBitmap(new SKImageInfo(swapped ? info.Height : info.Width, swapped ? info.Width : info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, color));
            using (var canvas = new SKCanvas(oriented))
            {
                var w = info.Width;
                var h = info.Height;
                var matrix = origin switch
                {
                    2 => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
                    3 => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
                    4 => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
                    5 => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
                    6 => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
                    7 => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
                    8 => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
                    _ => SKMatrix.Identity
                };
                canvas.Clear(SKColors.Transparent);
                canvas.SetMatrix(matrix);
                using var rawImage = SKImage.FromBitmap(source);
                canvas.DrawImage(rawImage, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
            }

            var scale = Math.Min(1.0, Math.Min((double)MaxOutputWidth / oriented.Width, (double)MaxOutputHeight / oriented.Height));
            var outW = Math.Max(1, (int)Math.Round(oriented.Width * scale));
            var outH = Math.Max(1, (int)Math.Round(oriented.Height * scale));

            using var output = SKSurface.Create(new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Premul, color));
            if (output == null)
                throw new EmailTemplateRuleException("The image could not be processed. Try another JPG, PNG or WebP.");

            var isJpeg = codec.EncodedFormat == SKEncodedImageFormat.Jpeg;
            output.Canvas.Clear(isJpeg ? SKColors.White : SKColors.Transparent);
            using var orientedImage = SKImage.FromBitmap(oriented);
            using var paint = new SKPaint { IsAntialias = true };
            output.Canvas.DrawImage(orientedImage, new SKRect(0, 0, outW, outH), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);

            using var snapshot = output.Snapshot();
            var targetFormat = isJpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png;
            using var encoded = snapshot.Encode(targetFormat, isJpeg ? 90 : 100);
            var bytes = encoded?.ToArray() ?? throw new EmailTemplateRuleException("Could not save the processed image.");
            if (bytes.Length > MaxStoredBytes)
                throw new EmailTemplateRuleException("The processed image is too large. Choose a simpler or smaller image.");

            return (bytes, isJpeg ? "image/jpeg" : "image/png", outW, outH, isJpeg ? ".jpg" : ".png");
        }
        catch (EmailTemplateRuleException) { throw; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or OverflowException)
        {
            throw new EmailTemplateRuleException("The image could not be processed. Try another JPG, PNG or WebP.");
        }
        finally
        {
            ImageSlots.Release();
        }
    }
}
