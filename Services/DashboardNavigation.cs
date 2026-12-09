namespace HrmsLogin.Services;

public sealed record DashboardNavItem(
    string Title,
    string Slug,
    string AccessNote = "",
    bool IsSection = false);

public sealed record DashboardNavGroup(
    string Title,
    string Icon,
    IReadOnlyList<DashboardNavItem> Items)
{
    public string ModuleCode { get; init; } = string.Empty;
    public bool IsWorkspace => ModuleCode is "MY_SPACE" or "MY_TEAM";
}

public sealed record RoleDashboardDefinition(
    string RoleCode,
    string RoleName,
    string Slug,
    string ScopeLabel,
    string Eyebrow,
    string WelcomeTitle,
    string Description,
    IReadOnlyList<DashboardNavGroup> Groups)
{
    /// <summary>
    /// Active, permitted PAGE rows with no parent. Dashboard is rendered by the
    /// layout itself; every other top-level page is rendered here in database order.
    /// </summary>
    public IReadOnlyList<DashboardNavItem> TopLevelItems { get; init; } = [];
}

public sealed record DashboardModuleMatch(
    DashboardNavGroup Group,
    DashboardNavItem Item);


/// <summary>
/// Resolves the dashboard shell (route slug and display copy) for a user group.
/// There are no hardcoded per-group dashboards or menus: every group, built-in or
/// custom, gets the same generic definition and its navigation is filled from
/// dbo.role_module_permissions by <see cref="INavigationPermissionService"/>.
/// </summary>
public interface IRoleDashboardCatalog
{
    /// <summary>
    /// A generic definition for any non-empty role code, or null when the code is
    /// blank or contains no letters or digits. Groups and TopLevelItems are empty.
    /// </summary>
    RoleDashboardDefinition? FindByRoleCode(string? roleCode);
}

public sealed class RoleDashboardCatalog : IRoleDashboardCatalog
{
    public RoleDashboardDefinition? FindByRoleCode(string? roleCode)
    {
        var slug = ToSlug(roleCode);
        if (slug is null) return null;

        var code = roleCode!.Trim();
        return new RoleDashboardDefinition(
            code,
            ToDisplayName(code),
            slug,
            "User group access",
            "Your workspace",
            "Welcome back.",
            "Your menu shows the modules granted to your user group in Access Right Setup.",
            []);
    }

    /// <summary>
    /// Route-safe slug for the {roleDashboard} segment: lower-case ASCII letters and
    /// digits, with any other run of characters collapsed to one hyphen. Built-in
    /// codes keep their existing URLs (SYSTEM_DEVELOPER becomes system-developer).
    /// </summary>
    public static string? ToSlug(string? roleCode)
    {
        if (string.IsNullOrWhiteSpace(roleCode)) return null;

        var builder = new System.Text.StringBuilder(roleCode.Length);
        var pendingHyphen = false;
        foreach (var ch in roleCode.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                if (pendingHyphen && builder.Length > 0) builder.Append('-');
                pendingHyphen = false;
                builder.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                pendingHyphen = true;
            }
        }

        return builder.Length == 0 ? null : builder.ToString();
    }

    // Only used when the sign-in claim carries no role_name.
    private static string ToDisplayName(string roleCode) =>
        string.Join(' ', roleCode
            .Split(['_', '-', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(part => char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant()));
}


/// <summary>
/// Module slugs whose pages were retired. Old bookmarks and links keep working: the
/// route guard checks Employee List access instead, and the generic module page
/// redirects to Employee List, where View details shows every profile section.
/// Database/045_RemoveRetiredModuleAccess.sql removes their access rows and
/// soft-deletes the matching modules after preserving access on Employee List.
/// SELF_SERVICE (my-*) pages remain separate. The two team profile aliases below
/// reuse Team Employee List and require its destination permission.
/// </summary>
public static class RetiredModuleSlugs
{
    public const string MyTaxReliefs = "my-tax-reliefs";
    // These former placeholders reuse the existing team-only directory, never company scope.
    public static bool IsTeamProfile(string? slug) => string.Equals(slug, "team-employment-information", StringComparison.OrdinalIgnoreCase)
        || string.Equals(slug, "team-contact-information", StringComparison.OrdinalIgnoreCase);
    public const string EmployeeListSlug = "employee-list";
    public const string EmploymentManagementSlug = "employment-management";
    public const string EmployeeExitSlug = "employee-exit";

    public static readonly IReadOnlySet<string> EmployeeProfile = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "employment-information", "personal-information", "contact-information", "emergency-contacts",
        "bank-information", "statutory-information", "dependants", "documents", "employee-profile"
    };

    public static readonly IReadOnlySet<string> EmploymentManagement = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "assignment-transfer", "promotion", "department-position-change", "assignment-history"
    };

    public static readonly IReadOnlySet<string> EmployeeExit = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "resignation-termination", "exit-details", "clearance"
    };

    public static bool IsEmployeeProfile(string? slug) => slug is not null && EmployeeProfile.Contains(slug);
    public static bool IsEmploymentManagement(string? slug) =>
        slug is not null && EmploymentManagement.Contains(slug);
    public static bool IsEmployeeExit(string? slug) => slug is not null && EmployeeExit.Contains(slug);
}

/// <summary>
/// Recruitment module slugs: stage modules, setup modules, and legacy redirects.
/// RecruitmentModuleSlugs is the single place that maps old slugs to new ones.
/// </summary>
public static class RecruitmentModuleSlugs
{
    // Stage modules
    public const string Overview = "recruitment-overview";
    public const string MyInterviews = "my-interviews";
    public const string Requisitions = "recruitment-requisitions";
    public const string Vacancies = "recruitment-vacancies";
    public const string Candidates = "recruitment-candidates";
    public const string Interviews = "recruitment-interviews";
    public const string Offers = "recruitment-offers";
    public const string Setup = "recruitment-setup";

    // Setup hub child modules
    public const string FormFields = "form-fields-setup";
    public const string RequisitionApprovalSetup = "requisition-approval-setup";
    public const string OfferApprovalSetup = "offer-approval-setup";
    public const string InterviewApprovalSetup = "interview-approval-setup";
    public const string InterviewTemplatesSetup = "interview-templates-setup";
    public const string RecruitmentReferenceLists = "recruitment-reference-lists";
    public const string RecruitmentEmailDelivery = "recruitment-email-delivery";
    public const string CareerPageSetup = "career-page-setup";
    public const string OfferLetterTemplates = "offer-letter-templates";
    public const string RecruitmentUserGroupsSetup = "recruitment-user-groups-setup";

    // Legacy modules (retired, redirect to new stage modules)
    public const string Canonical = "recruitment-management";
    public const string Tools = "recruitment-tools";
    public const string LegacyManagement = "recruitment-management";
    public const string LegacyTools = "recruitment-tools";

    public const string DefaultSection = "job-vacancies";

    public static readonly IReadOnlySet<string> AllStageSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Overview, MyInterviews, Requisitions, Vacancies, Candidates, Interviews, Offers, Setup,
        FormFields, RequisitionApprovalSetup, OfferApprovalSetup, InterviewApprovalSetup, InterviewTemplatesSetup,
        RecruitmentReferenceLists, RecruitmentEmailDelivery, CareerPageSetup, OfferLetterTemplates, RecruitmentUserGroupsSetup
    };

    public static readonly IReadOnlySet<string> LegacySlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Canonical, Tools, "job-vacancies", "candidates-applicants", "employee-fill-up-forms",
        "interviews", "job-offers", "recruitment-records", "form-fields",
        "job-postings", "invitations", "email-delivery", "interview-templates", "onboarding"
    };

    public static bool IsStageSlug(string? slug) => slug is not null && AllStageSlugs.Contains(slug);
    public static bool IsLegacySlug(string? slug) => slug is not null && LegacySlugs.Contains(slug);

    public static bool TryResolveRedirect(string? slug, string? section, out string targetPage, out object? routeValues)
    {
        routeValues = null;
        var s = (section ?? slug)?.Trim().ToLowerInvariant();

        switch (s)
        {
            case "recruitment-overview":
                targetPage = "/Dashboard/RecruitmentOverview";
                return true;
            case "requisitions":
            case "recruitment-requisitions":
                targetPage = "/Dashboard/RecruitmentRequisitions";
                return true;
            case "job-vacancies":
            case "recruitment-vacancies":
            case "invitations":
                targetPage = "/Dashboard/RecruitmentVacancies";
                return true;
            case "job-postings":
                targetPage = "/Dashboard/RecruitmentVacancies";
                routeValues = new { tab = "postings" };
                return true;
            case "candidates-applicants":
            case "recruitment-candidates":
                targetPage = "/Dashboard/RecruitmentCandidates";
                return true;
            case "employee-fill-up-forms":
                targetPage = "/Dashboard/RecruitmentCandidates";
                routeValues = new { filter = "fill-up-pending" };
                return true;
            case "recruitment-records":
                targetPage = "/Dashboard/RecruitmentCandidates";
                routeValues = new { filter = "archived" };
                return true;
            case "my-interviews":
                targetPage = "/Dashboard/MyInterviews";
                return true;
            case "interviews":
            case "recruitment-interviews":
                targetPage = "/Dashboard/RecruitmentInterviews";
                return true;
            case "interview-templates":
            case "interview-templates-setup":
                targetPage = "/Dashboard/InterviewTemplatesSetup";
                return true;
            case "job-offers":
            case "recruitment-offers":
                targetPage = "/Dashboard/RecruitmentOffers";
                return true;
            case "onboarding":
            case "recruitment-onboarding":
                targetPage = "/Dashboard/RecruitmentOffers";
                return true;
            case "recruitment-setup":
                targetPage = "/Dashboard/RecruitmentSetup";
                return true;
            case "form-fields":
            case "form-fields-setup":
                targetPage = "/Dashboard/FormFieldsSetup";
                return true;
            case "requisition-approval-setup":
                targetPage = "/Dashboard/RequisitionApprovalSetup";
                return true;
            case "interview-approval-setup":
                targetPage = "/Dashboard/InterviewApprovalSetup";
                return true;
            case "offer-approval-setup":
                targetPage = "/Dashboard/OfferApprovalSetup";
                return true;
            case "offer-letter-templates":
                targetPage = "/Dashboard/OfferLetterTemplates";
                return true;
            case "recruitment-user-groups-setup":
                targetPage = "/Dashboard/RecruitmentUserGroupsSetup";
                return true;
            case "onboarding-stages-setup":
                targetPage = "/Dashboard/RecruitmentSetup";
                return true;
            case "recruitment-reference-lists":
                targetPage = "/Dashboard/RecruitmentReferenceLists";
                return true;
            case "career-page-setup":
                targetPage = "/Dashboard/CareerPageSetup";
                return true;
            case "email-delivery":
            case "recruitment-email-delivery":
                targetPage = "/Dashboard/RecruitmentEmailDelivery";
                return true;
            case "recruitment-tools":
                targetPage = "/Dashboard/RecruitmentVacancies";
                return true;
            case "recruitment-management":
                targetPage = "/Dashboard/RecruitmentOverview";
                return true;
            default:
                targetPage = "/Dashboard/RecruitmentOverview";
                return false;
        }
    }

    private static readonly IReadOnlySet<string> ToolSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "job-postings", "invitations", "email-delivery"
    };

    private static readonly IReadOnlySet<string> Sections = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "job-vacancies", "candidates-applicants", "employee-fill-up-forms", "interviews", "job-offers", "recruitment-records", "form-fields"
    };

    public static bool IsSection(string? slug) => slug is not null && Sections.Contains(slug);
    public static bool IsToolSection(string? section) => section is not null && ToolSections.Contains(section);

    public static bool TryResolveSection(string? slug, out string section)
    {
        if (slug is not null && (Sections.Contains(slug) || slug.Equals(FormFields, StringComparison.OrdinalIgnoreCase)))
        {
            section = slug.Equals(FormFields, StringComparison.OrdinalIgnoreCase) ? "form-fields" : slug.ToLowerInvariant();
            return true;
        }

        if (string.Equals(slug, Canonical, StringComparison.OrdinalIgnoreCase))
        {
            section = DefaultSection;
            return true;
        }

        section = string.Empty;
        return false;
    }
}
