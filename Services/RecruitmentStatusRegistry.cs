using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public enum StatusColour
{
    Neutral,
    Info,
    Warning,
    Success,
    Danger
}

public sealed record RecruitmentStatusDefinition(
    string Code,
    string Label,
    string Stage,
    StatusColour Colour,
    bool IsTerminal = false);

public static class RecruitmentStatusRegistry
{
    private static readonly Dictionary<string, RecruitmentStatusDefinition> Definitions = new(StringComparer.OrdinalIgnoreCase)
    {
        // 1. Applications & Candidates
        ["NEW"] = new("NEW", "New", "Candidates", StatusColour.Info),
        ["INVITED"] = new("INVITED", "Invited", "Candidates", StatusColour.Info),
        ["SCREENING"] = new("SCREENING", "Screening", "Candidates", StatusColour.Info),
        ["SHORTLISTED"] = new("SHORTLISTED", "Shortlisted", "Candidates", StatusColour.Info),
        ["READY_FOR_INTERVIEW"] = new("READY_FOR_INTERVIEW", "Ready for Interview", "Candidates", StatusColour.Info),
        ["INTERVIEW"] = new("INTERVIEW", "Interview", "Interviews", StatusColour.Info),
        ["OFFER"] = new("OFFER", "Offer", "Offers", StatusColour.Warning),
        ["HIRED"] = new("HIRED", "Hired", "Candidates", StatusColour.Success, IsTerminal: true),
        ["ON_HOLD"] = new("ON_HOLD", "On Hold", "Candidates", StatusColour.Warning),
        ["REJECTED"] = new("REJECTED", "Rejected", "Archived", StatusColour.Danger, IsTerminal: true),
        ["WITHDRAWN"] = new("WITHDRAWN", "Withdrawn", "Archived", StatusColour.Neutral, IsTerminal: true),

        // 2. Pre-interview questionnaire (stored legacy codes remain unchanged).
        ["NOT_INVITED"] = new("NOT_INVITED", "Not Invited", "Pre-interview questionnaire", StatusColour.Neutral),
        ["FORM_INVITED"] = new("FORM_INVITED", "Invited", "Pre-interview questionnaire", StatusColour.Info),
        ["FILLUP_INVITED"] = new("FILLUP_INVITED", "Invited", "Pre-interview questionnaire", StatusColour.Info),
        ["FILLUP_IN_PROGRESS"] = new("FILLUP_IN_PROGRESS", "In Progress", "Pre-interview questionnaire", StatusColour.Info),
        ["DRAFT"] = new("DRAFT", "Draft", "Draft", StatusColour.Neutral),
        ["SUBMITTED"] = new("SUBMITTED", "Submitted", "Pre-interview questionnaire", StatusColour.Warning),
        ["FILLUP_SUBMITTED"] = new("FILLUP_SUBMITTED", "Submitted", "Pre-interview questionnaire", StatusColour.Warning),
        ["CORRECTION_REQUIRED"] = new("CORRECTION_REQUIRED", "Correction Required", "Pre-interview questionnaire", StatusColour.Warning),
        ["FILLUP_CORRECTION_REQUIRED"] = new("FILLUP_CORRECTION_REQUIRED", "Correction Required", "Pre-interview questionnaire", StatusColour.Warning),
        ["REVIEWED"] = new("REVIEWED", "Reviewed", "Pre-interview questionnaire", StatusColour.Success),
        ["EXPIRED"] = new("EXPIRED", "Expired", "Pre-interview questionnaire", StatusColour.Danger, IsTerminal: true),

        // 3. Job Vacancies
        ["OPEN"] = new("OPEN", "Open", "Vacancies", StatusColour.Success),
        ["CLOSED"] = new("CLOSED", "Closed", "Vacancies", StatusColour.Neutral, IsTerminal: true),
        ["CANCELLED"] = new("CANCELLED", "Cancelled", "Vacancies", StatusColour.Danger, IsTerminal: true),
        ["ACTIVE"] = new("ACTIVE", "Active", "Vacancies", StatusColour.Success),

        // 4. Job Requisitions
        ["PENDING_HR_REVIEW"] = new("PENDING_HR_REVIEW", "Pending HR Review", "Requisitions", StatusColour.Warning),
        ["PENDING_APPROVAL"] = new("PENDING_APPROVAL", "Pending Management", "Requisitions", StatusColour.Warning),
        ["PENDING_MANAGEMENT"] = new("PENDING_MANAGEMENT", "Pending Management", "Requisitions", StatusColour.Warning),
        ["RETURNED"] = new("RETURNED", "Returned for Changes", "Requisitions", StatusColour.Warning),
        ["APPROVED"] = new("APPROVED", "Approved", "Requisitions", StatusColour.Success),
        ["FULFILLED"] = new("FULFILLED", "Fulfilled", "Requisitions", StatusColour.Success, IsTerminal: true),

        // 5. Interviews
        ["SCHEDULED"] = new("SCHEDULED", "Scheduled", "Interviews", StatusColour.Info),
        ["PENDING_SLOT_SELECTION"] = new("PENDING_SLOT_SELECTION", "Awaiting Candidate Slot", "Interviews", StatusColour.Warning),
        ["IN_PROGRESS"] = new("IN_PROGRESS", "In Progress", "Interviews", StatusColour.Info),
        ["AWAITING_SCORECARD"] = new("AWAITING_SCORECARD", "Awaiting Scorecard", "Interviews", StatusColour.Warning),
        ["PENDING_DECISION"] = new("PENDING_DECISION", "Pending Decision", "Interviews", StatusColour.Warning),
        ["DECISION_ON_HOLD"] = new("DECISION_ON_HOLD", "Decision On Hold", "Interviews", StatusColour.Warning),
        ["COMPLETED"] = new("COMPLETED", "Completed", "Interviews", StatusColour.Success, IsTerminal: true),
        ["RESCHEDULED"] = new("RESCHEDULED", "Rescheduled", "Interviews", StatusColour.Warning),
        ["NO_SHOW"] = new("NO_SHOW", "No Show", "Interviews", StatusColour.Danger, IsTerminal: true),

        // 6. Job Offers
        ["OFFER_PREPARATION"] = new("OFFER_PREPARATION", "Pending Offer Draft", "Offers", StatusColour.Warning),
        ["OFFER_PENDING_APPROVAL"] = new("OFFER_PENDING_APPROVAL", "Pending Approval", "Offers", StatusColour.Warning),
        ["OFFER_APPROVED"] = new("OFFER_APPROVED", "Offer Approved", "Offers", StatusColour.Success),
        ["OFFER_EXTENDED"] = new("OFFER_EXTENDED", "Sent", "Offers", StatusColour.Info),
        ["OFFER_ACCEPTED"] = new("OFFER_ACCEPTED", "Offer Accepted", "Offers", StatusColour.Success),
        ["OFFER_REJECTED"] = new("OFFER_REJECTED", "Offer Rejected", "Offers", StatusColour.Danger, IsTerminal: true),
        ["OFFER_EXPIRED"] = new("OFFER_EXPIRED", "Offer Expired", "Offers", StatusColour.Danger, IsTerminal: true),
        ["OFFER_ACCEPTED_PENDING_FORM"] = new("OFFER_ACCEPTED_PENDING_FORM", "Accepted · Awaiting Form", "Offers", StatusColour.Warning),
        ["PREHIRE_SUBMITTED"] = new("PREHIRE_SUBMITTED", "Pre-employment information received", "Offers", StatusColour.Success),
        ["SENT"] = new("SENT", "Sent", "Offers", StatusColour.Info),
        ["ACCEPTED"] = new("ACCEPTED", "Accepted", "Offers", StatusColour.Success),
        ["CONVERTED"] = new("CONVERTED", "Converted", "Offers", StatusColour.Success, IsTerminal: true),
        ["OFFER_CONVERTED"] = new("OFFER_CONVERTED", "Converted", "Offers", StatusColour.Success, IsTerminal: true),
        ["DECLINED"] = new("DECLINED", "Declined", "Offers", StatusColour.Danger, IsTerminal: true),
        ["RETURNED_FOR_REVISION"] = new("RETURNED_FOR_REVISION", "Returned for Revision", "Offers", StatusColour.Warning),

        // 8. Email Delivery
        ["SENDING"] = new("SENDING", "Sending", "Setup", StatusColour.Info),
        ["DELIVERED"] = new("DELIVERED", "Delivered", "Setup", StatusColour.Success),
        ["FAILED"] = new("FAILED", "Failed", "Setup", StatusColour.Danger),

        // 9. Interview Recommendations
        ["STRONG_HIRE"] = new("STRONG_HIRE", "Strong Hire", "Interviews", StatusColour.Success),
        ["HIRE"] = new("HIRE", "Hire", "Interviews", StatusColour.Success),
        ["HOLD"] = new("HOLD", "Hold", "Interviews", StatusColour.Warning),
        ["NO_HIRE"] = new("NO_HIRE", "No Hire", "Interviews", StatusColour.Danger, IsTerminal: true),
        ["STRONG_NO_HIRE"] = new("STRONG_NO_HIRE", "Strong No Hire", "Interviews", StatusColour.Danger, IsTerminal: true),
        ["FURTHER_INTERVIEW"] = new("FURTHER_INTERVIEW", "Further Interview Required", "Interviews", StatusColour.Warning),

        // 10. Public Career Portal Visibility
        ["PUBLIC"] = new("PUBLIC", "Public", "Vacancies", StatusColour.Success),
        ["NOT_PUBLIC"] = new("NOT_PUBLIC", "Not Public", "Vacancies", StatusColour.Neutral),
        ["NOT_PUBLIC_DISABLED"] = new("NOT_PUBLIC_DISABLED", "Career Page Disabled", "Vacancies", StatusColour.Neutral),
        ["NOT_PUBLIC_NO_POSTING"] = new("NOT_PUBLIC_NO_POSTING", "No Active Posting", "Vacancies", StatusColour.Neutral),
        ["NOT_PUBLIC_NOT_OPEN"] = new("NOT_PUBLIC_NOT_OPEN", "Vacancy Not Open", "Vacancies", StatusColour.Neutral),
        ["NOT_PUBLIC_REQ_PENDING"] = new("NOT_PUBLIC_REQ_PENDING", "Requisition Not Approved", "Vacancies", StatusColour.Warning),
        ["NOT_PUBLIC_CLOSED"] = new("NOT_PUBLIC_CLOSED", "Closing Date Passed", "Vacancies", StatusColour.Neutral),
        ["NOT_PUBLIC_FUTURE"] = new("NOT_PUBLIC_FUTURE", "Opening Date In Future", "Vacancies", StatusColour.Neutral),
        ["NOT_PUBLIC_NO_OPENINGS"] = new("NOT_PUBLIC_NO_OPENINGS", "No Openings Available", "Vacancies", StatusColour.Neutral),
        ["NOT_PUBLIC_ARCHIVED"] = new("NOT_PUBLIC_ARCHIVED", "Vacancy Archived", "Vacancies", StatusColour.Neutral),
        ["NOT_PUBLIC_NO_SLUG"] = new("NOT_PUBLIC_NO_SLUG", "Missing Public Slug", "Vacancies", StatusColour.Neutral)
    };

    public static IReadOnlyCollection<RecruitmentStatusDefinition> All => Definitions.Values;

    public static RecruitmentStatusDefinition Resolve(string? code, string? stage = null, string? dbOverrideLabel = null)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return new RecruitmentStatusDefinition("UNKNOWN", Loc.T("Unknown"), stage ?? "General", StatusColour.Neutral);
        }

        var normalized = code.Trim().ToUpperInvariant();
        if (Definitions.TryGetValue(normalized, out var def))
        {
            if (!string.IsNullOrWhiteSpace(dbOverrideLabel))
            {
                return def with { Label = Loc.T(dbOverrideLabel.Trim()) };
            }
            return def with { Label = Loc.T(def.Label) };
        }

        // Unknown or custom code: render a visible neutral pill with the raw code, never blank or "Not provided"
        var label = !string.IsNullOrWhiteSpace(dbOverrideLabel) ? dbOverrideLabel.Trim() : code.Trim().Replace('_', ' ');
        return new RecruitmentStatusDefinition(code.Trim(), Loc.T(label), stage ?? "General", StatusColour.Neutral);
    }

    public static string ToCssClass(StatusColour colour) => colour switch
    {
        StatusColour.Info => "status-pill-info",
        StatusColour.Warning => "status-pill-warning",
        StatusColour.Success => "status-pill-success",
        StatusColour.Danger => "status-pill-danger",
        _ => "status-pill-neutral"
    };
}
