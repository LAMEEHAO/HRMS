using System.Text;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using SkiaSharp;
using Xunit;

namespace HRMS.Tests;

public sealed class DashboardCarouselTests
{
    [Theory]
    [InlineData("/Dashboard/super-admin/communications/announcements", "/Dashboard/super-admin/communications/announcements")]
    [InlineData("https://example.com/event", "https://example.com/event")]
    [InlineData("//evil.example/phish", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("http://insecure.example", null)]
    [InlineData("", null)]
    public void SanitizeActionUrl_allows_only_safe_relative_or_https_links(string input, string? expected)
    {
        Assert.Equal(expected, DashboardCarouselService.SanitizeActionUrl(input));
    }

    [Fact]
    public void DepartmentIds_roundtrip_normalizes_and_deduplicates()
    {
        var csv = DashboardCarouselService.FormatDepartmentIds([5, 2, 5, -1, 0, 9]);
        Assert.Equal("2,5,9", csv);
        Assert.Equal([2L, 5L, 9L], DashboardCarouselService.ParseDepartmentIds(csv));
        Assert.Null(DashboardCarouselService.FormatDepartmentIds([]));
    }

    [Fact]
    public void SlideStatus_reflects_disabled_scheduled_expired_and_active()
    {
        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        CarouselSlideView Make(bool active, DateTimeOffset start, DateTimeOffset? end) =>
            new(Guid.NewGuid(), "Title", null, null, "brand", null, null, false, null, 0, [], start, end, 0, active, now, null);

        Assert.Equal("Disabled", DashboardCarouselService.SlideStatus(Make(false, now.AddHours(-1), null), now));
        Assert.Equal("Scheduled", DashboardCarouselService.SlideStatus(Make(true, now.AddHours(2), null), now));
        Assert.Equal("Expired", DashboardCarouselService.SlideStatus(Make(true, now.AddDays(-2), now.AddMinutes(-1)), now));
        Assert.Equal("Active", DashboardCarouselService.SlideStatus(Make(true, now.AddHours(-1), null), now));
        Assert.Equal("Active", DashboardCarouselService.SlideStatus(Make(true, now.AddHours(-1), now.AddDays(1)), now));
    }

    [Fact]
    public async Task ReadValidatedImageAsync_accepts_valid_png_and_rejects_spoofed_bytes()
    {
        var validPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 };
        var okFile = new FormFile(new MemoryStream(validPng), 0, validPng.Length, "ImageFile", "team-photo.png");
        var payload = await DashboardCarouselService.ReadValidatedImageAsync(okFile);
        Assert.Equal("image/png", payload.ContentType);
        Assert.Equal("team-photo.png", payload.FileName);

        var fakePng = Encoding.ASCII.GetBytes("<html>not a png</html>");
        var badFile = new FormFile(new MemoryStream(fakePng), 0, fakePng.Length, "ImageFile", "fake.png");
        await Assert.ThrowsAsync<InvalidDataException>(() => DashboardCarouselService.ReadValidatedImageAsync(badFile));
    }

    [Fact]
    public void BuildEmailHtml_escapes_html_and_renders_branded_card_matching_preview()
    {
        var item = new CommunicationItem
        {
            Title = "Town Hall <2026>",
            Message = "Line 1\nLine 2 & <script>alert(1)</script>",
            Category = "Urgent"
        };

        var html = CommunicationsService.BuildEmailHtml(item, "i-Ruma solutions sdn bhd", "https://hrms.example/a/1", "company-logo@hrms", reminder: false);

        Assert.Contains("cid:company-logo@hrms", html);
        Assert.Contains("Town Hall &lt;2026&gt;", html);
        Assert.Contains("Line 1<br />Line 2 &amp; &lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("Urgent", html);
        Assert.Contains("View announcement", html);
        Assert.Contains("https://hrms.example/a/1", html);
        Assert.Contains("Company announcement from i-Ruma solutions sdn bhd via HRMS.", html);
    }

    [Theory]
    [InlineData("important", "banner", "important", "center")]
    [InlineData("s:important:c", "split", "important", "center")]
    [InlineData("photo", "banner", "brand", "center")]
    [InlineData("i:success:c", "caption", "success", "center")]
    [InlineData("p:urgent:b", "banner", "urgent", "bottom")]
    [InlineData(null, "banner", "brand", "center")]
    public void Slide_appearance_roundtrips_and_preserves_legacy_badges(string? stored, string layout, string accent, string focus)
    {
        var decoded = DashboardCarouselService.ReadAppearance(stored);
        Assert.Equal((layout, accent, focus), decoded);
        var encoded = DashboardCarouselService.SaveAppearance(decoded.Layout, decoded.Accent, decoded.Focus);
        Assert.True(encoded.Length <= 16);
        Assert.Equal(decoded, DashboardCarouselService.ReadAppearance(encoded));
    }

    [Fact]
    public void Original_image_keeps_portrait_proportions_and_transparency()
    {
        using var original = new SKBitmap(120, 240);
        original.Erase(SKColors.Transparent);
        original.SetPixel(60, 120, SKColors.Blue);
        using var image = SKImage.FromBitmap(original);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);

        var upload = DashboardCarouselService.ProcessBannerImage(png.ToArray(), "logo.png",
            new CarouselImageTransform(OutputSize: "original"));

        using var saved = SKBitmap.Decode(upload.Content);
        Assert.Equal(120, saved.Width);
        Assert.Equal(240, saved.Height);
        Assert.Equal(0, saved.GetPixel(0, 0).Alpha);
    }

    [Fact]
    public void ProcessBannerImage_crops_selected_region_and_resizes_to_target_output()
    {
        // Create a tall portrait PNG (400 x 800): top half bright red, bottom half bright blue
        using var bmp = new SKBitmap(400, 800);
        using (var canvas = new SKCanvas(bmp))
        {
            using var red = new SKPaint { Color = new SKColor(220, 30, 30) };
            using var blue = new SKPaint { Color = new SKColor(30, 60, 220) };
            canvas.DrawRect(0, 0, 400, 400, red);
            canvas.DrawRect(0, 400, 400, 400, blue);
        }
        using var img = SKImage.FromBitmap(bmp);
        using var png = img.Encode(SKEncodedImageFormat.Png, 100);
        var bytes = png.ToArray();

        // Top selection (PanY = +1) should capture red top region and resize to 1280 x 400
        var topResult = DashboardCarouselService.ProcessBannerImage(bytes, "portrait.png",
            new CarouselImageTransform(PanX: 0, PanY: 1, Zoom: 1, Rotation: 0, FitMode: "cover", OutputSize: "standard"));
        using (var topBmp = SKBitmap.Decode(topResult.Content))
        {
            Assert.Equal(1280, topBmp.Width);
            Assert.Equal(400, topBmp.Height);
            var center = topBmp.GetPixel(640, 200);
            Assert.True(center.Red > 180 && center.Blue < 80, $"Expected red top slice, got R={center.Red} G={center.Green} B={center.Blue}");
        }

        // Bottom selection (PanY = -1) should capture blue bottom region and resize to 960 x 300 (compact)
        var bottomResult = DashboardCarouselService.ProcessBannerImage(bytes, "portrait.png",
            new CarouselImageTransform(PanX: 0, PanY: -1, Zoom: 1, Rotation: 0, FitMode: "cover", OutputSize: "compact"));
        using (var bottomBmp = SKBitmap.Decode(bottomResult.Content))
        {
            Assert.Equal(960, bottomBmp.Width);
            Assert.Equal(300, bottomBmp.Height);
            var center = bottomBmp.GetPixel(480, 150);
            Assert.True(center.Blue > 180 && center.Red < 80, $"Expected blue bottom slice, got R={center.Red} G={center.Green} B={center.Blue}");
        }

        // Fit full photo (contain) at HD 1600 x 500 keeps both top red and bottom blue inside the frame
        var fitResult = DashboardCarouselService.ProcessBannerImage(bytes, "portrait.png",
            new CarouselImageTransform(PanX: 0, PanY: 0, Zoom: 1, Rotation: 0, FitMode: "contain", OutputSize: "hd"));
        using (var fitBmp = SKBitmap.Decode(fitResult.Content))
        {
            Assert.Equal(1600, fitBmp.Width);
            Assert.Equal(500, fitBmp.Height);
            var upper = fitBmp.GetPixel(800, 100);
            var lower = fitBmp.GetPixel(800, 400);
            Assert.True(upper.Red > 180, $"Expected red upper half in contain mode, got R={upper.Red}");
            Assert.True(lower.Blue > 180, $"Expected blue lower half in contain mode, got B={lower.Blue}");
        }
    }
}
