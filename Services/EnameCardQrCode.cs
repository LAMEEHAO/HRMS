using Net.Codecrete.QrCodeGenerator;
using SkiaSharp;

namespace HrmsLogin.Services;

/// <summary>
/// Renders compact, offline PNG QR codes for digital business cards using a local QR encoder and SkiaSharp.
/// </summary>
public static class EnameCardQrCode
{
    public static string? BuildPngDataUrl(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
            return null;

        QrCode qr;
        try
        {
            qr = QrCode.EncodeText(payload, QrCode.Ecc.Low);
        }
        catch (DataTooLongException)
        {
            return null;
        }

        const int quietZone = 2;
        var totalModules = qr.Size + quietZone * 2;
        var scale = Math.Max(6, 336 / totalModules);
        var pixelSize = totalModules * scale;

        using var bitmap = new SKBitmap(pixelSize, pixelSize, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);

        using var paint = new SKPaint
        {
            Color = new SKColor(15, 23, 42),
            IsAntialias = false,
            Style = SKPaintStyle.Fill
        };

        for (var y = 0; y < qr.Size; y++)
        {
            for (var x = 0; x < qr.Size; x++)
            {
                if (!qr.GetModule(x, y))
                    continue;

                var px = (x + quietZone) * scale;
                var py = (y + quietZone) * scale;
                canvas.DrawRect(px, py, scale, scale, paint);
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png is null ? null : "data:image/png;base64," + Convert.ToBase64String(png.ToArray());
    }
}
