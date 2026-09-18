using System.Globalization;
using System.Text;

namespace HQHRMS.Services;

public static class ChartSvg
{
    public static string Sparkline(IReadOnlyList<double> data, string color, int width = 90, int height = 28)
    {
        if (data.Count == 0) return "";
        var min = data.Min();
        var max = data.Max();
        var span = max - min == 0 ? 1 : max - min;
        var pts = data.Select((v, i) =>
        {
            var x = (i / (double)Math.Max(data.Count - 1, 1)) * (width - 4) + 2;
            var y = height - 3 - ((v - min) / span) * (height - 6);
            return $"{F(x)},{F(y)}";
        });
        return $"""<svg width="{width}" height="{height}" viewBox="0 0 {width} {height}" aria-hidden="true"><polyline fill="none" stroke="{color}" stroke-width="2" points="{string.Join(" ", pts)}" stroke-linecap="round" stroke-linejoin="round"/></svg>""";
    }

    public static string LineChart(IReadOnlyList<string> labels, IReadOnlyList<double> values, string color)
    {
        const int w = 520, h = 220;
        var padL = 40; var padR = 16; var padT = 16; var padB = 36;
        var min = values.Min() - 1;
        var max = values.Max() + 1;
        var span = max - min == 0 ? 1 : max - min;
        var innerW = w - padL - padR;
        var innerH = h - padT - padB;
        var pts = values.Select((v, i) =>
        {
            var x = padL + (i / (double)Math.Max(values.Count - 1, 1)) * innerW;
            var y = padT + innerH - ((v - min) / span) * innerH;
            return (x, y, v, label: labels[i]);
        }).ToList();
        var d = string.Join(" ", pts.Select((p, i) => $"{(i == 0 ? "M" : "L")}{F(p.x)},{F(p.y)}"));
        var last = pts[^1]; var first = pts[0];
        var area = $"{d} L{F(last.x)},{padT + innerH} L{F(first.x)},{padT + innerH} Z";
        var sb = new StringBuilder();
        sb.Append($"""<svg width="100%" viewBox="0 0 {w} {h}" role="img" aria-label="Trend"><defs><linearGradient id="lineFill" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stop-color="{color}" stop-opacity="0.22"/><stop offset="100%" stop-color="{color}" stop-opacity="0"/></linearGradient></defs>""");
        foreach (var t in new[] { 0.0, 0.5, 1.0 })
        {
            var y = padT + innerH * (1 - t);
            var val = (min + span * t).ToString("0.0", CultureInfo.InvariantCulture);
            sb.Append($"""<g><line x1="{padL}" x2="{w - padR}" y1="{F(y)}" y2="{F(y)}" stroke="#e2e8f0"/><text x="{padL - 8}" y="{F(y + 4)}" text-anchor="end" font-size="10" fill="#94a3b8">{val}</text></g>""");
        }
        sb.Append($"""<path d="{area}" fill="url(#lineFill)"/><path d="{d}" fill="none" stroke="{color}" stroke-width="2.4"/>""");
        foreach (var p in pts)
        {
            sb.Append($"""<g><circle cx="{F(p.x)}" cy="{F(p.y)}" r="3.4" fill="#fff" stroke="{color}" stroke-width="2"/><text x="{F(p.x)}" y="{h - 12}" text-anchor="middle" font-size="11" fill="#64748b">{p.label}</text></g>""");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    public static string BarChart(IReadOnlyList<string> labels, IReadOnlyList<double> values, string color)
    {
        const int w = 420, h = 220;
        var padL = 28; var padR = 12; var padT = 16; var padB = 36;
        const double max = 110;
        var innerW = w - padL - padR;
        var innerH = h - padT - padB;
        const int gap = 14;
        var barW = (innerW - gap * (values.Count - 1)) / values.Count;
        var sb = new StringBuilder();
        sb.Append($"""<svg width="100%" viewBox="0 0 {w} {h}" role="img" aria-label="KPI score by site">""");
        for (var i = 0; i < values.Count; i++)
        {
            var bh = (values[i] / max) * innerH;
            var x = padL + i * (barW + gap);
            var y = padT + innerH - bh;
            sb.Append($"""<g><rect x="{F(x)}" y="{F(y)}" width="{F(barW)}" height="{F(bh)}" rx="8" fill="{color}" opacity="0.9"/><text x="{F(x + barW / 2)}" y="{F(y - 6)}" text-anchor="middle" font-size="11" font-weight="700" fill="#0f172a">{values[i]:0}</text><text x="{F(x + barW / 2)}" y="{h - 12}" text-anchor="middle" font-size="11" fill="#64748b">{labels[i]}</text></g>""");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    static string F(double n) => n.ToString("0.##", CultureInfo.InvariantCulture);
}
