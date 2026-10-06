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

public interface IRoleDashboardCatalog
{
    IReadOnlyCollection<RoleDashboardDefinition> All { get; }
    RoleDashboardDefinition? FindByRoleCode(string? roleCode);
    RoleDashboardDefinition? FindBySlug(string? slug);
    DashboardModuleMatch? FindModule(string? roleCode, string? moduleSlug);
}

public sealed class RoleDashboardCatalog : IRoleDashboardCatalog
{
    private static DashboardNavItem Item(string title, string slug, string access = "") =>
        new(title, slug, access);

    private static DashboardNavItem Section(string title) =>
        new(title, string.Empty, string.Empty, true);

    private static DashboardNavGroup Group(string title, string icon, params DashboardNavItem[] items) =>
        new(title, icon, items);

    private static readonly RoleDashboardDefinition[] Definitions =
    [
        new(
            "SYSTEM_DEVELOPER",
            "System Developer",
            "system-developer",
            "Technical / system control",
            "Platform administration",
            "Keep every HRMS service connected.",
            "A system account: configure the platform and manage access controls, with every module and right available in each company workspace.",
            [
                Group("System Setup", "settings",
                    Section("IT Setup"),
                    Item("Menu Setup", "menu-setup", "Full"),
                    Item("Module Setup", "module-setup", "Full"),
                    Item("User Group Setup", "user-group-setup", "Full"),
                    Item("Access Right Setup", "access-right-setup", "Full"),
                    Item("User Access Group Setup", "user-access-group-setup", "Full"),
                    Item("System Parameter Setup", "system-parameter-setup", "Full"),
                    Item("Company Access Setup", "company-access-setup", "Full"),
                    Section("HR Setup"),
                    Item("Company", "company", "Support / View"),
                    Item("Branch / Site", "branch-site", "Support / View"),
                    Item("Department", "department", "Support / View"),
                    Item("Position", "position", "Support / View"),
                    Item("Job Grade", "job-grade", "Support / View"),
                    Item("HR Reference Data", "hr-reference-data", "Support / View")),
                Group("Employee Management", "people",
                    Item("Technical Support / View", "employee-management-support", "Support / View"),
                    Item("Add Employee", "add-employee", "Create")),
                Group("Recruitment", "briefcase",
                    Item("Technical Support", "recruitment-support", "Support")),
                Group("KPI & Appraisal", "target",
                    Item("Technical Support", "kpi-appraisal-support", "Support")),
                Group("e-Leave", "calendar",
                    Item("My Leave", "my-leave", "Own"),
                    Item("Team Leave", "team-leave", "Team"),
                    Item("Holiday Calendar", "holiday-calendar", "Team"),
                    Item("Leave Approval", "leave-approval", "Full"),
                    Item("Leave Setup", "leave-setup", "Full"),
                    Item("Technical Support", "leave-support", "Support")),
                Group("Payroll", "wallet",
                    Item("My Payslip", "my-payslip", "Own"),
                    Item("Payroll Processing", "payroll-processing", "Own/Full"),
                    Item("Allowances & Deductions", "allowance-deductions", "Own"),
                    Item("Allowances & Deductions (admin))", "allowance-deductions-admin", "Full"),
                    Item("Technical Support", "payroll-support", "Support")),
                Group("Learning (LMS)", "learning",
                    Item("Technical Support", "learning-support", "Support"))
            ]),

        new(
            "SUPER_ADMIN",
            "Super Admin",
            "super-admin",
            "Full HRMS administration",
            "Organisation administration",
            "Your HRMS command centre is ready.",
            "Manage system setup and every HR business module across the organisation from one connected workspace.",
            [
                Group("System Setup", "settings",
                    Section("IT Setup"),
                    Item("Menu Setup", "menu-setup", "Manage"),
                    Item("Module Setup", "module-setup", "Manage"),
                    Item("User Group Setup", "user-group-setup", "Full"),
                    Item("Access Right Setup", "access-right-setup", "Full"),
                    Item("User Access Group Setup", "user-access-group-setup", "Full"),
                    Item("System Parameter Setup", "system-parameter-setup", "Full"),
                    Item("Company Access Setup", "company-access-setup", "Full"),
                    Section("HR Setup"),
                    Item("Company", "company", "Full"),
                    Item("Branch / Site", "branch-site", "Full"),
                    Item("Department", "department", "Full"),
                    Item("Position", "position", "Full"),
                    Item("Job Grade", "job-grade", "Full"),
                    Item("HR Reference Data", "hr-reference-data", "Full")),
                Group("Employee Management", "people",
                    Item("Employee List", "employee-list", "Full"),
                    Item("Add Employee", "add-employee", "Create"),
                    Item("Assignment & History", "employment-management", "Full"),
                    Item("Exit Management & History", "employee-exit", "Full")),
                Group("Recruitment", "briefcase",
                    Item("Recruitment Management", "recruitment-management", "Full"),
                    Item("Recruitment Tools", "recruitment-tools", "Full"),
                    Item("Hiring Requests", "hiring-requests", "Department"),
                    Item("My Interviews", "my-interviews", "Assigned")),
                Group("KPI & Appraisal", "target",
                    Item("Corporate KPI", "corporate-kpi", "Full"),
                    Item("Site Operational KPI", "site-operational-kpi", "Full"),
                    Item("Staff Scorecard", "staff-scorecard", "Full"),
                    Item("360° Appraisal", "360-appraisal", "Full"),
                    Item("Appraisal Cycles", "appraisal-cycles", "Full")),
                Group("e-Leave", "calendar",
                    Item("My Leave", "my-leave", "Own"),
                    Item("Team Leave", "team-leave", "Team"),
                    Item("Leave Approval", "leave-approval", "Full"),
                    Item("Leave Setup", "leave-setup", "Full"),
                    Item("Leave Records", "leave-records", "Full")),
                Group("Payroll", "wallet",
                    Item("My Payslip", "my-payslip", "Own"),
                    Item("Payroll Processing", "payroll-processing", "Own/Full"),
                    Item("Allowances & Deductions", "allowance-deductions", "Own"),
                    Item("Allowances & Deductions (admin))", "allowance-deductions-admin", "Full"),
                    Item("Payroll Records", "payroll-records", "Full")),
                Group("Learning (LMS)", "learning",
                    Item("Courses / Training", "courses-training", "Full"),
                    Item("Training Assignment", "training-assignment", "Full"),
                    Item("Enrollment", "enrollment", "Full"),
                    Item("Training Progress", "training-progress", "Full"),
                    Item("Training Records", "training-records", "Full"))
            ]),

        new(
            "HR_MANAGER",
            "HR Manager",
            "hr-manager",
            "HR operational control",
            "People operations",
            "Everything your people team needs.",
            "Coordinate employee records, recruitment, performance, leave, payroll and learning from a focused HR workspace.",
            [
                Group("System Setup", "settings",
                    Section("IT Setup"),
                    Item("System Parameter Setup", "system-parameter-setup", "HR parameters"),
                    Section("HR Setup"),
                    Item("Company", "company", "View / Manage"),
                    Item("Branch / Site", "branch-site", "Manage"),
                    Item("Department", "department", "Manage"),
                    Item("Position", "position", "Manage"),
                    Item("Job Grade", "job-grade", "Manage"),
                    Item("HR Reference Data", "hr-reference-data", "Manage")),
                Group("Employee Management", "people",
                    // Employee Profile pages were retired: every profile section is shown in
                    // Employee List → View details (see RetiredModuleSlugs).
                    Item("Employee List", "employee-list", "Full"),
                    Item("Add Employee", "add-employee", "Create"),
                    Item("Assignment & History", "employment-management", "Full"),
                    Item("Exit Management & History", "employee-exit", "Full")),
                Group("Recruitment", "briefcase",
                    Item("Recruitment Management", "recruitment-management", "Full"),
                    Item("Recruitment Tools", "recruitment-tools", "Full"),
                    Item("Hiring Requests", "hiring-requests", "Department"),
                    Item("My Interviews", "my-interviews", "Assigned")),
                Group("KPI & Appraisal", "target",
                    Item("Corporate KPI", "corporate-kpi", "Full"),
                    Item("Site Operational KPI", "site-operational-kpi", "Full"),
                    Item("Staff Scorecard", "staff-scorecard", "Full"),
                    Item("360° Appraisal", "360-appraisal", "Full"),
                    Item("Appraisal Cycles", "appraisal-cycles", "Full")),
                Group("e-Leave", "calendar",
                    Item("My Leave", "my-leave", "Own"),
                    Item("Team Leave", "team-leave", "Team"),
                    Item("Leave Approval", "leave-approval", "Full"),
                    Item("Leave Setup", "leave-setup", "Full"),
                    Item("Leave Records", "leave-records", "Full")),
                Group("Payroll", "wallet",
                    Item("My Payslip", "my-payslip", "Own"),
                    Item("Payroll Processing", "payroll-processing", "Own/Full"),
                    Item("Allowances & Deductions", "allowance-deductions", "Own"),
                    Item("Allowances & Deductions (admin))", "allowance-deductions-admin", "Full"),
                    Item("Payroll Records", "payroll-records", "Full")),
                Group("Learning (LMS)", "learning",
                    Item("Courses / Training", "courses-training", "Full"),
                    Item("Training Assignment", "training-assignment", "Full"),
                    Item("Enrollment", "enrollment", "Full"),
                    Item("Training Progress", "training-progress", "Full"),
                    Item("Training Records", "training-records", "Full"))
            ]),

        new(
            "MANAGER_SUPERVISOR",
            "Manager / Supervisor",
            "manager-supervisor",
            "Team / subordinate scope",
            "Team operations",
            "Lead your team with clarity.",
            "Review subordinate information, approvals, performance and learning while keeping sensitive data appropriately scoped.",
            [
                Group("System Setup", "settings",
                    Section("HR Setup"),
                    Item("Branch / Site", "branch-site", "Own site / View"),
                    Item("Department", "department", "Own department / View"),
                    Item("Position", "position", "View"),
                    Item("Job Grade", "job-grade", "View")),
                Group("Employee Management", "people",
                    Item("My Profile", "my-profile", "Own"),
                    Section("My Team"),
                    Item("Employee List", "team-employee-list", "Subordinates only"),
                    Item("Basic Employment Information", "team-employment-information", "Team / View"),
                    Item("Contact Information", "team-contact-information", "Limited"),
                    Item("Assignment History", "team-assignment-history", "Team / View")),
                Group("Recruitment", "briefcase",
                    Item("Hiring Requests", "hiring-requests", "Department"),
                    Item("My Interviews", "my-interviews", "Assigned")),
                Group("KPI & Appraisal", "target",
                    Item("My Appraisal", "my-appraisal", "Own"),
                    Item("Team Scorecards", "team-scorecards", "Team / View"),
                    Item("Team Appraisals", "team-appraisals", "Team / Limited"),
                    Item("Review Subordinates", "review-subordinates", "Team"),
                    Item("Assigned 360° Reviews", "assigned-360-reviews", "Assigned")),
                Group("e-Leave", "calendar",
                    Item("My Leave", "my-leave", "Own"),
                    Item("Team Leave", "team-leave", "Team"),
                    Item("Holiday Calendar", "holiday-calendar", "Team"),
                    Item("Leave Approval", "leave-approval", "Full"),
                    Item("Leave Setup", "leave-setup", "Full")),
                Group("Payroll", "wallet",
                    Item("My Payslip", "my-payslip", "Own"),
                    Item("Payroll Processing", "payroll-processing", "Own/Full"),
                    Item("Allowances & Deductions", "allowance-deductions", "Own")),
                Group("Learning (LMS)", "learning",
                    Item("My Training", "my-training", "Own"),
                    Item("Team Training", "team-training", "Team / View"),
                    Item("Recommend / Request Training", "recommend-training", "Team / Limited"),
                    Item("Team Training Progress", "team-training-progress", "Team / View"))
            ]),

        new(
            "EMPLOYEE",
            "Employee",
            "employee",
            "Self-service scope",
            "My HR workspace",
            "Your work life, organised in one place.",
            "Access your profile, leave, performance, payslips and learning records through a secure self-service workspace.",
            [
                Group("Employee Management", "people",
                    Item("My Profile", "my-profile", "Own")),
                Group("Recruitment", "briefcase",
                    Item("Internal Job Vacancies", "internal-job-vacancies", "Optional"),
                    Item("My Interviews", "my-interviews", "Assigned")),
                Group("KPI & Appraisal", "target",
                    Item("My Scorecard", "my-scorecard", "Own / View"),
                    Item("My Appraisal", "my-appraisal", "Own"),
                    Item("Self Assessment", "self-assessment", "Own"),
                    Item("Assigned Peer Reviews", "assigned-peer-reviews", "Assigned")),
                Group("e-Leave", "calendar",
                    Item("My Leave", "my-leave", "Own"),
                    Item("Team Leave", "team-leave", "Team / View"),
                    Item("Holiday Calendar", "holiday-calendar", "Team / View")),
                Group("Payroll", "wallet",
                    Item("My Payslip", "my-payslip", "Own"),
                    Item("Payroll Processing", "payroll-processing", "Own/Full"),
                    Item("Allowances & Deductions", "allowance-deductions", "Own"),
                    Item("Allowances & Deductions (admin))", "allowance-deductions-admin", "Full")),
                Group("Learning (LMS)", "learning",
                    Item("Course Catalogue", "course-catalogue", "View"),
                    Item("My Training", "my-training", "Own"),
                    Item("My Enrollment", "my-enrollment", "Own"),
                    Item("My Training Progress", "my-training-progress", "Own / View"),
                    Item("My Training History", "my-training-history", "Own / View"))
            ])
    ];

    private static readonly IReadOnlyDictionary<string, RoleDashboardDefinition> ByRole =
        Definitions.ToDictionary(x => x.RoleCode, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, RoleDashboardDefinition> BySlug =
        Definitions.ToDictionary(x => x.Slug, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<RoleDashboardDefinition> All => Definitions;

    public RoleDashboardDefinition? FindByRoleCode(string? roleCode) =>
        !string.IsNullOrWhiteSpace(roleCode) && ByRole.TryGetValue(roleCode, out var definition)
            ? definition
            : null;

    public RoleDashboardDefinition? FindBySlug(string? slug) =>
        !string.IsNullOrWhiteSpace(slug) && BySlug.TryGetValue(slug, out var definition)
            ? definition
            : null;

    public DashboardModuleMatch? FindModule(string? roleCode, string? moduleSlug)
    {
        var definition = FindByRoleCode(roleCode);
        if (definition is null || string.IsNullOrWhiteSpace(moduleSlug)) return null;

        var topLevelItem = definition.TopLevelItems.FirstOrDefault(x =>
            x.Slug.Equals(moduleSlug, StringComparison.OrdinalIgnoreCase));
        if (topLevelItem is not null)
            return new DashboardModuleMatch(
                new DashboardNavGroup("Workspace", "settings", definition.TopLevelItems),
                topLevelItem);

        foreach (var group in definition.Groups)
        {
            var item = group.Items.FirstOrDefault(x =>
                !x.IsSection && x.Slug.Equals(moduleSlug, StringComparison.OrdinalIgnoreCase));
            if (item is not null) return new DashboardModuleMatch(group, item);
        }

        return null;
    }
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
    public const string DefaultSection = "job-vacancies";

    private static readonly IReadOnlySet<string> ToolSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "requisitions", "job-postings", "invitations", "email-delivery"
    };

    private static readonly IReadOnlySet<string> Sections = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "job-vacancies", "candidates-applicants", "interviews", "job-offers", "recruitment-records"
    };

    public static bool IsSection(string? slug) => slug is not null && Sections.Contains(slug);
    public static bool IsToolSection(string? section) => section is not null && ToolSections.Contains(section);

    public static bool TryResolveSection(string? slug, out string section)
    {
        if (slug is not null && Sections.Contains(slug))
        {
            section = slug.ToLowerInvariant();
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
