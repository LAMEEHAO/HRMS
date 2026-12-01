using HrmsLogin.Services.Localization;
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
        ("", "DRAFT") or ("", "PENDING_APPROVAL")
        or ("DRAFT", "PENDING_APPROVAL")
        or ("RETURNED_FOR_REVISION", "DRAFT") or ("RETURNED_FOR_REVISION", "PENDING_APPROVAL")
        or ("PENDING_APPROVAL", "APPROVED") or ("PENDING_APPROVAL", "REJECTED")
        or ("PENDING_APPROVAL", "RETURNED_FOR_REVISION") or ("PENDING_APPROVAL", "DRAFT")
        or ("APPROVED", "SENT") or ("APPROVED", "DRAFT") or ("APPROVED", "PENDING_APPROVAL")
        or ("SENT", "ACCEPTED") or ("SENT", "DECLINED") or ("SENT", "REJECTED")
        or ("SENT", "EXPIRED") or ("SENT", "DRAFT");

    public static string ComputeOfferTermsHash(
        long positionId,
        long? employmentTypeId,
        decimal basicSalary,
        string? salaryFrequency,
        DateOnly? proposedStartDate,
        int probationMonths,
        DateOnly? contractEndDate,
        string? templateCode,
        string? specialTerms,
        string? offerPdfChecksum = null)
    {
        var raw = string.Join("|",
            positionId,
            employmentTypeId ?? 0,
            basicSalary.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            (salaryFrequency ?? "MONTHLY").Trim().ToUpperInvariant(),
            proposedStartDate?.ToString("yyyy-MM-dd") ?? "",
            probationMonths,
            contractEndDate?.ToString("yyyy-MM-dd") ?? "",
            (templateCode ?? "UPLOADED_PDF").Trim().ToUpperInvariant(),
            (specialTerms ?? "").Trim(),
            (offerPdfChecksum ?? "").Trim().ToUpperInvariant());
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));
    }

    public static string OfferTemplateTitle(string? code) => (code ?? "").Trim().ToUpperInvariant() switch
    {
        "UPLOADED_PDF" => "Formal Offer Letter (PDF)",
        "FIXED_TERM_CONTRACT" => "Fixed-Term Contract Offer",
        "EXECUTIVE_OFFER" => "Executive Employment Offer",
        _ => "Standard Employment Offer"
    };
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
            throw new EmployeeRuleException(Loc.T("Use a valid HTTPS link."));
    }

    public static bool IsPubliclyVisible(
        bool isCompanyActive,
        bool isCompanyCareerEnabled,
        bool isVacancyActive,
        string vacancyStatusCode,
        bool isArchived,
        DateOnly openingDate,
        DateOnly? closingDate,
        int openings,
        int reservedOpenings,
        string? requisitionStatusCode,
        bool hasActiveCompanySitePosting,
        DateOnly? postingExpiryDate,
        DateOnly today,
        string? publicSlug)
    {
        if (!isCompanyActive) return false;
        if (!isCompanyCareerEnabled) return false;
        if (isArchived) return false;
        if (!isVacancyActive || !string.Equals(vacancyStatusCode, "OPEN", StringComparison.OrdinalIgnoreCase)) return false;
        if (openingDate > today) return false;
        if (closingDate.HasValue && closingDate.Value < today) return false;
        if (openings <= 0 || reservedOpenings >= openings) return false;
        if (requisitionStatusCode != null && !string.Equals(requisitionStatusCode, "APPROVED", StringComparison.OrdinalIgnoreCase) && !string.Equals(requisitionStatusCode, "FULFILLED", StringComparison.OrdinalIgnoreCase)) return false;
        if (!hasActiveCompanySitePosting) return false;
        if (postingExpiryDate.HasValue && postingExpiryDate.Value < today) return false;
        if (string.IsNullOrWhiteSpace(publicSlug)) return false;
        return true;
    }

    public static (string Code, string Reason) GetPublicVisibilityStatus(
        bool isCompanyActive,
        bool isCompanyCareerEnabled,
        bool isVacancyActive,
        string vacancyStatusCode,
        bool isArchived,
        DateOnly openingDate,
        DateOnly? closingDate,
        int openings,
        int reservedOpenings,
        string? requisitionStatusCode,
        bool hasActiveCompanySitePosting,
        DateOnly? postingExpiryDate,
        DateOnly today,
        string? publicSlug)
    {
        if (!isCompanyActive)
            return ("NOT_PUBLIC_DISABLED", Loc.T("Company is inactive"));
        if (!isCompanyCareerEnabled)
            return ("NOT_PUBLIC_DISABLED", Loc.T("Company career page is disabled in settings"));
        if (isArchived)
            return ("NOT_PUBLIC_ARCHIVED", Loc.T("Vacancy is archived"));
        if (!isVacancyActive || !string.Equals(vacancyStatusCode, "OPEN", StringComparison.OrdinalIgnoreCase))
            return ("NOT_PUBLIC_NOT_OPEN", Loc.T("Vacancy status is not open"));
        if (requisitionStatusCode != null && !string.Equals(requisitionStatusCode, "APPROVED", StringComparison.OrdinalIgnoreCase) && !string.Equals(requisitionStatusCode, "FULFILLED", StringComparison.OrdinalIgnoreCase))
            return ("NOT_PUBLIC_REQ_PENDING", Loc.T("Linked requisition is not approved"));
        if (openingDate > today)
            return ("NOT_PUBLIC_FUTURE", Loc.T("Opening date is in the future"));
        if (closingDate.HasValue && closingDate.Value < today)
            return ("NOT_PUBLIC_CLOSED", Loc.T("Closing date has passed"));
        if (openings <= 0 || reservedOpenings >= openings)
            return ("NOT_PUBLIC_NO_OPENINGS", Loc.T("No remaining openings"));
        if (!hasActiveCompanySitePosting)
            return ("NOT_PUBLIC_NO_POSTING", Loc.T("No active career-page posting"));
        if (postingExpiryDate.HasValue && postingExpiryDate.Value < today)
            return ("NOT_PUBLIC_NO_POSTING", Loc.T("Career-page posting has expired"));
        if (string.IsNullOrWhiteSpace(publicSlug))
            return ("NOT_PUBLIC_NO_SLUG", Loc.T("Public slug is missing"));

        return ("PUBLIC", Loc.T("Public on career page"));
    }
}
