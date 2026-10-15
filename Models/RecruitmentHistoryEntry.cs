using System.Globalization;

namespace HrmsLogin.Models;

// Display-only projection: audit records and their existing access rules remain unchanged.
public sealed record RecruitmentHistoryEntry(string Title, string When)
{
    public DateTimeOffset? OccurredAt { get; init; }
    public string? FromStatus { get; init; }
    public string? ToStatus { get; init; }
    public string? Actor { get; init; }
    public string? Metadata { get; init; }
    public string? Note { get; init; }
    public IReadOnlyList<KeyValuePair<string, string?>> Fields { get; init; } = [];

    public static string Label(string? value) => string.IsNullOrWhiteSpace(value) ? "Not recorded"
        : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.Replace('_', ' ').Replace('-', ' ').ToLowerInvariant()).Replace("Hr ", "HR ");

    public string Tone => (ToStatus ?? "").Trim().ToUpperInvariant() switch
    {
        "APPROVED" or "ACCEPTED" or "COMPLETED" or "READY_FOR_INTERVIEW" or "FULFILLED" => "positive",
        "REJECTED" or "DECLINED" or "CANCELLED" or "WITHDRAWN" or "NO_SHOW" => "negative",
        "RETURNED" or "ON_HOLD" or "HOLD" or "PENDING_APPROVAL" or "PENDING_MANAGEMENT" or "PENDING_HR" => "pending",
        _ => "neutral"
    };
}
