using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using SkiaSharp;
using Xunit;

namespace HRMS.Tests;

internal static class PictureFixture
{
    public static byte[] Bytes(int width = 200, int height = 100, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height)); surface.Canvas.Clear(SKColors.Blue);
        using var paint = new SKPaint { Color = SKColors.Red }; surface.Canvas.DrawRect(0, 0, width / 2f, height, paint);
        using var image = surface.Snapshot(); using var data = image.Encode(format, 100); return data.ToArray();
    }
    public static IFormFile File(byte[]? bytes = null, string name = "sample.png")
    {
        bytes ??= Bytes(); return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "picture", name) { Headers = new HeaderDictionary(), ContentType = "image/png" };
    }
}

public sealed class PictureProcessorTests
{
    [Theory]
    [InlineData(1, true)]
    [InlineData(-1, false)]
    public async Task Server_crop_uses_bounded_pan_and_produces_metadata_free_square_PNG(double pan, bool red)
    {
        var result = await PictureProcessor.ProcessAsync(PictureFixture.File(), new(PanX: pan), false, default);
        Assert.Equal(512, result.Width); Assert.Equal(512, result.Height);
        using var data = SKData.CreateCopy(result.Bytes); using var codec = SKCodec.Create(data); Assert.Equal(SKEncodedImageFormat.Png, codec.EncodedFormat); Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
        using var bitmap = SKBitmap.Decode(result.Bytes); var color = bitmap.GetPixel(256, 256); Assert.True(red ? color.Red > 240 && color.Blue < 10 : color.Blue > 240 && color.Red < 10);
    }
    [Fact]
    public async Task Square_image_at_default_zoom_supports_horizontal_and_vertical_pan()
    {
        var square = PictureFixture.Bytes(200, 200);
        var centered = await PictureProcessor.ProcessAsync(PictureFixture.File(square), new(), false, default);
        var shifted = await PictureProcessor.ProcessAsync(PictureFixture.File(square), new(PanX: 1, PanY: -1), false, default);
        Assert.NotEqual(centered.Bytes, shifted.Bytes);
        using var bmp = SKBitmap.Decode(shifted.Bytes);
        // PanX=+1 shifts right by 128px (left 128px becomes transparent; center x=256 samples original left red half).
        Assert.Equal(0, bmp.GetPixel(10, 256).Alpha);
        // PanY=-1 shifts up by 128px (bottom 128px becomes transparent).
        Assert.Equal(0, bmp.GetPixel(256, 500).Alpha);
        var sample = bmp.GetPixel(256, 200);
        Assert.True(sample.Red > 240 && sample.Blue < 10);
    }
    [Fact]
    public async Task Fit_preserves_entire_logo_and_transparency_landscape_and_rotation_work()
    {
        var fit = await PictureProcessor.ProcessAsync(PictureFixture.File(PictureFixture.Bytes(100, 200)), new(Fit: true), true, default);
        using var bitmap = SKBitmap.Decode(fit.Bytes); Assert.Equal(768, bitmap.Width); Assert.Equal(0, bitmap.GetPixel(0, 384).Alpha);
        var wide = await PictureProcessor.ProcessAsync(PictureFixture.File(), new(Fit: true, Wide: true), true, default); Assert.Equal(1024, wide.Width); Assert.Equal(512, wide.Height);
        var rotated = await PictureProcessor.ProcessAsync(PictureFixture.File(), new(Rotation: 90), false, default);
        using var rotation = SKBitmap.Decode(rotated.Bytes); Assert.True(rotation.GetPixel(256, 20).Red > 240); Assert.True(rotation.GetPixel(256, 490).Blue > 240);
    }
    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, "photo.jpg")]
    [InlineData(SKEncodedImageFormat.Webp, "photo.webp")]
    public async Task Supported_formats_are_decoded_and_reencoded_as_PNG(SKEncodedImageFormat format, string name)
    {
        var processed = await PictureProcessor.ProcessAsync(PictureFixture.File(PictureFixture.Bytes(format: format), name), new(), false, default);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, processed.Bytes.Take(8));
    }
    [Theory]
    [InlineData("bad.svg", "<svg><script>alert(1)</script></svg>")]
    [InlineData("bad.png", "not an image")]
    public async Task Untrusted_content_is_rejected(string name, string contents) =>
        await Assert.ThrowsAsync<PictureRuleException>(() => PictureProcessor.ProcessAsync(PictureFixture.File(System.Text.Encoding.UTF8.GetBytes(contents), name), new(), false, default));
    [Fact]
    public async Task Oversize_mismatched_extension_small_image_and_unsupported_crop_settings_are_rejected()
    {
        await Assert.ThrowsAsync<PictureRuleException>(() => PictureProcessor.ProcessAsync(PictureFixture.File(new byte[PictureProcessor.MaxBytes + 1]), new(), false, default));
        await Assert.ThrowsAsync<PictureRuleException>(() => PictureProcessor.ProcessAsync(PictureFixture.File(name: "not-jpeg.jpg"), new(), false, default));
        await Assert.ThrowsAsync<PictureRuleException>(() => PictureProcessor.ProcessAsync(PictureFixture.File(PictureFixture.Bytes(20, 20)), new(), false, default));
        foreach (var crop in new[] { new PictureCrop(Zoom: double.NaN), new PictureCrop(Zoom: 5), new PictureCrop(PanX: 2), new PictureCrop(PanY: double.PositiveInfinity), new PictureCrop(Rotation: 45), new PictureCrop(Fit: true), new PictureCrop(Wide: true) })
            await Assert.ThrowsAsync<PictureRuleException>(() => PictureProcessor.ProcessAsync(PictureFixture.File(), crop, false, default));
    }
    [Theory]
    [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public async Task EXIF_orientation_is_normalized_before_crop(int orientation)
    {
        var jpeg = PictureFixture.Bytes(format: SKEncodedImageFormat.Jpeg);
        byte[] exif = [0xff, 0xe1, 0, 34, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0, (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 1, 0, 0x12, 1, 3, 0, 1, 0, 0, 0, (byte)orientation, 0, 0, 0, 0, 0, 0, 0];
        var source = jpeg.Take(2).Concat(exif).Concat(jpeg.Skip(2)).ToArray();
        using var data = SKData.CreateCopy(source); using var codec = SKCodec.Create(data); Assert.Equal(orientation, (int)codec.EncodedOrigin);
        var result = await PictureProcessor.ProcessAsync(PictureFixture.File(source, "photo.jpg"), new(Fit: true), true, default);
        using var output = SKBitmap.Decode(result.Bytes);
        var expectedTop = orientation is 5 or 6; var expectedBottom = orientation is 7 or 8;
        var redAtLeft = orientation is 4;
        var sample = output.GetPixel(expectedTop || expectedBottom ? 384 : (redAtLeft ? 20 : 740), expectedTop ? 20 : expectedBottom ? 740 : 384);
        // Horizontal orientations 2/3 mirror red to the right; 4 preserves red on the left.
        Assert.True(sample.Red > 220 && sample.Blue < 30);
    }
}
