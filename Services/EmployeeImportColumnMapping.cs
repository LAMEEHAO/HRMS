using HrmsLogin.Services.Localization;
using System.Globalization;

namespace HrmsLogin.Services;

public sealed record EmployeeImportSourceRow(int Number, string[] Cells, string?[] Types);
public sealed record EmployeeImportSource(string SheetName, string[] Headers, List<EmployeeImportSourceRow> Rows, bool Date1904);
public sealed record EmployeeImportPayload(EmployeeImportSource Source, int?[]? Mapping = null, bool CandidateForm = false, string[]? HrValues = null);

public static class EmployeeImportColumnMapping
{
    private static string Normalize(string value) => string.Concat(value.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    private static readonly Dictionary<string, int> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["employeename"] = 0, ["fullname"] = 0, ["staffname"] = 0,
        ["joiningdate"] = 5, ["dateofjoining"] = 5, ["startdate"] = 5,
        ["basicsalary"] = 10, ["monthlysalary"] = 10,
        ["nric"] = 11, ["icnumber"] = 11, ["nricicnumber"] = 11, ["identitynumber"] = 11,
        ["passportnumber"] = 12, ["passportno"] = 12, ["passport"] = 12,
        ["dob"] = 13, ["mobileno"] = 14, ["mobilephone"] = 14
    };
    public static int?[] Suggest(EmployeeImportSource source)
    {
        var result = new int?[EmployeeImportWorkbook.Headers.Length];
        for (var field = 0; field < result.Length; field++)
        {
            var matches = Enumerable.Range(0, source.Headers.Length).Where(col =>
                Normalize(source.Headers[col]) == Normalize(EmployeeImportWorkbook.Headers[field])
                || (Aliases.TryGetValue(Normalize(source.Headers[col]), out var target) && target == field)).ToArray();
            // Ambiguous headings are never silently selected. Suggestions still require user review.
            if (matches.Length == 1) result[field] = matches[0];
        }
        return result;
    }
    public static IReadOnlyList<EmployeeImportRow> Apply(EmployeeImportSource source, int?[] mapping)
    {
        if (mapping.Length != EmployeeImportWorkbook.Headers.Length || mapping.Any(i => i is < 0 || i >= source.Headers.Length))
            throw new EmployeeRuleException(Loc.T("Choose valid source columns for every mapped field."));
        if (EmployeeImportWorkbook.RequiredColumns.Any(i => mapping[i] == null))
            throw new EmployeeRuleException(Loc.T("Map every required HRMS field before continuing."));
        if (mapping[11] == null && mapping[12] == null)
            throw new EmployeeRuleException(Loc.T("Map at least one of NRIC / IC number or Passport number before continuing."));
        if (mapping.Where(i => i.HasValue).Distinct().Count() != mapping.Count(i => i.HasValue))
            throw new EmployeeRuleException(Loc.T("Use each source column only once. Keep login email and personal email mappings separate."));
        return source.Rows.Select(row =>
        {
            var cells = Enumerable.Repeat("", mapping.Length).ToArray();
            for (var field = 0; field < mapping.Length; field++)
            {
                if (mapping[field] is not { } col) continue;
                var value = row.Cells[col]; var type = row.Types[col];
                if (value.Length > 0 && type is null or "n")
                {
                    if (EmployeeImportWorkbook.TextOnly.Contains(field))
                        throw new EmployeeRuleException(Loc.T("Row {0}: format {1} as Text in Excel to preserve leading zeros.", row.Number, EmployeeImportWorkbook.Headers[field]));
                    if (EmployeeImportWorkbook.Dates.Contains(field))
                    {
                        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial)
                            || !double.IsFinite(serial) || serial < 1 || serial > 100000 || serial != Math.Truncate(serial))
                            throw new EmployeeRuleException(Loc.T("Row {0}: enter dates as YYYY-MM-DD without a time.", row.Number));
                        value = DateTime.FromOADate(serial + (source.Date1904 ? 1462 : serial < 60 ? 1 : 0)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    }
                }
                cells[field] = value;
            }
            return new EmployeeImportRow(row.Number, cells);
        }).ToList();
    }
}
