namespace HrmsLogin.Services;

/// <summary>Display-only offer states; stored status codes and transition rules are unchanged.</summary>
public static class RecruitmentOfferState
{
    public static bool NeedsReplacement(string? code) => code?.ToUpperInvariant() is "DECLINED" or "REJECTED" or "EXPIRED";
    public static string DisplayCode(string? code,bool ready,bool converted) => converted ? "CONVERTED" : code?.ToUpperInvariant() switch
    {
        "PENDING_APPROVAL" => "OFFER_PENDING_APPROVAL", "APPROVED" => "OFFER_APPROVED", "SENT" => "SENT",
        "ACCEPTED" => ready ? "OFFER_ACCEPTED" : "OFFER_ACCEPTED_PENDING_FORM",
        "REJECTED" => "OFFER_REJECTED", "DECLINED" => "DECLINED", "EXPIRED" => "OFFER_EXPIRED",
        "RETURNED_FOR_REVISION" => "RETURNED_FOR_REVISION", _ => "OFFER_PREPARATION"
    };

    /// <summary>Uses the database reference label when the display state matches the stored status code and has a non-code label.</summary>
    public static string? DisplayLabel(string? storedCode, string displayCode, string? dbLabel) =>
        !string.IsNullOrWhiteSpace(storedCode)
        && string.Equals(displayCode, storedCode, StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(dbLabel)
        && !string.Equals(dbLabel.Trim(), storedCode.Trim(), StringComparison.Ordinal)
            ? dbLabel.Trim()
            : null;
}
