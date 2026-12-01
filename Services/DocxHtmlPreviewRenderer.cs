using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

/// <summary>
/// Renders uploaded Word (.docx) offer letter templates into a self-contained,
/// script-free A4 HTML preview so HR can inspect templates in-browser without downloading.
/// </summary>
public static class DocxHtmlPreviewRenderer
{
    private const int MaxXmlBytes = 5 * 1024 * 1024;
    private const int MaxTotalMediaBytes = 2 * 1024 * 1024;

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static string RenderHtml(byte[] docxBytes, string fileName)
    {
        var rawFileName = Path.GetFileName((fileName ?? "Template.docx").Replace('\\', '/'));
        var safeFileName = WebUtility.HtmlEncode(rawFileName);
        if (docxBytes == null || docxBytes.Length == 0)
            return WrapDocument(safeFileName, RenderFallbackNotice(rawFileName));

        try
        {
            using var ms = new MemoryStream(docxBytes, writable: false);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);

            var docEntry = zip.GetEntry("word/document.xml");
            if (docEntry == null)
                return WrapDocument(safeFileName, RenderFallbackNotice(rawFileName));

            var docXmlBytes = ReadBoundedEntry(docEntry, MaxXmlBytes);
            if (docXmlBytes == null)
                return WrapDocument(safeFileName, RenderFallbackNotice(rawFileName));

            var doc = ParseXml(docXmlBytes);
            var body = doc.Root?.Element(W + "body");
            if (body == null)
                return WrapDocument(safeFileName, RenderFallbackNotice(rawFileName));

            var mediaByRelId = LoadMediaMap(zip);
            var sb = new StringBuilder(4096);
            var inList = false;

            foreach (var child in body.Elements())
            {
                if (child.Name == W + "p")
                {
                    var isList = child.Element(W + "pPr")?.Element(W + "numPr") != null;
                    if (isList && !inList)
                    {
                        sb.Append("<ul>");
                        inList = true;
                    }
                    else if (!isList && inList)
                    {
                        sb.Append("</ul>");
                        inList = false;
                    }

                    RenderParagraph(child, sb, mediaByRelId, isList);
                }
                else if (child.Name == W + "tbl")
                {
                    if (inList)
                    {
                        sb.Append("</ul>");
                        inList = false;
                    }

                    RenderTable(child, sb, mediaByRelId);
                }
            }

            if (inList)
                sb.Append("</ul>");

            var renderedBody = sb.ToString();
            if (string.IsNullOrWhiteSpace(renderedBody))
                renderedBody = RenderFallbackNotice(rawFileName);

            return WrapDocument(safeFileName, renderedBody);
        }
        catch
        {
            return WrapDocument(safeFileName, RenderFallbackNotice(rawFileName));
        }
    }

    private static XDocument ParseXml(byte[] xmlBytes)
    {
        using var stream = new MemoryStream(xmlBytes, writable: false);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        };
        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader, LoadOptions.None);
    }

    private static byte[]? ReadBoundedEntry(ZipArchiveEntry entry, int maxBytes)
    {
        if (entry.Length > maxBytes)
            return null;

        using var src = entry.Open();
        using var dst = new MemoryStream();
        var buffer = new byte[16384];
        int total = 0;
        int read;
        while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
                return null;
            dst.Write(buffer, 0, read);
        }
        return dst.ToArray();
    }

    private static Dictionary<string, string> LoadMediaMap(ZipArchive zip)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var relsEntry = zip.GetEntry("word/_rels/document.xml.rels");
        if (relsEntry == null)
            return map;

        var relsBytes = ReadBoundedEntry(relsEntry, MaxXmlBytes);
        if (relsBytes == null)
            return map;

        try
        {
            var relsDoc = ParseXml(relsBytes);
            var remainingMediaBudget = MaxTotalMediaBytes;

            foreach (var rel in relsDoc.Descendants(RelNs + "Relationship"))
            {
                var id = (string?)rel.Attribute("Id");
                var target = (string?)rel.Attribute("Target");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(target))
                    continue;

                var normalized = target.Replace('\\', '/').TrimStart('/');
                if (!normalized.StartsWith("word/", StringComparison.OrdinalIgnoreCase))
                    normalized = "word/" + normalized;

                if (!normalized.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase))
                    continue;

                var mediaEntry = zip.GetEntry(normalized);
                if (mediaEntry == null || remainingMediaBudget <= 0)
                    continue;

                var imgBytes = ReadBoundedEntry(mediaEntry, remainingMediaBudget);
                if (imgBytes == null || imgBytes.Length == 0)
                    continue;

                var mime = DetectImageMimeType(imgBytes);
                if (mime == null)
                    continue;

                remainingMediaBudget -= imgBytes.Length;
                map[id] = $"data:{mime};base64,{Convert.ToBase64String(imgBytes)}";
            }
        }
        catch
        {
            // Ignore malformed relationships; text preview still renders cleanly.
        }

        return map;
    }

    private static string? DetectImageMimeType(byte[] bytes)
    {
        if (bytes.Length >= 8 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
            bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
            return "image/png";

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return "image/jpeg";

        if (bytes.Length >= 6 &&
            bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x38 &&
            (bytes[4] == 0x37 || bytes[4] == 0x39) && bytes[5] == 0x61)
            return "image/gif";

        if (bytes.Length >= 12 &&
            bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
            return "image/webp";

        return null;
    }

    private static void RenderParagraph(XElement p, StringBuilder sb, Dictionary<string, string> mediaByRelId, bool isList)
    {
        var pPr = p.Element(W + "pPr");
        var styleId = (string?)pPr?.Element(W + "pStyle")?.Attribute(W + "val");
        var tag = ResolveParagraphTag(styleId, isList);

        var align = (string?)pPr?.Element(W + "jc")?.Attribute(W + "val");
        var alignCss = align switch
        {
            "center" => "text-align:center;",
            "right" => "text-align:right;",
            "both" or "distribute" => "text-align:justify;",
            _ => ""
        };

        var inner = new StringBuilder();
        foreach (var child in p.Elements())
        {
            if (child.Name == W + "r")
                RenderRun(child, inner, mediaByRelId);
            else if (child.Name == W + "hyperlink")
            {
                foreach (var r in child.Elements(W + "r"))
                    RenderRun(r, inner, mediaByRelId);
            }
        }

        if (inner.Length == 0)
        {
            if (isList) return;
            sb.Append($"<p class=\"blank-line\"{BuildStyleAttr(alignCss)}>&nbsp;</p>");
            return;
        }

        sb.Append($"<{tag}{BuildStyleAttr(alignCss)}>{inner}</{tag}>");
    }

    private static string ResolveParagraphTag(string? styleId, bool isList)
    {
        if (isList) return "li";
        if (string.IsNullOrWhiteSpace(styleId)) return "p";
        if (styleId.Equals("Title", StringComparison.OrdinalIgnoreCase) ||
            styleId.Equals("Heading1", StringComparison.OrdinalIgnoreCase))
            return "h1";
        if (styleId.Equals("Heading2", StringComparison.OrdinalIgnoreCase)) return "h2";
        if (styleId.Equals("Heading3", StringComparison.OrdinalIgnoreCase)) return "h3";
        if (styleId.Equals("Heading4", StringComparison.OrdinalIgnoreCase) ||
            styleId.Equals("Heading5", StringComparison.OrdinalIgnoreCase) ||
            styleId.Equals("Heading6", StringComparison.OrdinalIgnoreCase))
            return "h4";
        return "p";
    }

    private static void RenderRun(XElement run, StringBuilder sb, Dictionary<string, string> mediaByRelId)
    {
        var rPr = run.Element(W + "rPr");
        var styles = new StringBuilder();

        if (IsOn(rPr?.Element(W + "b")))
            styles.Append("font-weight:700;");
        if (IsOn(rPr?.Element(W + "i")))
            styles.Append("font-style:italic;");

        var uVal = (string?)rPr?.Element(W + "u")?.Attribute(W + "val");
        if (rPr?.Element(W + "u") != null && !string.Equals(uVal, "none", StringComparison.OrdinalIgnoreCase))
            styles.Append("text-decoration:underline;");

        var color = (string?)rPr?.Element(W + "color")?.Attribute(W + "val");
        if (IsSafeHexColor(color))
            styles.Append($"color:#{color};");

        var szStr = (string?)rPr?.Element(W + "sz")?.Attribute(W + "val");
        if (int.TryParse(szStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var halfPts) && halfPts > 0)
        {
            var pt = Math.Clamp(halfPts / 2.0, 8.0, 36.0);
            styles.Append(string.Create(CultureInfo.InvariantCulture, $"font-size:{pt:0.#}pt;"));
        }

        var content = new StringBuilder();
        foreach (var node in run.Elements())
        {
            if (node.Name == W + "t" || node.Name == W + "delText")
            {
                content.Append(WebUtility.HtmlEncode(node.Value));
            }
            else if (node.Name == W + "br")
            {
                content.Append("<br/>");
            }
            else if (node.Name == W + "tab")
            {
                content.Append("&emsp;");
            }
            else if (node.Name == W + "drawing" || node.Name == W + "pict")
            {
                foreach (var blip in node.Descendants(A + "blip"))
                {
                    var relId = (string?)blip.Attribute(R + "embed");
                    if (!string.IsNullOrWhiteSpace(relId) && mediaByRelId.TryGetValue(relId, out var dataUri))
                        content.Append($"<img src=\"{dataUri}\" alt=\"Embedded graphic\" class=\"doc-img\" />");
                }
            }
        }

        if (content.Length == 0)
            return;

        if (styles.Length > 0)
            sb.Append($"<span style=\"{styles}\">{content}</span>");
        else
            sb.Append(content);
    }

    private static void RenderTable(XElement tbl, StringBuilder sb, Dictionary<string, string> mediaByRelId)
    {
        sb.Append("<table class=\"doc-table\">");
        foreach (var tr in tbl.Elements(W + "tr"))
        {
            sb.Append("<tr>");
            foreach (var tc in tr.Elements(W + "tc"))
            {
                var tcPr = tc.Element(W + "tcPr");
                var spanStr = (string?)tcPr?.Element(W + "gridSpan")?.Attribute(W + "val");
                var colspanAttr = int.TryParse(spanStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var span) && span > 1
                    ? $" colspan=\"{Math.Min(span, 20)}\""
                    : "";

                sb.Append($"<td{colspanAttr}>");
                foreach (var child in tc.Elements())
                {
                    if (child.Name == W + "p")
                        RenderParagraph(child, sb, mediaByRelId, isList: false);
                    else if (child.Name == W + "tbl")
                        RenderTable(child, sb, mediaByRelId);
                }
                sb.Append("</td>");
            }
            sb.Append("</tr>");
        }
        sb.Append("</table>");
    }

    private static bool IsOn(XElement? el)
    {
        if (el == null) return false;
        var val = (string?)el.Attribute(W + "val");
        return !string.Equals(val, "0", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSafeHexColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length != 6) return false;
        foreach (var c in hex)
        {
            var isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!isHex) return false;
        }
        return true;
    }

    private static string BuildStyleAttr(string css) =>
        string.IsNullOrEmpty(css) ? "" : $" style=\"{css}\"";

    private static string RenderFallbackNotice(string rawFileName) =>
        $"<div class=\"fallback\"><strong>{WebUtility.HtmlEncode(Loc.T("Preview unavailable for {0}", rawFileName))}</strong><p>{WebUtility.HtmlEncode(Loc.T("This Word document did not contain previewable text or uses an unsupported format. Please use the Download button to inspect it in Microsoft Word."))}</p></div>";

    private static string WrapDocument(string safeFileName, string bodyHtml)
    {
        var bannerTitle = WebUtility.HtmlEncode(Loc.T("Word (.docx) Preview:"));
        var bannerNote = WebUtility.HtmlEncode(Loc.T("Download this template to edit in Microsoft Word with full native formatting."));
        return $$"""
<!doctype html>
<html lang="en">
<head>
    <meta charset="utf-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1" />
    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'" />
    <title>{{safeFileName}} - Preview</title>
    <style>
        * { box-sizing: border-box; }
        body {
            margin: 0;
            padding: 0 16px 32px;
            background: #eef2f7;
            color: #1e293b;
            font-family: "Segoe UI", Calibri, Arial, sans-serif;
            font-size: 10.5pt;
            line-height: 1.5;
        }
        .preview-banner {
            position: sticky;
            top: 0;
            z-index: 10;
            margin: 0 -16px 20px;
            padding: 10px 20px;
            background: #f8fafc;
            border-bottom: 1px solid #cbd5e1;
            color: #475569;
            font-size: 12.5px;
            display: flex;
            justify-content: space-between;
            align-items: center;
            gap: 12px;
            flex-wrap: wrap;
        }
        .preview-banner strong { color: #0f172a; }
        .sheet {
            max-width: 794px;
            min-height: 980px;
            margin: 0 auto;
            padding: 48px 56px;
            background: #ffffff;
            border: 1px solid #cbd5e1;
            box-shadow: 0 6px 24px rgba(15, 23, 42, 0.08);
            overflow-wrap: anywhere;
        }
        h1 { font-size: 16pt; margin: 0 0 10px; color: #0f172a; }
        h2 { font-size: 13.5pt; margin: 14px 0 8px; color: #0f172a; }
        h3, h4 { font-size: 11.5pt; margin: 12px 0 6px; color: #1e293b; }
        p { margin: 0 0 8px; }
        p.blank-line { margin: 0 0 4px; line-height: 0.9; }
        ul { margin: 4px 0 10px 22px; padding: 0; }
        li { margin: 2px 0; }
        .doc-table {
            width: 100%;
            border-collapse: collapse;
            margin: 12px 0;
            font-size: 10pt;
        }
        .doc-table td {
            border: 1px solid #cbd5e1;
            padding: 6px 8px;
            vertical-align: top;
        }
        .doc-table td p:last-child { margin-bottom: 0; }
        .doc-img {
            max-width: 100%;
            height: auto;
            vertical-align: middle;
        }
        .fallback {
            padding: 28px;
            border: 1px dashed #94a3b8;
            border-radius: 8px;
            background: #f8fafc;
            text-align: center;
            color: #475569;
        }
        @media (max-width: 640px) {
            .sheet { padding: 24px 20px; }
        }
    </style>
</head>
<body>
    <div class="preview-banner">
        <span><strong>{{bannerTitle}}</strong> {{safeFileName}}</span>
        <span>{{bannerNote}}</span>
    </div>
    <main class="sheet">
        {{bodyHtml}}
    </main>
</body>
</html>
""";
    }
}
