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

    public static IReadOnlyList<(string Code, string Label, string Icon, string Meaning)> Legend { get; } =
    [
        ("met", "Target met", "✓", "Green · actual meets the target"),
        ("behind", "Target not met", "↘", "Amber · actual falls short before the due date"),
        ("overdue", "Overdue", "!", "Red · due today or earlier without meeting the target"),
        ("missing", "No actual yet", "◷", "Blue-gray · no result recorded (Due soon within 7 days)"),
        ("draft", "Draft", "✎", "Neutral dashed outline · not published"),
        ("archived", "Archived", "▤", "Slate gray · excluded from active scoring")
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
            return (status.Code, "Due soon", status.Icon);
        return (status.Code, status.Label, status.Icon);
    }
}
