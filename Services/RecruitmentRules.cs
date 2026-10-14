namespace HrmsLogin.Services;

public static class RecruitmentRules
{
    public static readonly string[] ApplicationStages = ["INVITED", "NEW", "SCREENING", "SHORTLISTED", "ON_HOLD", "READY_FOR_INTERVIEW", "INTERVIEW", "OFFER", "HIRED"];
    public static bool IsClosed(string status) => status is "REJECTED" or "WITHDRAWN" or "HIRED";
    public static bool CanMoveApplication(string from, string to, bool reopen = false)
    {
        if (from == to) return true;
        if (from == "") return to is "INVITED" or "NEW";
        if (IsClosed(from)) return reopen && from != "HIRED" && to == "SCREENING";
        if (to is "REJECTED" or "WITHDRAWN") return from != "HIRED";
        return (from, to) is ("INVITED", "NEW")
            or ("NEW", "SCREENING") or ("NEW", "SHORTLISTED") or ("NEW", "ON_HOLD")
            or ("SCREENING", "SHORTLISTED") or ("SCREENING", "ON_HOLD")
            or ("ON_HOLD", "SCREENING") or ("ON_HOLD", "SHORTLISTED")
            or ("SHORTLISTED", "SCREENING") or ("SHORTLISTED", "ON_HOLD") or ("SHORTLISTED", "READY_FOR_INTERVIEW") or ("SHORTLISTED", "INTERVIEW")
            or ("READY_FOR_INTERVIEW", "INTERVIEW") or ("INTERVIEW", "OFFER") or ("OFFER", "HIRED");
    }
    public static bool CanMoveOffer(string from, string to) => from == to || (from, to) is
        ("", "DRAFT") or ("DRAFT", "PENDING_APPROVAL") or ("PENDING_APPROVAL", "APPROVED")
        or ("PENDING_APPROVAL", "DRAFT") or ("APPROVED", "SENT") or ("APPROVED", "DRAFT")
        or ("SENT", "DRAFT") or ("SENT", "ACCEPTED") or ("SENT", "REJECTED") or ("SENT", "EXPIRED");
    public static bool CanMoveVacancy(string from, string to) => from == to || (from, to) is
        ("", "DRAFT") or ("", "OPEN") or ("DRAFT", "OPEN") or ("DRAFT", "CANCELLED")
        or ("OPEN", "CLOSED") or ("OPEN", "CANCELLED");
    public static string PostingStatus(string status,DateOnly? expiryDate,DateOnly today) =>
        status=="ACTIVE"&&expiryDate<today?"EXPIRED":status;
    public static string Email(string? value) => (value ?? "").Trim().ToUpperInvariant();
    public static string Phone(string? value) => string.Concat((value ?? "").Where(char.IsDigit)).TrimStart('0');
    public static bool Overlaps(DateTimeOffset start, DateTimeOffset end, DateTimeOffset otherStart, DateTimeOffset otherEnd) =>
        start < otherEnd && end > otherStart;
    public static DateOnly DecisionDue(DateOnly completed, int workingDays)
    {
        for (var count = 0; count < workingDays;) { completed = completed.AddDays(1); if (completed.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) count++; }
        return completed;
    }
    public static void Https(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url) && (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo)))
            throw new EmployeeRuleException("Use a valid HTTPS link.");
    }
}
