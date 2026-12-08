using HrmsLogin.Services.Localization;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace HrmsLogin.Services;

public sealed record EmployeeImportRow(int Number, string[] Cells);

/// <summary>Deliberately limited XLSX interchange: plain cells, never formulas or external content.</summary>
public static class EmployeeImportWorkbook
{
    public const int MaxRows = 100;
    public const int MaxBytes = 2 * 1024 * 1024;
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public static readonly string[] Headers = [
        "Full name", "Preferred name", "Branch code", "Position code", "Supervisor employee no",
        "Hire date", "Employment type code", "Status code", "Probation end date", "Confirmation date",
        "Basic monthly salary", "NRIC / IC number", "Passport number", "Date of birth", "Mobile number", "Personal email",
        "Current address", "Permanent address", "Home phone", "Gender code", "Nationality code",
        "Race code", "Religion code", "Marital status code", "EPF number", "SOCSO number",
        "Income tax number", "Tax residency code", "Bank code", "Account holder", "Account number",
        "Login email", "Login group code"
    ];
    public static readonly HashSet<int> RequiredColumns = [0, 2, 3, 5, 6, 7, 10, 13, 14];
    internal static readonly HashSet<int> Dates = [5, 8, 9, 13];
    internal static readonly HashSet<int> TextOnly = [11, 12, 14, 18, 24, 25, 26, 30];
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static IReadOnlyList<EmployeeImportRow> Read(Stream source)
    {
        var sheet = ReadSource(source, strictTemplate: true);
        if (!sheet.Headers.SequenceEqual(Headers)) throw new EmployeeRuleException(Loc.T("The column headings do not match. Download a fresh template and keep every heading unchanged."));
        return EmployeeImportColumnMapping.Apply(sheet, Enumerable.Range(0, Headers.Length).Select(i => (int?)i).ToArray());
    }

    public static EmployeeImportSource ReadSource(Stream source, string? sheetName = null, int headerRow = 1, bool strictTemplate = false)
    {
        try { return ReadCore(source, sheetName, headerRow, strictTemplate); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or ArgumentException or OverflowException or InvalidOperationException)
        { throw new EmployeeRuleException(Loc.T("The workbook is damaged or unsupported. Use a standard .xlsx file with plain cell values.")); }
    }

    private static EmployeeImportSource ReadCore(Stream source, string? sheetName, int headerRow, bool strictTemplate)
    {
        if (headerRow is < 1 or > 100) throw new EmployeeRuleException(Loc.T("Header row must be between 1 and 100."));
        using var buffer = new MemoryStream();
        var chunk = new byte[8192]; int read;
        while ((read = source.Read(chunk)) > 0)
        {
            if (buffer.Length + read > MaxBytes) throw new EmployeeRuleException(Loc.T("Use an .xlsx file smaller than 2 MB."));
            buffer.Write(chunk, 0, read);
        }
        buffer.Position = 0;
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        if (zip.Entries.Count > 150 || zip.Entries.Sum(x => x.Length) > 12 * 1024 * 1024
            || zip.Entries.Any(x => x.Length > 6 * 1024 * 1024)
            || zip.Entries.GroupBy(x => x.FullName, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            throw new EmployeeRuleException(Loc.T("The workbook is too complex. Use the downloaded template with at most 100 employees."));
        XDocument Xml(string path)
        {
            using var stream = (zip.GetEntry(path) ?? throw new InvalidDataException()).Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 6 * 1024 * 1024 });
            return XDocument.Load(reader);
        }
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.Contains("vba", StringComparison.OrdinalIgnoreCase)
                || entry.FullName.Contains("externalLink", StringComparison.OrdinalIgnoreCase)
                || entry.FullName.Contains("embeddings/", StringComparison.OrdinalIgnoreCase))
                throw new EmployeeRuleException(Loc.T("Macros, external links and embedded objects are not supported."));
            if (entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)
                && Xml(entry.FullName).Descendants().Any(x => (string?)x.Attribute("TargetMode") == "External"))
                throw new EmployeeRuleException(Loc.T("Remove external links from the workbook."));
            if (entry.FullName.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase) && entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                && Xml(entry.FullName).Descendants(S + "f").Any())
                throw new EmployeeRuleException(Loc.T("Formulas are not supported. Paste values only before uploading."));
        }
        var workbook = Xml("xl/workbook.xml");
        if (!Xml("[Content_Types].xml").Descendants().Any(x => (string?)x.Attribute("PartName") == "/xl/workbook.xml"
            && (string?)x.Attribute("ContentType") == "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"))
            throw new EmployeeRuleException(Loc.T("Use a standard .xlsx workbook, without macros."));
        var sheets = workbook.Descendants(S + "sheet").ToList();
        if (sheets.Count is < 1 or > 10) throw new EmployeeRuleException(Loc.T("Use a workbook with at most ten worksheets."));
        if (sheets.Any(x => string.IsNullOrWhiteSpace((string?)x.Attribute("name")))
            || sheets.Select(x => (string?)x.Attribute("name")).Distinct(StringComparer.OrdinalIgnoreCase).Count() != sheets.Count)
            throw new EmployeeRuleException(Loc.T("Worksheet names must be present and unique."));
        if (strictTemplate && sheets.Any(x => (string?)x.Attribute("name") is not ("Employees" or "Reference" or "Instructions")))
            throw new EmployeeRuleException(Loc.T("Use only the Employees, Reference and Instructions sheets from the template."));
        var sheet = sheetName is not null && sheetName.Trim().Length > 0
            ? sheets.SingleOrDefault(x => string.Equals((string?)x.Attribute("name"), sheetName.Trim(), StringComparison.OrdinalIgnoreCase))
            : sheets.FirstOrDefault(x => (string?)x.Attribute("name") == "Employees") ?? sheets.First();
        if (sheet == null) throw new EmployeeRuleException(Loc.T("The worksheet name was not found. Enter its tab name exactly as shown in Excel."));
        var relation = Xml("xl/_rels/workbook.xml.rels").Descendants().Single(x => (string?)x.Attribute("Id") == (string?)sheet.Attribute(R + "id"));
        var target = ((string?)relation.Attribute("Target") ?? "").TrimStart('/');
        if (!target.StartsWith("xl/", StringComparison.Ordinal)) target = "xl/" + target;
        if (!target.StartsWith("xl/worksheets/", StringComparison.Ordinal) || target.Contains("..") || target.Contains('\\')) throw new InvalidDataException();
        var shared = zip.GetEntry("xl/sharedStrings.xml") is null ? [] : Xml("xl/sharedStrings.xml").Descendants(S + "si").Select(x => string.Concat(x.Descendants(S + "t").Select(t => t.Value))).ToArray();
        var data = Xml(target);
        if (!strictTemplate && (string?)sheet.Attribute("name") == EmployeeCandidateForm.SheetName)
            return EmployeeCandidateForm.Read(data, shared, (string?)workbook.Root?.Element(S + "workbookPr")?.Attribute("date1904") is "1" or "true");
        if (data.Descendants(S + "mergeCell").Any()) throw new EmployeeRuleException(Loc.T("Remove merged cells from the Employees sheet."));
        var date1904 = (string?)workbook.Root?.Element(S + "workbookPr")?.Attribute("date1904") is "1" or "true";
        var result = new List<EmployeeImportSourceRow>();
        string[]? headers = null;
        var width = strictTemplate ? Headers.Length : 64;
        var seenRows = new HashSet<int>(); var headerFound = false;
        foreach (var row in data.Descendants(S + "row"))
        {
            if (!int.TryParse((string?)row.Attribute("r"), out var number) || number < 1 || number > 10000 || !seenRows.Add(number)) throw new InvalidDataException();
            var cells = new string[width]; Array.Fill(cells, "");
            var types = new string?[width];
            var seenCols = new HashSet<int>();
            foreach (var cell in row.Elements(S + "c"))
            {
                var address = (string?)cell.Attribute("r") ?? "";
                var letters = string.Concat(address.TakeWhile(c => c is >= 'A' and <= 'Z'));
                var col = letters.Aggregate(0, (v, c) => checked(v * 26 + c - 'A' + 1)) - 1;
                if (letters.Length == 0 || address[letters.Length..] != number.ToString(CultureInfo.InvariantCulture) || !seenCols.Add(col)) throw new InvalidDataException();
                var type = (string?)cell.Attribute("t");
                var value = type == "inlineStr" ? string.Concat(cell.Descendants(S + "t").Select(x => x.Value)) : cell.Element(S + "v")?.Value ?? "";
                if (type == "s") value = int.TryParse(value, out var i) && i >= 0 && i < shared.Length ? shared[i] : throw new InvalidDataException();
                if (value.Length > 1000) throw new EmployeeRuleException(Loc.T("Row {0} contains a cell longer than 1,000 characters.", number));
                if (col >= width)
                { if (!string.IsNullOrWhiteSpace(value)) throw new EmployeeRuleException(Loc.T("Unexpected columns. Keep the template headings unchanged.")); else continue; }
                if (value.Length > 0 && number > headerRow && type is not (null or "n" or "s" or "inlineStr" or "d"))
                    throw new EmployeeRuleException(Loc.T("Row {0}: use plain text, numbers and dates only.", number));
                types[col] = type;
                cells[col] = value.Trim();
            }
            if (number < headerRow) continue;
            if (number == headerRow)
            {
                headers = strictTemplate ? cells : cells.Take(Array.FindLastIndex(cells, x => x.Length > 0) + 1).ToArray();
                if (headers.Length == 0) throw new EmployeeRuleException(Loc.T("The selected header row is blank."));
                headerFound = true; continue;
            }
            if (cells.All(string.IsNullOrWhiteSpace)) continue;
            result.Add(new(number, cells, types));
            if (result.Count > MaxRows) throw new EmployeeRuleException(Loc.T("Import at most 100 employees at a time."));
        }
        if (!headerFound || result.Count == 0) throw new EmployeeRuleException(Loc.T("Add at least one employee below the selected header row."));
        if (result.Any(row => row.Cells.Skip(headers!.Length).Any(x => x.Length > 0)))
            throw new EmployeeRuleException(Loc.T("Some data columns have no header. Add headings before uploading."));
        return new((string)sheet.Attribute("name")!, headers!, result.OrderBy(x => x.Number).ToList(), date1904);
    }

    public static byte[] Write(IEnumerable<string[]> referenceRows, IEnumerable<EmployeeImportRow>? employees = null)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
        {
            void Part(string path, XDocument document)
            { using var stream = zip.CreateEntry(path).Open(); document.Save(stream); }
            XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
            XNamespace c = "http://schemas.openxmlformats.org/package/2006/content-types";
            var names = new[] { "Employees", "Reference", "Instructions" };
            Part("[Content_Types].xml", new(new XElement(c + "Types",
                new XElement(c + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(c + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                new XElement(c + "Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                new XElement(c + "Override", new XAttribute("PartName", "/xl/styles.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml")),
                names.Select((_, i) => new XElement(c + "Override", new XAttribute("PartName", $"/xl/worksheets/sheet{i + 1}.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"))))));
            Part("_rels/.rels", new(new XElement(p + "Relationships", new XElement(p + "Relationship", new XAttribute("Id", "rId1"), new XAttribute("Type", R.NamespaceName + "/officeDocument"), new XAttribute("Target", "xl/workbook.xml")))));
            Part("xl/workbook.xml", new(new XElement(S + "workbook", new XAttribute(XNamespace.Xmlns + "r", R), new XElement(S + "sheets", names.Select((name, i) => new XElement(S + "sheet", new XAttribute("name", name), new XAttribute("sheetId", i + 1), new XAttribute(R + "id", "rId" + (i + 1))))))));
            Part("xl/_rels/workbook.xml.rels", new(new XElement(p + "Relationships", names.Select((_, i) => new XElement(p + "Relationship", new XAttribute("Id", "rId" + (i + 1)), new XAttribute("Type", R.NamespaceName + "/worksheet"), new XAttribute("Target", $"worksheets/sheet{i + 1}.xml"))), new XElement(p + "Relationship", new XAttribute("Id", "styles"), new XAttribute("Type", R.NamespaceName + "/styles"), new XAttribute("Target", "styles.xml")))));
            Part("xl/styles.xml", XDocument.Parse($"""
                <styleSheet xmlns="{S}"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><color rgb="FFFFFFFF"/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF4652DE"/><bgColor indexed="64"/></patternFill></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="3"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="49" fontId="1" fillId="2" borderId="0" xfId="0" applyNumberFormat="1" applyFill="1" applyFont="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>
                """));
            var instructions = new[] {
                new[] { "Employee import — new records only", "Instructions" },
                new[] { "Required columns", string.Join(", ", RequiredColumns.Order().Select(i => Headers[i])) + ", plus NRIC / IC number or Passport number" },
                new[] { "Dates", "Use YYYY-MM-DD. Probation needs a probation end date; Confirmed needs a confirmation date." },
                new[] { "Codes", "Use the active company's codes on Reference. Department and grade follow the position. Employee numbers are generated." },
                new[] { "Identity, phone, bank and statutory numbers", "Keep as Text. Do not use formulas, macros, external links or merged cells." },
                new[] { "Login (optional)", "Leave both Login columns blank for employee records only; otherwise provide the person's real email and a grantable group code. Never include passwords." },
                new[] { "Salary", "Monthly basic salary must be greater than zero, with up to two decimal places. No currency symbols or thousands separators." },
                new[] { "Limits and review", "Up to 100 employees, 2 MB. Upload only saves an encrypted preview for one hour. All rows must pass validation before you confirm." },
                new[] { "Related records", "Add documents, emergency contacts, dependants, education and employment history from each employee's profile after importing." }
            };
            var employeeRows = new List<EmployeeImportRow> { new(1, Headers) };
            employeeRows.AddRange(employees ?? [new(2, new string[Headers.Length])]);
            Sheet(1, employeeRows, Headers.Length);
            Sheet(2, referenceRows.Select((r, i) => new EmployeeImportRow(i + 1, r)), 3);
            Sheet(3, instructions.Select((r, i) => new EmployeeImportRow(i + 1, r)), 2);
            void Sheet(int index, IEnumerable<EmployeeImportRow> rows, int cols)
            {
                Part($"xl/worksheets/sheet{index}.xml", new(new XElement(S + "worksheet",
                    new XElement(S + "sheetViews", new XElement(S + "sheetView", new XAttribute("workbookViewId", "0"), new XElement(S + "pane", new XAttribute("ySplit", "1"), new XAttribute("topLeftCell", "A2"), new XAttribute("activePane", "bottomLeft"), new XAttribute("state", "frozen")))),
                    new XElement(S + "cols", Enumerable.Range(0, cols).Select(i => new XElement(S + "col", new XAttribute("min", i + 1), new XAttribute("max", i + 1), new XAttribute("width", index == 3 ? i == 0 ? 40 : 110 : 25), new XAttribute("customWidth", "1"), new XAttribute("style", "1")))),
                    new XElement(S + "sheetData", rows.Select(row => new XElement(S + "row", new XAttribute("r", row.Number), row.Cells.Select((value, col) => new XElement(S + "c", new XAttribute("r", Column(col) + row.Number), new XAttribute("t", "inlineStr"), new XAttribute("s", row.Number == 1 ? "2" : "1"), new XElement(S + "is", new XElement(S + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value ?? ""))))))))));
            }
        }
        return memory.ToArray();
    }
    private static string Column(int n) => n < 26 ? ((char)('A' + n)).ToString() : ((char)('A' + n / 26 - 1)).ToString() + (char)('A' + n % 26);
}
