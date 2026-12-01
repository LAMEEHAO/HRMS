using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace HrmsLogin.Services;

public sealed record ExtractedLine(
    string Description,
    decimal Quantity,
    string? Unit,
    decimal UnitPrice,
    decimal DiscountPercent = 0m,
    decimal TaxPercent = 0m
);

public sealed record ExtractedDocument(
    string? Number,
    DateTime? Date,
    DateTime? DueDate,
    IReadOnlyList<ExtractedLine> Lines,
    bool HasText
);

public static class AccPdfReader
{
    private static readonly TimeSpan T = TimeSpan.FromMilliseconds(250);
    private const string DateToken =
        @"(?:\d{1,2}[/\-.]\d{1,2}[/\-.]\d{2,4}|\d{4}-\d{2}-\d{2}|\d{1,2}\s+(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\.?,?\s+\d{4})";
    private static readonly string[] DateFormats =
    {
        "d/M/yyyy",
        "d-M-yyyy",
        "d.M.yyyy",
        "d/M/yy",
        "d-M-yy",
        "yyyy-MM-dd",
        "d MMM yyyy",
        "d MMMM yyyy",
    };

    private static readonly Regex LabelledDateRx = new(
        @"(?<!due\s)(?<!valid\s)(?<!expiry\s)(?:quotation\s+date|quote\s+date|invoice\s+date|bill\s+date|order\s+date|date)\s*[:.]?\s*(?<d>"
            + DateToken
            + ")",
        RegexOptions.IgnoreCase,
        T
    );

    private static readonly Regex NumberRx = new(
        @"(?:quotation|quote|invoice|inv|bill|purchase\s+order|p\.?o\.?|order|ref(?:erence)?)\s*(?:no\.?|number|num|#)\s*[:#.]?\s*([A-Z0-9][A-Z0-9\-/]{2,30})",
        RegexOptions.IgnoreCase,
        T
    );
    private static readonly Regex AnyDateRx = new(DateToken, RegexOptions.IgnoreCase, T);
    private static readonly Regex DueRx = new(
        @"(?:due|valid\s*(?:until|till|to)|expiry|expires)\s*(?:date)?\s*[:.]?\s*(?<d>"
            + DateToken
            + ")",
        RegexOptions.IgnoreCase,
        T
    );
    private static readonly Regex NumTokenRx = new(
        @"^(?:RM|MYR|\$)?(?<n>\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?)(?<p>%)?$",
        RegexOptions.IgnoreCase,
        T
    );
    private static readonly Regex RowNoRx = new(@"^\d{1,3}[.)]?$", RegexOptions.None, T);
    private static readonly Regex SkipRx = new(
        @"\b(sub\s*total|total|tax|sst|gst|discount|balance|amount\s+due)\b",
        RegexOptions.IgnoreCase,
        T
    );

    private static readonly HashSet<string> Currency = new(StringComparer.OrdinalIgnoreCase)
    {
        "RM",
        "MYR",
        "$",
    };
    private static readonly HashSet<string> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        "pcs",
        "pc",
        "unit",
        "units",
        "set",
        "sets",
        "box",
        "boxes",
        "nos",
        "no",
        "kg",
        "g",
        "m",
        "mm",
        "cm",
        "l",
        "ltr",
        "hr",
        "hrs",
        "hour",
        "hours",
        "day",
        "days",
        "month",
        "months",
        "lot",
        "pkt",
        "pack",
        "packs",
        "roll",
        "rolls",
        "pair",
        "pairs",
        "ea",
        "each",
        "bag",
        "bags",
        "ctn",
        "carton",
        "bottle",
        "bottles",
        "sheet",
        "sheets",
    };

    public static ExtractedDocument Read(byte[] pdf)
    {
        var wordLines = ExtractWordLines(pdf);
        var flowLines = ExtractFlowLines(pdf);
        var main = wordLines.Count > 0 ? wordLines : flowLines;

        var text = string.Join("\n", main);
        if (text.Trim().Length < 20)
            return new(null, null, null, Array.Empty<ExtractedLine>(), false);

        var items = ParseLines(wordLines);
        if (items.Count == 0)
            items = ParseLines(flowLines);

        string? number = null;
        DateTime? date = null,
            due = null;
        try
        {
            foreach (Match m in NumberRx.Matches(text))
            {
                var v = m.Groups[1].Value;
                if (v.Any(char.IsDigit))
                {
                    number = v;
                    break;
                }
            }

            var dm = DueRx.Match(text);
            if (dm.Success)
                due = ParseDate(dm.Groups["d"].Value);

            // quotation date: a labelled date first, otherwise the first date in the document
            var ld = LabelledDateRx.Match(text);
            if (ld.Success)
                date = ParseDate(ld.Groups["d"].Value);

            if (date == null)
                foreach (Match m in AnyDateRx.Matches(text))
                {
                    var d = ParseDate(m.Value);
                    if (d != null)
                    {
                        date = d;
                        break;
                    }
                }
        }
        catch (RegexMatchTimeoutException) { }
        return new(number, date, due, items, true);
    }

    /// <summary>Shows what the reader sees, with the rows it recognised as items marked [ITEM].</summary>
    public static string DebugText(byte[] pdf)
    {
        var sb = new StringBuilder();

        void Dump(string title, IReadOnlyList<string> lines)
        {
            sb.AppendLine($"===== {title} ({lines.Count} lines) =====");
            foreach (var l in lines)
            {
                var t = l.Trim();
                var parsed = t.Length is >= 8 and <= 300 ? ParseLine(t) : null;
                sb.AppendLine((parsed != null ? "[ITEM] " : "       ") + l);
            }
            sb.AppendLine();
        }

        Dump("Rows rebuilt from word positions", ExtractWordLines(pdf));
        Dump("Text in content order", ExtractFlowLines(pdf));
        return sb.ToString();
    }

    // ---------------------------------------------------------------- text extraction

    // Groups the words of each page into rows by their vertical position, so table cells that are
    // stored one after another in the file end up on the same line again.
    private static List<string> ExtractWordLines(byte[] pdf)
    {
        var result = new List<string>();
        try
        {
            using var doc = PdfDocument.Open(pdf);
            foreach (var page in doc.GetPages())
            {
                var words = page.GetWords().OrderByDescending(w => w.BoundingBox.Bottom).ToList();
                var current = new List<Word>();
                double? y = null;

                void Flush()
                {
                    if (current.Count == 0)
                        return;
                    result.Add(
                        string.Join(
                            " ",
                            current.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)
                        )
                    );
                    current.Clear();
                }

                foreach (var w in words)
                {
                    var tolerance = Math.Max(2.0, (w.BoundingBox.Top - w.BoundingBox.Bottom) * 0.5);
                    if (y == null || Math.Abs(w.BoundingBox.Bottom - y.Value) > tolerance)
                    {
                        Flush();
                        y = w.BoundingBox.Bottom;
                    }
                    current.Add(w);
                }
                Flush();
            }
        }
        catch
        { /* an unreadable file simply gives no lines */
        }
        return result;
    }

    private static List<string> ExtractFlowLines(byte[] pdf)
    {
        var result = new List<string>();
        try
        {
            using var doc = PdfDocument.Open(pdf);
            foreach (var page in doc.GetPages())
                result.AddRange(
                    ContentOrderTextExtractor
                        .GetText(page)
                        .Split('\n')
                        .Select(l => l.Trim())
                        .Where(l => l.Length > 0)
                );
        }
        catch { }
        return result;
    }

    // ---------------------------------------------------------------- item rows

    private static List<ExtractedLine> ParseLines(IEnumerable<string> lines) =>
        lines
            .Select(l => l.Trim())
            .Where(l => l.Length is >= 8 and <= 300)
            .Select(ParseLine)
            .Where(x => x != null)
            .Select(x => x!)
            .ToList();

    private static bool TryNumber(string token, out decimal value, out bool percent)
    {
        value = 0m;
        percent = false;
        try
        {
            var m = NumTokenRx.Match(token);
            if (!m.Success)
                return false;
            percent = m.Groups["p"].Success;
            return decimal.TryParse(
                m.Groups["n"].Value.Replace(",", ""),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out value
            );
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    // Reads numbers from the END of the row: quantity, unit price, and an amount that equals
    // quantity x price (or, when there are percentage columns, any later amount). A unit word
    // may sit among them. Everything before is the description.
    private static ExtractedLine? ParseLine(string raw)
    {
        var tokens = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => !Currency.Contains(t))
            .ToList();
        if (tokens.Count < 4)
            return null;

        var tail = new List<(string Text, decimal Value, bool Pct)>();
        string? unit = null;
        var i = tokens.Count;

        while (i > 0)
        {
            var tok = tokens[i - 1];
            if (TryNumber(tok, out var v, out var pct))
            {
                tail.Insert(0, (tok, v, pct));
                i--;
            }
            else if (unit == null && tail.Count > 0 && Units.Contains(tok))
            {
                unit = tok;
                i--;
            }
            else
                break;
        }

        var head = tokens.Take(i).ToList();
        var nums = tail.Select((t, idx) => (t.Value, t.Pct, Idx: idx)).Where(x => !x.Pct).ToList();
        if (nums.Count < 3)
            return null;
        var hasPct = tail.Any(t => t.Pct);

        for (var s = 0; s <= nums.Count - 3; s++)
        {
            var qty = nums[s].Value;
            var price = nums[s + 1].Value;
            if (qty <= 0m)
                continue;

            var rest = nums.Skip(s + 2).Select(x => x.Value).ToList();
            var amount = rest[^1];
            var extras = rest.Take(rest.Count - 1).ToList();
            var gross = qty * price;
            bool Near(decimal expected) => Math.Abs(expected - amount) <= 0.05m;

            decimal disc = 0m,
                tax = 0m;
            var ok = false;

            if (hasPct)
            {
                var p = tail.Where(t => t.Pct).Select(t => t.Value).ToList();
                disc = p.Count >= 2 ? p[0] : 0m;
                tax =
                    p.Count >= 2 ? p[1]
                    : p.Count == 1 ? p[0]
                    : 0m;
                ok = true;
            }
            else if (extras.Count == 0)
                ok = Near(gross);
            else if (extras.Count == 1)
            {
                if (Near(gross * (1 + extras[0] / 100m)))
                {
                    tax = extras[0];
                    ok = true;
                }
                else if (Near(gross * (1 - extras[0] / 100m)))
                {
                    disc = extras[0];
                    ok = true;
                }
                else
                    ok = Near(gross);
            }
            else
            {
                if (Near(gross * (1 - extras[0] / 100m) * (1 + extras[1] / 100m)))
                {
                    disc = extras[0];
                    tax = extras[1];
                    ok = true;
                }
                else
                    ok = Near(gross);
            }

            if (!ok || disc is < 0m or > 100m || tax is < 0m or > 100m)
                continue;

            // The amount really equals quantity x price (less discount, plus tax).
            var verified = Near(gross * (1 - disc / 100m) * (1 + tax / 100m));

            var descTokens = new List<string>(head);
            descTokens.AddRange(tail.Take(nums[s].Idx).Select(t => t.Text));
            if (descTokens.Count > 1 && RowNoRx.IsMatch(descTokens[0]))
                descTokens.RemoveAt(0);

            var desc = string.Join(" ", descTokens).Trim();
            if (desc.Length == 0 || desc.Length > 500 || SkipRx.IsMatch(desc))
                return null;

            // Without a letter, only accept the row when the arithmetic checks out.
            if (!desc.Any(char.IsLetter) && !verified)
                return null;

            return new ExtractedLine(desc, qty, unit, price, disc, tax);
        }
        return null;
    }

    private static DateTime? ParseDate(string s) =>
        DateTime.TryParseExact(
            s.Replace(",", "").Trim(),
            DateFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var d
        ) && d.Year is >= 2000 and <= 2100
            ? d.Date
            : null;
}
