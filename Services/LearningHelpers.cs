using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace HrmsLogin.Services;

public static class LearningUrlValidator
{
    private static readonly Regex YouTubeRegex = new(
        @"^https://(?:www\.)?(?:youtube\.com/(?:watch\?v=|embed/)|youtu\.be/)([\w-]{6,15})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex VimeoRegex = new(
        @"^https://(?:www\.)?(?:vimeo\.com/|player\.vimeo\.com/video/)(\d{5,15})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DirectVideoRegex = new(
        @"^https://[^\s<>""']+?\.(?:mp4|webm|ogg|mov)(?:\?[^\s<>""']*)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsValidVideoUrl(string? url, out string? embedUrl)
    {
        embedUrl = null;
        if (string.IsNullOrWhiteSpace(url)) return false;

        var trimmed = url.Trim();
        if (!trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var yt = YouTubeRegex.Match(trimmed);
        if (yt.Success)
        {
            embedUrl = $"https://www.youtube.com/embed/{yt.Groups[1].Value}";
            return true;
        }

        var vimeo = VimeoRegex.Match(trimmed);
        if (vimeo.Success)
        {
            embedUrl = $"https://player.vimeo.com/video/{vimeo.Groups[1].Value}";
            return true;
        }

        if (DirectVideoRegex.IsMatch(trimmed))
        {
            embedUrl = trimmed;
            return true;
        }

        return false;
    }

    public static bool IsValidResourceUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true; // optional
        var trimmed = url.Trim();

        if (trimmed.Contains("javascript:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("data:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("vbscript:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("file:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
        }

        // Local upload path support
        if (trimmed.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.Contains('\\') && !trimmed.Contains("..", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    public static string? SanitizeRenderUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();
        return IsValidResourceUrl(trimmed) ? trimmed : null;
    }
}

public static class LearningMarkdownRenderer
{
    private static readonly MarkdownPipeline SafePipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UseAutoLinks()
        .Build();

    public static string RenderToHtml(string? markdown, bool allowImages = true)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return string.Empty;
        var document = Markdown.Parse(markdown, SafePipeline);
        foreach (var link in document.Descendants<LinkInline>())
        {
            if (!allowImages && link.IsImage)
            {
                link.IsImage = false;
                link.GetDynamicUrl = null;
                link.Url = "#";
                continue;
            }
            var url = (link.GetDynamicUrl?.Invoke() ?? link.Url)?.Trim();
            if (string.IsNullOrEmpty(url)) continue;
            var separator = url.IndexOfAny([':', '/', '?', '#']);
            var hasScheme = separator >= 0 && url[separator] == ':';
            if (url.Any(char.IsControl) || (hasScheme
                && !(Uri.TryCreate(url, UriKind.Absolute, out var target)
                    && (target.Scheme is "http" or "https" || !link.IsImage && target.Scheme == "mailto"))))
            {
                link.GetDynamicUrl = null;
                link.Url = "#";
            }
        }
        return Markdown.ToHtml(document, SafePipeline);
    }
}
