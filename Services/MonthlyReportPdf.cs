using System.Globalization;
using System.Text;
using HQHRMS.Models;

namespace HQHRMS.Services;

/// <summary>Creates a polished, dependency-free PDF using the data visible on the Corporate KPI dashboard.</summary>
public static class MonthlyReportPdf
{
    public static byte[] Create(
        IEnumerable<Pages.Kpi.IndexModel.Card> cards,
        IEnumerable<Pages.Kpi.IndexModel.SiteRow> sites,
        IEnumerable<CorporateKpi> register,
        IEnumerable<(string Icon, string Title, string Text)> insights)
    {
        var generatedOn = DateTime.UtcNow;
        var report = new ReportLayout(generatedOn);
        var cardList = cards.ToList();
        var siteList = sites.ToList();
        var kpis = register.ToList();
        var insightList = insights.ToList();

        report.AddTitle("Monthly KPI performance report", "A current, print-ready view of the Corporate KPI dashboard.");

        report.AddSection("Dashboard summary", "Current values and targets shown on the dashboard at the time of export.");
        if (cardList.Count == 0)
            report.AddEmptyState("No corporate KPI data is currently displayed.");
        else
            report.AddSummaryCards(cardList);

        report.AddSection("Site performance ranking", "Latest calculated operational score for each site.");
        if (siteList.Count == 0)
            report.AddEmptyState("No site operational data is currently displayed.");
        else
            report.AddTable(
                ["Rank", "Site", "Performance score"],
                [58f, 430f, 280f],
                siteList.Select(site => new[] { $"#{site.Rank}", site.Name, $"{site.Score:0}%" }));

        report.AddSection("Corporate KPI register", "Only KPI records currently displayed in the register are included.");
        if (kpis.Count == 0)
        {
            report.AddEmptyState("No corporate KPI records are currently displayed.");
        }
        else
        {
            report.AddTable(
                ["KPI", "Category", "Current", "Target", "Period", "Owner", "Status"],
                [210f, 88f, 76f, 76f, 74f, 145f, 79f],
                kpis.Select(kpi => new[]
                {
                    string.IsNullOrWhiteSpace(kpi.Description) ? kpi.Name : $"{kpi.Name}\n{kpi.Description}",
                    kpi.Category,
                    Pages.Kpi.IndexModel.Format(kpi.CurrentValue, kpi.Unit),
                    Pages.Kpi.IndexModel.Format(kpi.TargetValue, kpi.Unit),
                    kpi.Period ?? "—",
                    kpi.Owner ?? "—",
                    kpi.Status
                }));
        }

        if (insightList.Count > 0)
        {
            report.AddSection("Insights", "Observations generated for the current dashboard view.");
            report.AddTable(["Insight", "Detail"], [190f, 580f], insightList.Select(insight => new[] { insight.Title, insight.Text }));
        }

        return report.Build();
    }

    private sealed class ReportLayout
    {
        private const float PageWidth = 842f;
        private const float PageHeight = 595f;
        private const float Left = 36f;
        private const float Right = 36f;
        private const float HeaderBottom = 525f;
        private const float FooterTop = 42f;
        private const float BodyWidth = PageWidth - Left - Right;
        private readonly DateTime _generatedOn;
        private readonly List<StringBuilder> _pages = [];
        private StringBuilder _page = null!;
        private float _y;
        private int _pageNumber;

        public ReportLayout(DateTime generatedOn)
        {
            _generatedOn = generatedOn;
            NewPage();
        }

        public void AddTitle(string title, string subtitle)
        {
            EnsureSpace(54f);
            Text(Left, _y, title, 19f, true, Navy);
            _y -= 23f;
            Text(Left, _y, subtitle, 9.5f, false, Slate);
            _y -= 25f;
            Line(Left, _y, PageWidth - Right, _y, Mist);
            _y -= 16f;
        }

        public void AddSection(string title, string description)
        {
            EnsureSpace(43f);
            Text(Left, _y, title, 12f, true, Navy);
            _y -= 15f;
            Text(Left, _y, description, 8.5f, false, Slate);
            _y -= 17f;
        }

        public void AddEmptyState(string text)
        {
            EnsureSpace(39f);
            FillRect(Left, _y - 31f, BodyWidth, 31f, PaleBlue);
            Text(Left + 12f, _y - 19f, text, 9f, false, Slate);
            _y -= 43f;
        }

        public void AddSummaryCards(IEnumerable<Pages.Kpi.IndexModel.Card> cards)
        {
            var items = cards.ToList();
            for (var index = 0; index < items.Count; index += 2)
            {
                EnsureSpace(65f);
                DrawCard(Left, _y, 377f, items[index]);
                if (index + 1 < items.Count) DrawCard(Left + 393f, _y, 377f, items[index + 1]);
                _y -= 74f;
            }
            _y -= 2f;
        }

        public void AddTable(IEnumerable<string> headers, IReadOnlyList<float> widths, IEnumerable<string[]> rows)
        {
            var columnHeaders = headers.ToArray();
            var rowList = rows.ToList();
            if (columnHeaders.Length != widths.Count || widths.Sum() > BodyWidth + .1f)
                throw new ArgumentException("The report table columns do not fit within the page.");

            var headerDrawn = false;
            for (var rowIndex = 0; rowIndex < rowList.Count; rowIndex++)
            {
                var row = rowList[rowIndex];
                var height = RowHeight(row, widths);
                if (!headerDrawn || _y - 22f - height < FooterTop)
                {
                    if (_y - 22f - height < FooterTop) NewPage();
                    DrawTableHeader(columnHeaders, widths);
                    headerDrawn = true;
                }
                DrawTableRow(row, widths, height, rowIndex % 2 == 1);
            }
            _y -= 15f;
        }

        public byte[] Build() => PdfDocument.Serialize(_pages.Select(page => page.ToString()).ToList());

        private void DrawCard(float x, float top, float width, Pages.Kpi.IndexModel.Card card)
        {
            FillRect(x, top - 58f, width, 58f, White);
            StrokeRect(x, top - 58f, width, 58f, Mist);
            FillRect(x, top - 58f, 4f, 58f, CardAccent(card.Tone));
            var label = Wrap(card.Label, width - 26f, 8.5f).FirstOrDefault() ?? "KPI";
            Text(x + 14f, top - 15f, label, 8.5f, true, Slate);
            Text(x + 14f, top - 35f, card.Value, 15f, true, Navy);
            TextRight(x + width - 14f, top - 35f, card.Delta, 8.5f, false, card.Up ? Green : Red);
        }

        private void DrawTableHeader(IReadOnlyList<string> headers, IReadOnlyList<float> widths)
        {
            EnsureSpace(22f);
            FillRect(Left, _y - 20f, BodyWidth, 20f, Navy);
            var x = Left;
            for (var i = 0; i < headers.Count; i++)
            {
                Text(x + 5f, _y - 13.5f, headers[i], 7.4f, true, White);
                x += widths[i];
            }
            _y -= 20f;
        }

        private void DrawTableRow(IReadOnlyList<string> cells, IReadOnlyList<float> widths, float height, bool shaded)
        {
            if (shaded) FillRect(Left, _y - height, BodyWidth, height, VeryPaleBlue);
            Line(Left, _y - height, PageWidth - Right, _y - height, Mist);
            var x = Left;
            for (var i = 0; i < widths.Count; i++)
            {
                var lines = Wrap(i < cells.Count ? cells[i] : "", widths[i] - 10f, 8f);
                for (var line = 0; line < lines.Count; line++)
                    Text(x + 5f, _y - 13f - (line * 10f), lines[line], 8f, false, Navy);
                x += widths[i];
            }
            _y -= height;
        }

        private float RowHeight(IReadOnlyList<string> cells, IReadOnlyList<float> widths)
        {
            var lines = widths.Select((width, index) => Wrap(index < cells.Count ? cells[index] : "", width - 10f, 8f).Count).DefaultIfEmpty(1).Max();
            return Math.Max(24f, 10f + (lines * 10f));
        }

        private void EnsureSpace(float height)
        {
            if (_y - height < FooterTop) NewPage();
        }

        private void NewPage()
        {
            _page = new StringBuilder();
            _pages.Add(_page);
            _pageNumber++;
            FillRect(0, HeaderBottom, PageWidth, PageHeight - HeaderBottom, Navy);
            FillRect(0, HeaderBottom - 4f, PageWidth, 4f, Indigo);
            Text(Left, 568f, "HQ HRMS SUITE", 10f, true, White);
            Text(Left, 548f, "Monthly KPI report", 17f, true, White);
            TextRight(PageWidth - Right, 566f, $"Generated {_generatedOn.ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture)} UTC", 8f, false, White);
            TextRight(PageWidth - Right, 548f, "Corporate performance management", 8.5f, false, LightBlue);
            Line(Left, 28f, PageWidth - Right, 28f, Mist);
            Text(Left, 17f, "HQ HRMS Suite  |  Internal performance report", 7.5f, false, Slate);
            TextRight(PageWidth - Right, 17f, $"Page {_pageNumber}", 7.5f, false, Slate);
            _y = 502f;
        }

        private void Text(float x, float y, string value, float size, bool bold, Color color)
        {
            _page.Append("BT /").Append(bold ? "F2" : "F1").Append(' ').Append(Number(size)).Append(" Tf ")
                .Append(color.Fill).Append(" rg ").Append(Number(x)).Append(' ').Append(Number(y)).Append(" Td (")
                .Append(PdfDocument.Escape(value)).Append(") Tj ET\n");
        }

        private void TextRight(float right, float y, string value, float size, bool bold, Color color)
            => Text(right - EstimateWidth(value, size), y, value, size, bold, color);

        private void FillRect(float x, float y, float width, float height, Color color)
            => _page.Append(color.Fill).Append(" rg ").Append(Number(x)).Append(' ').Append(Number(y)).Append(' ').Append(Number(width)).Append(' ').Append(Number(height)).Append(" re f\n");

        private void StrokeRect(float x, float y, float width, float height, Color color)
            => _page.Append(color.Stroke).Append(" RG 0.6 w ").Append(Number(x)).Append(' ').Append(Number(y)).Append(' ').Append(Number(width)).Append(' ').Append(Number(height)).Append(" re S\n");

        private void Line(float x1, float y1, float x2, float y2, Color color)
            => _page.Append(color.Stroke).Append(" RG 0.5 w ").Append(Number(x1)).Append(' ').Append(Number(y1)).Append(" m ").Append(Number(x2)).Append(' ').Append(Number(y2)).Append(" l S\n");

        private static List<string> Wrap(string? value, float width, float size)
        {
            var maxCharacters = Math.Max(5, (int)(width / (size * .52f)));
            var lines = new List<string>();
            foreach (var paragraph in (value ?? "—").Replace("\r", "").Split('\n'))
            {
                var words = paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0) { lines.Add("—"); continue; }
                var line = new StringBuilder();
                foreach (var originalWord in words)
                {
                    var word = originalWord;
                    var candidate = line.Length == 0 ? word : $"{line} {word}";
                    if (candidate.Length <= maxCharacters) { line.Clear(); line.Append(candidate); continue; }
                    if (line.Length > 0) lines.Add(line.ToString());
                    line.Clear();
                    while (word.Length > maxCharacters)
                    {
                        lines.Add(word[..(maxCharacters - 1)] + "-");
                        word = word[(maxCharacters - 1)..];
                    }
                    line.Append(word);
                }
                if (line.Length > 0) lines.Add(line.ToString());
            }
            return lines.Count == 0 ? ["—"] : lines;
        }

        private static float EstimateWidth(string value, float size) => PdfDocument.SafeText(value).Length * size * .48f;
        private static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        private static Color CardAccent(string tone) => tone switch { "green" => Green, "amber" => Amber, "blue" => Blue, "violet" => Violet, _ => Indigo };

        private readonly record struct Color(float R, float G, float B)
        {
            public string Fill => $"{Number(R)} {Number(G)} {Number(B)}";
            public string Stroke => Fill;
            private static string Number(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static readonly Color Navy = new(.06f, .11f, .22f);
        private static readonly Color Indigo = new(.31f, .27f, .87f);
        private static readonly Color White = new(1f, 1f, 1f);
        private static readonly Color LightBlue = new(.77f, .84f, 1f);
        private static readonly Color PaleBlue = new(.93f, .96f, 1f);
        private static readonly Color VeryPaleBlue = new(.975f, .985f, 1f);
        private static readonly Color Mist = new(.84f, .87f, .92f);
        private static readonly Color Slate = new(.31f, .36f, .44f);
        private static readonly Color Green = new(.08f, .5f, .24f);
        private static readonly Color Red = new(.75f, .12f, .16f);
        private static readonly Color Amber = new(.78f, .45f, .07f);
        private static readonly Color Blue = new(.11f, .35f, .78f);
        private static readonly Color Violet = new(.43f, .18f, .76f);
    }

    private static class PdfDocument
    {
        public static byte[] Serialize(IReadOnlyList<string> pageStreams)
        {
            var objects = new List<string>
            {
                "<< /Type /Catalog /Pages 2 0 R >>",
                "",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"
            };
            var pageObjectNumbers = new List<int>();
            foreach (var content in pageStreams)
            {
                var pageObject = objects.Count + 1;
                var contentObject = pageObject + 1;
                pageObjectNumbers.Add(pageObject);
                objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 842 595] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentObject} 0 R >>");
                objects.Add($"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}endstream");
            }
            objects[1] = $"<< /Type /Pages /Kids [{string.Join(' ', pageObjectNumbers.Select(number => $"{number} 0 R"))}] /Count {pageObjectNumbers.Count} >>";

            using var stream = new MemoryStream();
            void Write(string value)
            {
                var bytes = Encoding.ASCII.GetBytes(value);
                stream.Write(bytes, 0, bytes.Length);
            }

            Write("%PDF-1.4\n%âãÏÓ\n");
            var offsets = new List<long> { 0 };
            for (var index = 0; index < objects.Count; index++)
            {
                offsets.Add(stream.Position);
                Write($"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
            }
            var xref = stream.Position;
            Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
            foreach (var offset in offsets.Skip(1)) Write($"{offset:0000000000} 00000 n \n");
            Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
            return stream.ToArray();
        }

        public static string Escape(string value) => SafeText(value).Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        public static string SafeText(string value) => new(value.Select(character => character is >= ' ' and <= '~' ? character : character == '—' ? '-' : '?').ToArray());
    }
}
