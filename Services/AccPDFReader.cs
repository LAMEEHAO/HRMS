using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace HrmsLogin.Services;

public sealed record ExtractedLine(string Description, decimal Quantity, string? Unit, decimal UnitPrice);

public sealed record ExtractedDocument(
    string? Number, DateTime? Date, DateTime? DueDate, IReadOnlyList<ExtractedLine> Lines, bool HasText);

public static class AccPdfReader
{
    private static readonly TimeSpan T = TimeSpan.FromMilliseconds(250);
    private const string DateToken =
        @"(?:\d{1,2}[/\-.]\d{1,2}[/\-.]\d{2,4}|\d{4}-\d{2}-\d{2}|\d{1,2}\s+(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\.?,?\s+\d{4})";
    private static readonly string[] DateFormats =
        { "d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "d/M/yy", "d-M-yy", "yyyy-MM-dd", "d MMM yyyy", "d MMMM yyyy" };

    private static readonly Regex NumberRx = new(
        @"(?:quotation|quote|invoice|inv|bill|purchase\s+order|p\.?o\.?|order|ref(?:erence)?)\s*(?:no\.?|number|num|#)\s*[:#.]?\s*([A-Z0-9][A-Z0-9\-/]{2,30})",
        RegexOptions.IgnoreCase, T);
    private static readonly Regex AnyDateRx = new(DateToken, RegexOptions.IgnoreCase, T);
    private static readonly Regex DueRx = new(
        @"(?:due|valid\s*(?:until|till|to)|expiry|expires)\s*(?:date)?\s*[:.]?\s*(?<d>" + DateToken + ")",
        RegexOptions.IgnoreCase, T);
    private static readonly Regex LineRx = new(
        @"^(?:\d{1,3}[.)]?\s+)?(?<desc>.+?)\s+(?<qty>\d{1,7}(?:\.\d{1,4})?)\s+(?:(?<unit>[A-Za-z]{1,10})\s+)?(?<price>\d{1,3}(?:,\d{3})*(?:\.\d{1,4})?|\d+(?:\.\d{1,4})?)\s+(?<amt>\d{1,3}(?:,\d{3})*\.\d{2}|\d+\.\d{2})$",
        RegexOptions.None, T);
    private static readonly Regex SkipRx = new(
        @"\b(sub\s*total|total|tax|sst|gst|discount|balance|amount\s+due)\b", RegexOptions.IgnoreCase, T);

    public static ExtractedDocument Read(byte[] pdf)
    {
        var sb = new StringBuilder();
        try
        {
            using var doc = PdfDocument.Open(pdf);
            foreach (var page in doc.GetPages())
                sb.AppendLine(ContentOrderTextExtractor.GetText(page));
        }
        catch
        {
            return new(null, null, null, Array.Empty<ExtractedLine>(), false);
        }

        var text = sb.ToString();
        if (text.Trim().Length < 20)
            return new(null, null, null, Array.Empty<ExtractedLine>(), false);

        string? number = null;
        DateTime? date = null, due = null;
        var lines = new List<ExtractedLine>();

        try
        {
            foreach (Match m in NumberRx.Matches(text))
            {
                var v = m.Groups[1].Value;
                if (v.Any(char.IsDigit)) { number = v; break; }
            }

            var dm = DueRx.Match(text);
            if (dm.Success) due = ParseDate(dm.Groups["d"].Value);

            foreach (Match m in AnyDateRx.Matches(text))
            {
                var d = ParseDate(m.Value);
                if (d != null) { date = d; break; }
            }
        }
        catch (RegexMatchTimeoutException) { }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length is < 8 or > 300) continue;

            try
            {
                var m = LineRx.Match(line);
                if (!m.Success) continue;

                var desc = m.Groups["desc"].Value.Trim();
                if (!desc.Any(char.IsLetter) || SkipRx.IsMatch(desc)) continue;

                if (!Dec(m.Groups["qty"].Value, out var qty)
                    || !Dec(m.Groups["price"].Value, out var price)
                    || !Dec(m.Groups["amt"].Value, out var amt)) continue;

                if (qty <= 0 || Math.Abs(qty * price - amt) > 0.05m) continue;

                var unit = m.Groups["unit"].Success ? m.Groups["unit"].Value : null;
                lines.Add(new ExtractedLine(desc, qty, unit, price));
            }
            catch (RegexMatchTimeoutException) { }
        }

        return new(number, date, due, lines, true);
    }

    private static bool Dec(string s, out decimal v) =>
        decimal.TryParse(s.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out v);

    private static DateTime? ParseDate(string s) =>
        DateTime.TryParseExact(s.Replace(",", "").Trim(), DateFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var d) && d.Year is >= 2000 and <= 2100
            ? d.Date : null;
}