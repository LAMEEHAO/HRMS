using HrmsLogin.Services.Localization;
using System.Globalization;
using HrmsLogin.Services;

namespace HrmsLogin.Pages.Dashboard;

public static class CorporateKpiDisplay
{
    public static string Number(decimal value) => value.ToString("0.##", CultureInfo.CurrentCulture);

    // Preserve all stored decimal places while making the numeric form easier to read.
    public static string Input(decimal? value) => value?.ToString("0.######", CultureInfo.InvariantCulture) ?? "";

    public static string Value(decimal value, string unit)
    {
        var label = unit.Trim();
        if (label == "%") return $"{Number(value)}%";
        if (label.Equals("day", StringComparison.OrdinalIgnoreCase) || label.Equals("days", StringComparison.OrdinalIgnoreCase))
            label = value == 1 ? "day" : "days";
        return label.Length == 0 ? Number(value) : $"{Number(value)} {label}";
    }

    public static decimal? Attainment(AppraisalObjectiveRow row) =>
        row.PublishedDefinition is { Target: > 0 } definition && row.Goal.ProgressActual is decimal actual
            ? AppraisalScoring.KpiAttainment(actual, definition.Direction, definition.Target)
            : null;

    public static IReadOnlyList<(string Code, string Label, string Icon, string Meaning)> Legend =>
    [
        ("met", Loc.T("Target met"), "✓", Loc.T("The recorded result meets the target.")),
        ("behind", Loc.T("Target not met"), "↘", Loc.T("The result falls short and the due date is still ahead.")),
        ("overdue", Loc.T("Overdue"), "!", Loc.T("Due today or earlier, with the target still unmet.")),
        ("missing", Loc.T("No actual yet"), "◷", Loc.T("No result recorded. Shows as Due soon within 7 days of the due date.")),
        ("draft", Loc.T("Draft"), "✎", Loc.T("The KPI has yet to be published.")),
        ("archived", Loc.T("Archived"), "▤", Loc.T("The KPI no longer counts toward active scoring."))
    ];

    public static (string Code, string Label, string Icon) Status(AppraisalObjectiveRow row, DateOnly today)
    {
        var score = Attainment(row);
        var code = row.Goal.ArchivedAt.HasValue ? "archived"
            : row.PublishedDefinition == null ? "draft"
            : score == 100 ? "met"
            : row.PublishedDefinition.DueDate <= today ? "overdue"
            : score.HasValue ? "behind" : "missing";
        var status = Legend.First(item => item.Code == code);
        if (code == "missing" && row.PublishedDefinition!.DueDate.DayNumber - today.DayNumber <= 7)
            return (status.Code, Loc.T("Due soon"), status.Icon);
        return (status.Code, status.Label, status.Icon);
    }
}
