using System.Net;
using System.Text;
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

    public static bool IsDirectVideoUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && DirectVideoRegex.IsMatch(url.Trim());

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
    private const int MinFontSizePx = 10;
    private const int MaxFontSizePx = 36;
    private const char SentinelStart = '\uE001';
    private const char SentinelEnd = '\uE002';
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(150);

    private static readonly Regex BoldItalicRegex = new(
        @"(?<!\*)\*\*\*([^*\r\n]+?)\*\*\*(?!\*)",
        RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex BoldRegex = new(
        @"\*\*((?:(?!\*\*).)+?)\*\*",
        RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex ItalicBeforeBoldRegex = new(
        @"(?<!\*)\*([^*\r\n]+?)\*(?!\*(?!\*))",
        RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex ItalicRegex = new(
        @"(?<!\*)\*([^*\r\n]+?)\*(?!\*)",
        RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex UnderlineRegex = new(
        @"__([^_\r\n]+?)__",
        RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex MarkdownUnderlineRegex = new(
        @"(?<![A-Za-z0-9:/._-])__([^_\r\n]+?)__(?![A-Za-z0-9_])",
        RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex StrikeRegex = new(
        @"~~([^~\r\n]+?)~~",
        RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex SizeTagRegex = new(
        @"\[size:(\d+)\]([^\r\n]*?)\[/size\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex SizeSentinelOpenRegex = new(
        @"\uE001SZ_OPEN:(\d{2})\uE002",
        RegexOptions.Compiled,
        RegexTimeout);

    private static readonly MarkdownPipeline SafePipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UseAutoLinks()
        .Build();

    public static string RenderToHtml(string? markdown, bool allowImages = true)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return string.Empty;

        var sanitized = markdown
            .Replace(SentinelStart.ToString(), string.Empty, StringComparison.Ordinal)
            .Replace(SentinelEnd.ToString(), string.Empty, StringComparison.Ordinal);

        sanitized = MarkdownUnderlineRegex.Replace(
            sanitized,
            $"{SentinelStart}U_OPEN{SentinelEnd}$1{SentinelStart}U_CLOSE{SentinelEnd}");
        sanitized = StrikeRegex.Replace(
            sanitized,
            $"{SentinelStart}S_OPEN{SentinelEnd}$1{SentinelStart}S_CLOSE{SentinelEnd}");
        sanitized = SizeTagRegex.Replace(sanitized, m =>
        {
            if (int.TryParse(m.Groups[1].Value, out var px) && px is >= MinFontSizePx and <= MaxFontSizePx)
            {
                return $"{SentinelStart}SZ_OPEN:{px}{SentinelEnd}{m.Groups[2].Value}{SentinelStart}SZ_CLOSE{SentinelEnd}";
            }
            return m.Groups[2].Value;
        });

        var document = Markdown.Parse(sanitized, SafePipeline);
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

        var html = Markdown.ToHtml(document, SafePipeline);
        html = html
            .Replace($"{SentinelStart}U_OPEN{SentinelEnd}", "<u>", StringComparison.Ordinal)
            .Replace($"{SentinelStart}U_CLOSE{SentinelEnd}", "</u>", StringComparison.Ordinal)
            .Replace($"{SentinelStart}S_OPEN{SentinelEnd}", "<s>", StringComparison.Ordinal)
            .Replace($"{SentinelStart}S_CLOSE{SentinelEnd}", "</s>", StringComparison.Ordinal)
            .Replace($"{SentinelStart}SZ_CLOSE{SentinelEnd}", "</span>", StringComparison.Ordinal);

        html = SizeSentinelOpenRegex.Replace(html, m =>
        {
            if (int.TryParse(m.Groups[1].Value, out var px) && px is >= MinFontSizePx and <= MaxFontSizePx)
            {
                return $"<span class=\"lms-text-size\" style=\"font-size:{px}px\">";
            }
            return "<span>";
        });

        return html;
    }

    /// <summary>
    /// Safely renders LMS rich-text lesson blocks (matching Email Template formatting syntax:
    /// **bold**, *italic*, __underline__, ~~strikethrough~~, [size:10..36]...[/size], and "- " bullet lists)
    /// while HTML-encoding all user input to prevent XSS.
    /// </summary>
    public static string RenderRichTextToHtml(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal)
                        .Replace("\r", "\n", StringComparison.Ordinal)
                        .Split('\n');

        var sb = new StringBuilder();
        var inList = false;

        foreach (var rawLine in lines)
        {
            var isBullet = rawLine.StartsWith("- ", StringComparison.Ordinal);
            if (isBullet && !inList)
            {
                sb.Append("<ul class=\"lms-rt-list\">");
                inList = true;
            }
            else if (!isBullet && inList)
            {
                sb.Append("</ul>");
                inList = false;
            }

            if (isBullet)
            {
                sb.Append("<li>")
                  .Append(FormatInlineRichText(rawLine[2..]))
                  .Append("</li>");
            }
            else
            {
                var lineHtml = FormatInlineRichText(rawLine);
                sb.Append("<div class=\"lms-rt-line\">")
                  .Append(string.IsNullOrEmpty(lineHtml) ? "<br />" : lineHtml)
                  .Append("</div>");
            }
        }

        if (inList)
        {
            sb.Append("</ul>");
        }

        return sb.ToString();
    }

    private static string FormatInlineRichText(string rawLine)
    {
        if (string.IsNullOrEmpty(rawLine)) return string.Empty;

        var encoded = WebUtility.HtmlEncode(rawLine);
        encoded = BoldItalicRegex.Replace(encoded, "<strong><em>$1</em></strong>");
        encoded = ItalicBeforeBoldRegex.Replace(encoded, "<em>$1</em>");
        encoded = BoldRegex.Replace(encoded, "<strong>$1</strong>");
        encoded = ItalicRegex.Replace(encoded, "<em>$1</em>");
        encoded = UnderlineRegex.Replace(encoded, "<u>$1</u>");
        encoded = StrikeRegex.Replace(encoded, "<s>$1</s>");
        encoded = SizeTagRegex.Replace(encoded, m =>
        {
            if (int.TryParse(m.Groups[1].Value, out var px) && px is >= MinFontSizePx and <= MaxFontSizePx)
            {
                return $"<span class=\"lms-text-size\" style=\"font-size:{px}px\">{m.Groups[2].Value}</span>";
            }
            return m.Groups[2].Value;
        });

        return encoded;
    }
}
