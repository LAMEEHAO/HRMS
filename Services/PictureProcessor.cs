using SkiaSharp;

namespace HrmsLogin.Services;

public sealed class PictureRuleException(string message) : Exception(message);
public sealed class PictureBusyException : Exception { }
public sealed record PictureCrop(int Rotation = 0, double Zoom = 1, double PanX = 0, double PanY = 0, bool Fit = false, bool Wide = false);
public sealed record ProcessedPicture(byte[] Bytes, int Width, int Height);

/// <summary>Bounded decode + server-side crop + PNG re-encode. Client previews are never trusted as validation.</summary>
public static class PictureProcessor
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public const int MaxPixels = 16_000_000;
    private static readonly SemaphoreSlim Slots = new(2, 2);
    public static async Task<ProcessedPicture> ProcessAsync(IFormFile file, PictureCrop crop, bool company, CancellationToken ct)
    {
        if (!await Slots.WaitAsync(0, ct)) throw new PictureBusyException();
        try
        {
            if (file.Length is <= 0 or > MaxBytes) throw new PictureRuleException("Choose an image up to 5 MB.");
            if (crop.Rotation is not (0 or 90 or 180 or 270) || !double.IsFinite(crop.Zoom) || crop.Zoom is < 1 or > 4
                || !double.IsFinite(crop.PanX) || !double.IsFinite(crop.PanY) || Math.Abs(crop.PanX) > 1 || Math.Abs(crop.PanY) > 1
                || (!company && (crop.Fit || crop.Wide))) throw new PictureRuleException("Reset the crop and try again.");
            await using var stream = file.OpenReadStream(); using var memory = new MemoryStream();
            var buffer = new byte[81920]; int count;
            while ((count = await stream.ReadAsync(buffer, ct)) > 0) { if (memory.Length + count > MaxBytes) throw new PictureRuleException("Choose an image up to 5 MB."); await memory.WriteAsync(buffer.AsMemory(0, count), ct); }
            using var data = SKData.CreateCopy(memory.ToArray()); using var codec = SKCodec.Create(data);
            if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp)
                || codec.FrameCount > 1) throw new PictureRuleException("Use a non-animated JPG, PNG or WebP image.");
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            var valid = codec.EncodedFormat switch { SKEncodedImageFormat.Jpeg => ext is ".jpg" or ".jpeg", SKEncodedImageFormat.Png => ext == ".png", _ => ext == ".webp" };
            if (!valid) throw new PictureRuleException("The file extension does not match the image contents.");
            var info = codec.Info;
            if (info.Width < 32 || info.Height < 32 || info.Width > 8000 || info.Height > 8000 || (long)info.Width * info.Height > MaxPixels)
                throw new PictureRuleException("Choose an image at least 32 pixels on each side, up to 8,000 pixels per side and 16 megapixels.");
            ct.ThrowIfCancellationRequested();
            using var color = SKColorSpace.CreateSrgb();
            using var source = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, color));
            if (codec.GetPixels(source.Info, source.GetPixels()) != SKCodecResult.Success) throw new PictureRuleException("The image is incomplete or cannot be decoded.");
            // Normalize all eight EXIF orientations before applying the user's quarter-turn rotation.
            var origin = (int)codec.EncodedOrigin; var swapped = origin >= 5;
            using var oriented = new SKBitmap(new SKImageInfo(swapped ? info.Height : info.Width, swapped ? info.Width : info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, color));
            using (var canvas = new SKCanvas(oriented))
            {
                var w = info.Width; var h = info.Height;
                var matrix = origin switch
                {
                    2 => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1), 3 => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
                    4 => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1), 5 => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
                    6 => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1), 7 => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
                    8 => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1), _ => SKMatrix.Identity
                };
                canvas.Clear(SKColors.Transparent); canvas.SetMatrix(matrix);
                using var rawImage = SKImage.FromBitmap(source); canvas.DrawImage(rawImage, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
            }
            var width = company ? (crop.Wide ? 1024 : 768) : 512; var height = company ? (crop.Wide ? 512 : 768) : 512;
            var rw = crop.Rotation is 90 or 270 ? oriented.Height : oriented.Width; var rh = crop.Rotation is 90 or 270 ? oriented.Width : oriented.Height;
            var scale = (company && crop.Fit ? Math.Min((double)width / rw, (double)height / rh) : Math.Max((double)width / rw, (double)height / rh)) * crop.Zoom;
            var dx = crop.PanX * Math.Max((rw * scale - width) / 2, width / 4d); var dy = crop.PanY * Math.Max((rh * scale - height) / 2, height / 4d);
            using var output = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul, color));
            if (output == null) throw new PictureRuleException("The image could not be processed. Try a smaller image.");
            output.Canvas.Clear(SKColors.Transparent); output.Canvas.Translate((float)(width / 2d + dx), (float)(height / 2d + dy)); output.Canvas.RotateDegrees(crop.Rotation); output.Canvas.Scale((float)scale);
            using var sourceImage = SKImage.FromBitmap(oriented); using var paint = new SKPaint { IsAntialias = true };
            output.Canvas.DrawImage(sourceImage, -(float)oriented.Width / 2, -(float)oriented.Height / 2, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
            using var result = output.Snapshot(); using var encoded = result.Encode(SKEncodedImageFormat.Png, 100);
            var bytes = encoded?.ToArray() ?? throw new PictureRuleException("Could not save the processed image.");
            if (bytes.Length > 2 * 1024 * 1024) throw new PictureRuleException("The processed image is too large. Choose a simpler or smaller image.");
            return new(bytes, width, height);
        }
        catch (PictureRuleException) { throw; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or OverflowException) { throw new PictureRuleException("The image could not be processed. Try another JPG, PNG or WebP."); }
        finally { Slots.Release(); }
    }
}
