namespace HrmsLogin.Services;

public sealed record DashboardNavItem(
    string Title,
    string Slug,
    string AccessNote = "",
    bool IsSection = false);

public sealed record DashboardNavGroup(
    string Title,
    string Icon,
    IReadOnlyList<DashboardNavItem> Items);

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
/// The SELF_SERVICE (my-*) and team-* pages are different modules and are unaffected.
/// </summary>
public static class RetiredModuleSlugs
{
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
/// Recruitment is one product page with five in-page workflow tabs. The legacy
/// slugs remain accepted for bookmarks, but authorization and sidebar state use
/// the single surviving module record.
/// </summary>
public static class RecruitmentModuleSlugs
{
    public const string Canonical = "recruitment-management";
    public const string Tools = "recruitment-tools";
    public const string FormFields = "form-fields-setup";
    public const string DefaultSection = "job-vacancies";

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
