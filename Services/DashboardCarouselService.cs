using System.Globalization;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace HrmsLogin.Services;

public sealed record CarouselImageTransform(
    double PanX = 0,
    double PanY = 0,
    double Zoom = 1,
    int Rotation = 0,
    string FitMode = "cover",
    string OutputSize = "standard");

public sealed record CarouselSlideView(
    Guid Id,
    string? Title,
    string? Subtitle,
    string? BadgeText,
    string Tone,
    string? ActionLabel,
    string? ActionUrl,
    bool HasImage,
    string? ImageName,
    int ImageSize,
    IReadOnlyList<long> TargetDepartmentIds,
    DateTimeOffset StartsAt,
    DateTimeOffset? EndsAt,
    int SortOrder,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt)
{
    public string Layout => DashboardCarouselService.ReadAppearance(Tone).Layout;
    public string Accent => DashboardCarouselService.ReadAppearance(Tone).Accent;
    public string Focus => DashboardCarouselService.ReadAppearance(Tone).Focus;
}

public sealed record CarouselImagePayload(byte[] Content, string ContentType, string FileName);

public sealed class DashboardCarouselService(HrmsDbContext db)
{
    public const string ModuleSlug = "dashboard-carousel-setup";
    public const int MaxImageBytes = 8 * 1024 * 1024;
    public static readonly string[] AllowedTones = ["brand", "urgent", "important", "success", "photo"];

    private bool? _ready;

    public async Task<bool> ReadyAsync(CancellationToken ct = default)
    {
        if (_ready.HasValue) return _ready.Value;
        try
        {
            if (db.Database.IsSqlServer())
            {
                var exists = await db.Database
                    .SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID(N'dbo.dashboard_carousel_slides', N'U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]")
                    .FirstOrDefaultAsync(ct);
                _ready = exists == 1;
            }
            else
            {
                _ = await db.DashboardCarouselSlides.AsNoTracking().Take(1).AnyAsync(ct);
                _ready = true;
            }
        }
        catch
        {
            _ready = false;
        }
        return _ready.Value;
    }

    public async Task<IReadOnlyList<CarouselSlideView>> GetActiveSlidesForUserAsync(
        long companyId,
        long? departmentId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        if (!await ReadyAsync(ct)) return [];

        var rows = await db.DashboardCarouselSlides.AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.IsActive && s.StartsAt <= now && (s.EndsAt == null || s.EndsAt > now))
            .OrderBy(s => s.SortOrder)
            .ThenByDescending(s => s.CreatedAt)
            .Select(s => new
            {
                s.Id,
                s.Title,
                s.Subtitle,
                s.BadgeText,
                s.Tone,
                s.ActionLabel,
                s.ActionUrl,
                HasImage = s.ImageSize > 0,
                s.ImageName,
                s.ImageSize,
                s.TargetDepartmentIds,
                s.StartsAt,
                s.EndsAt,
                s.SortOrder,
                s.IsActive,
                s.CreatedAt,
                s.UpdatedAt
            })
            .ToListAsync(ct);

        var result = new List<CarouselSlideView>(rows.Count);
        foreach (var s in rows)
        {
            var targets = ParseDepartmentIds(s.TargetDepartmentIds);
            if (targets.Count > 0 && (!departmentId.HasValue || !targets.Contains(departmentId.Value)))
                continue;

            result.Add(new CarouselSlideView(
                s.Id, s.Title, s.Subtitle, s.BadgeText, NormalizeTone(s.Tone),
                s.ActionLabel, SanitizeActionUrl(s.ActionUrl), s.HasImage, s.ImageName, s.ImageSize,
                targets, s.StartsAt, s.EndsAt, s.SortOrder, s.IsActive, s.CreatedAt, s.UpdatedAt));
        }

        return result;
    }

    public async Task<IReadOnlyList<CarouselSlideView>> GetCompanySlidesAsync(long companyId, CancellationToken ct = default)
    {
        if (!await ReadyAsync(ct)) return [];

        var rows = await db.DashboardCarouselSlides.AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .OrderBy(s => s.SortOrder)
            .ThenByDescending(s => s.CreatedAt)
            .Select(s => new
            {
                s.Id,
                s.Title,
                s.Subtitle,
                s.BadgeText,
                s.Tone,
                s.ActionLabel,
                s.ActionUrl,
                HasImage = s.ImageSize > 0,
                s.ImageName,
                s.ImageSize,
                s.TargetDepartmentIds,
                s.StartsAt,
                s.EndsAt,
                s.SortOrder,
                s.IsActive,
                s.CreatedAt,
                s.UpdatedAt
            })
            .ToListAsync(ct);

        return rows.Select(s => new CarouselSlideView(
            s.Id, s.Title, s.Subtitle, s.BadgeText, NormalizeTone(s.Tone),
            s.ActionLabel, SanitizeActionUrl(s.ActionUrl), s.HasImage, s.ImageName, s.ImageSize,
            ParseDepartmentIds(s.TargetDepartmentIds), s.StartsAt, s.EndsAt, s.SortOrder, s.IsActive, s.CreatedAt, s.UpdatedAt))
            .ToList();
    }

    public async Task<CarouselImagePayload?> GetImageAsync(Guid id, long companyId, CancellationToken ct = default)
    {
        if (!await ReadyAsync(ct)) return null;

        var row = await db.DashboardCarouselSlides.AsNoTracking()
            .Where(s => s.Id == id && s.CompanyId == companyId && s.ImageContent != null && s.ImageSize > 0)
            .Select(s => new { s.ImageContent, s.ImageContentType, s.ImageName })
            .FirstOrDefaultAsync(ct);

        if (row?.ImageContent is not { Length: > 0 }) return null;
        return new CarouselImagePayload(
            row.ImageContent,
            string.IsNullOrWhiteSpace(row.ImageContentType) ? "image/png" : row.ImageContentType,
            string.IsNullOrWhiteSpace(row.ImageName) ? "banner.png" : row.ImageName);
    }

    public static string SlideStatus(CarouselSlideView slide, DateTimeOffset now)
    {
        if (!slide.IsActive) return "Disabled";
        if (slide.StartsAt > now) return "Scheduled";
        if (slide.EndsAt.HasValue && slide.EndsAt.Value <= now) return "Expired";
        return "Active";
    }

    // Keep the combined appearance in the existing 16-character Tone column.
    public static string SaveAppearance(string? layout, string? accent, string? focus)
    {
        var layoutCode = layout switch { "caption" => "i", "split" => "s", _ => "p" };
        var badge = accent is "urgent" or "important" or "success" ? accent : "brand";
        var focusCode = layoutCode == "p" ? focus switch { "top" => "t", "bottom" => "b", _ => "c" } : "c";
        return $"{layoutCode}:{badge}:{focusCode}";
    }

    public static (string Layout, string Accent, string Focus) ReadAppearance(string? tone)
    {
        var parts = (tone ?? "").ToLowerInvariant().Split(':');
        if (parts is [var layout, var accent, var focus] && layout is "s" or "i" or "p")
            return (layout == "i" ? "caption" : layout == "p" ? "banner" : "split",
                accent is "urgent" or "important" or "success" ? accent : "brand",
                layout == "p" ? focus switch { "t" => "top", "b" => "bottom", _ => "center" } : "center");

        return ("banner",
            parts[0] is "urgent" or "important" or "success" ? parts[0] : "brand", "center");
    }

    private static string NormalizeTone(string? tone)
    {
        var (layout, accent, focus) = ReadAppearance(tone);
        return SaveAppearance(layout, accent, focus);
    }

    public static IReadOnlyList<long> ParseDepartmentIds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        var list = new List<long>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0 && !list.Contains(id))
                list.Add(id);
        }
        return list;
    }

    public static string? FormatDepartmentIds(IEnumerable<long>? ids)
    {
        if (ids is null) return null;
        var clean = ids.Where(id => id > 0).Distinct().OrderBy(id => id).ToArray();
        return clean.Length == 0 ? null : string.Join(",", clean);
    }

    public static string? SanitizeActionUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var url = raw.Trim();
        if (url.Length > 300) return null;
        if (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal))
            return url;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            return uri.AbsoluteUri;
        return null;
    }

    public static async Task<CarouselImagePayload> ReadValidatedImageAsync(IFormFile file, CancellationToken ct = default)
    {
        if (file.Length <= 0 || file.Length > MaxImageBytes)
            throw new InvalidDataException("Choose a PNG, JPG, or WebP image up to 8 MB.");

        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        if (name.Length is 0 or > 180 || name.Any(char.IsControl))
            throw new InvalidDataException("The image filename is invalid.");

        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp"))
            throw new InvalidDataException("Only PNG, JPG, and WebP images are supported.");

        using var ms = new MemoryStream((int)file.Length);
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        string? detectedType = DetectImageContentType(bytes);
        if (detectedType is null)
            throw new InvalidDataException("The uploaded file is not a valid PNG, JPG, or WebP image.");

        return new CarouselImagePayload(bytes, detectedType, name);
    }

    public static CarouselImagePayload ProcessBannerImage(byte[] sourceBytes, string fileName, CarouselImageTransform transform)
    {
        if (sourceBytes.Length is <= 0 or > MaxImageBytes)
            throw new InvalidDataException("Choose a PNG, JPG, or WebP image up to 8 MB.");

        var rotation = transform.Rotation is 90 or 180 or 270 ? transform.Rotation : 0;
        var fitMode = string.Equals(transform.FitMode, "contain", StringComparison.OrdinalIgnoreCase) ? "contain" : "cover";
        var minZoom = fitMode == "contain" ? 0.5 : 1.0;
        var zoom = double.IsFinite(transform.Zoom) ? Math.Clamp(transform.Zoom, minZoom, 3.0) : 1.0;
        var panX = double.IsFinite(transform.PanX) ? Math.Clamp(transform.PanX, -1.0, 1.0) : 0.0;
        var panY = double.IsFinite(transform.PanY) ? Math.Clamp(transform.PanY, -1.0, 1.0) : 0.0;

        using var data = SKData.CreateCopy(sourceBytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
            throw new InvalidDataException("The image could not be decoded. Use a PNG, JPG, or WebP image.");

        var info = codec.Info;
        if (info.Width < 32 || info.Height < 32 || info.Width > 8000 || info.Height > 8000 || (long)info.Width * info.Height > 25_000_000)
            throw new InvalidDataException("Choose an image from 32 to 8,000 pixels per side (up to 25 megapixels).");

        using var color = SKColorSpace.CreateSrgb();
        using var decoded = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, color));
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
            throw new InvalidDataException("The image is incomplete or cannot be decoded.");

        // Normalize EXIF orientation before applying rotation & crop
        var origin = (int)codec.EncodedOrigin;
        var swappedOrigin = origin >= 5;
        using var oriented = new SKBitmap(new SKImageInfo(
            swappedOrigin ? info.Height : info.Width,
            swappedOrigin ? info.Width : info.Height,
            SKColorType.Rgba8888, SKAlphaType.Premul, color));
        using (var orientCanvas = new SKCanvas(oriented))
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
            orientCanvas.Clear(SKColors.Transparent);
            orientCanvas.SetMatrix(matrix);
            using var rawImg = SKImage.FromBitmap(decoded);
            orientCanvas.DrawImage(rawImg, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        }

        var swappedRot = rotation is 90 or 270;
        double rw = swappedRot ? oriented.Height : oriented.Width;
        double rh = swappedRot ? oriented.Width : oriented.Height;

        int outW, outH;
        switch ((transform.OutputSize ?? "standard").ToLowerInvariant())
        {
            case "compact":
                outW = 960; outH = 300;
                break;
            case "hd":
                outW = 1600; outH = 500;
                break;
            case "original":
            {
                var scaleDown = Math.Min(1.0, Math.Min(1600.0 / rw, 1200.0 / rh));
                outW = Math.Max(32, (int)Math.Round(rw * scaleDown));
                outH = Math.Max(32, (int)Math.Round(rh * scaleDown));
                break;
            }
            default:
                outW = 1280; outH = 400;
                break;
        }

        using var surface = SKSurface.Create(new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Premul, color))
            ?? throw new InvalidDataException("Could not allocate image surface. Try a smaller output size.");
        var canvas = surface.Canvas;
        canvas.Clear(string.Equals(transform.OutputSize, "original", StringComparison.OrdinalIgnoreCase)
            ? SKColors.Transparent : new SKColor(15, 23, 42));

        using var sourceImage = SKImage.FromBitmap(oriented);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);

        if (string.Equals(transform.OutputSize, "original", StringComparison.OrdinalIgnoreCase))
        {
            var fitScale = Math.Min((double)outW / rw, (double)outH / rh);
            canvas.Save();
            canvas.Translate(outW / 2f, outH / 2f);
            canvas.RotateDegrees(rotation);
            canvas.Scale((float)fitScale);
            using var paint = new SKPaint { IsAntialias = true };
            canvas.DrawImage(sourceImage, -(float)oriented.Width / 2f, -(float)oriented.Height / 2f, sampling, paint);
            canvas.Restore();
        }
        else
        {
            if (fitMode == "contain")
            {
                // Soft blurred backdrop so portrait/narrow photos look natural without harsh borders
                var bgScale = Math.Max((double)outW / rw, (double)outH / rh) * 1.08;
                canvas.Save();
                canvas.Translate(outW / 2f, outH / 2f);
                canvas.RotateDegrees(rotation);
                canvas.Scale((float)bgScale);
                using var blurFilter = SKImageFilter.CreateBlur(22f, 22f);
                using var bgPaint = new SKPaint { IsAntialias = true, ImageFilter = blurFilter };
                canvas.DrawImage(sourceImage, -(float)oriented.Width / 2f, -(float)oriented.Height / 2f, sampling, bgPaint);
                canvas.Restore();
                using var scrim = new SKPaint { Color = new SKColor(15, 23, 42, 72) };
                canvas.DrawRect(0, 0, outW, outH, scrim);
            }

            var baseScale = fitMode == "contain"
                ? Math.Min((double)outW / rw, (double)outH / rh)
                : Math.Max((double)outW / rw, (double)outH / rh);
            var scale = baseScale * zoom;
            var maxX = fitMode == "contain"
                ? Math.Max((rw * scale - outW) / 2.0, outW / 3.0)
                : Math.Max(0.0, (rw * scale - outW) / 2.0);
            var maxY = fitMode == "contain"
                ? Math.Max((rh * scale - outH) / 2.0, outH / 3.0)
                : Math.Max(0.0, (rh * scale - outH) / 2.0);
            var dx = panX * maxX;
            var dy = panY * maxY;

            canvas.Save();
            canvas.Translate((float)(outW / 2.0 + dx), (float)(outH / 2.0 + dy));
            canvas.RotateDegrees(rotation);
            canvas.Scale((float)scale);
            using var paint = new SKPaint { IsAntialias = true };
            canvas.DrawImage(sourceImage, -(float)oriented.Width / 2f, -(float)oriented.Height / 2f, sampling, paint);
            canvas.Restore();
        }

        using var snapshot = surface.Snapshot();
        using var encodedWebp = snapshot.Encode(SKEncodedImageFormat.Webp, 88);
        byte[] outBytes;
        string outMime;
        string outExt;
        if (encodedWebp is not null)
        {
            outBytes = encodedWebp.ToArray();
            outMime = "image/webp";
            outExt = ".webp";
        }
        else
        {
            using var encodedPng = snapshot.Encode(SKEncodedImageFormat.Png, 100)
                ?? throw new InvalidDataException("Could not encode processed banner image.");
            outBytes = encodedPng.ToArray();
            outMime = "image/png";
            outExt = ".png";
        }

        var baseName = Path.GetFileNameWithoutExtension(string.IsNullOrWhiteSpace(fileName) ? "banner" : fileName);
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "banner";
        var finalName = (baseName.Length > 160 ? baseName[..160] : baseName) + outExt;
        return new CarouselImagePayload(outBytes, outMime, finalName);
    }

    private static string? DetectImageContentType(ReadOnlySpan<byte> bytes)
    {
        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (bytes.Length >= 8 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
            bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
            return "image/png";

        // JPEG: FF D8 FF
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return "image/jpeg";

        // WebP: RIFF....WEBP
        if (bytes.Length >= 12 &&
            bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
            bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
            return "image/webp";

        return null;
    }
}
