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
        ["HIRED"] = new("HIRED", "Hired", "Onboarding", StatusColour.Success, IsTerminal: true),
        ["ON_HOLD"] = new("ON_HOLD", "On Hold", "Candidates", StatusColour.Warning),
        ["REJECTED"] = new("REJECTED", "Rejected", "Archived", StatusColour.Danger, IsTerminal: true),
        ["WITHDRAWN"] = new("WITHDRAWN", "Withdrawn", "Archived", StatusColour.Neutral, IsTerminal: true),

        // 2. Employee Fill-Up Forms / Pre-Hire Forms
        ["NOT_INVITED"] = new("NOT_INVITED", "Not Invited", "Pre-Hire Form", StatusColour.Neutral),
        ["FORM_INVITED"] = new("FORM_INVITED", "Invited", "Pre-Hire Form", StatusColour.Info),
        ["DRAFT"] = new("DRAFT", "Draft", "Draft", StatusColour.Neutral),
        ["SUBMITTED"] = new("SUBMITTED", "Submitted", "Pre-Hire Form", StatusColour.Warning),
        ["REVIEWED"] = new("REVIEWED", "Reviewed", "Pre-Hire Form", StatusColour.Success),
        ["EXPIRED"] = new("EXPIRED", "Expired", "Pre-Hire Form", StatusColour.Danger, IsTerminal: true),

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
        ["COMPLETED"] = new("COMPLETED", "Completed", "Interviews", StatusColour.Success, IsTerminal: true),
        ["RESCHEDULED"] = new("RESCHEDULED", "Rescheduled", "Interviews", StatusColour.Warning),
        ["NO_SHOW"] = new("NO_SHOW", "No Show", "Interviews", StatusColour.Danger, IsTerminal: true),

        // 6. Job Offers
        ["SENT"] = new("SENT", "Sent to Candidate", "Offers", StatusColour.Info),
        ["ACCEPTED"] = new("ACCEPTED", "Accepted", "Offers", StatusColour.Success),
        ["DECLINED"] = new("DECLINED", "Declined", "Offers", StatusColour.Danger, IsTerminal: true),
        ["RETURNED_FOR_REVISION"] = new("RETURNED_FOR_REVISION", "Returned for Revision", "Offers", StatusColour.Warning),

        // 7. Onboarding Cases & Tasks
        ["NOT_STARTED"] = new("NOT_STARTED", "Not Started", "Onboarding", StatusColour.Neutral),
        ["PENDING"] = new("PENDING", "Pending", "Onboarding", StatusColour.Warning),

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
        ["FURTHER_INTERVIEW"] = new("FURTHER_INTERVIEW", "Further Interview Required", "Interviews", StatusColour.Warning)
    };

    public static IReadOnlyCollection<RecruitmentStatusDefinition> All => Definitions.Values;

    public static RecruitmentStatusDefinition Resolve(string? code, string? stage = null, string? dbOverrideLabel = null)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return new RecruitmentStatusDefinition("UNKNOWN", "Unknown", stage ?? "General", StatusColour.Neutral);
        }

        var normalized = code.Trim().ToUpperInvariant();
        if (Definitions.TryGetValue(normalized, out var def))
        {
            if (!string.IsNullOrWhiteSpace(dbOverrideLabel))
            {
                return def with { Label = dbOverrideLabel.Trim() };
            }
            return def;
        }

        // Unknown or custom code: render a visible neutral pill with the raw code, never blank or "Not provided"
        var label = !string.IsNullOrWhiteSpace(dbOverrideLabel) ? dbOverrideLabel.Trim() : code.Trim().Replace('_', ' ');
        return new RecruitmentStatusDefinition(code.Trim(), label, stage ?? "General", StatusColour.Neutral);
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
