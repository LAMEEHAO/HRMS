namespace HrmsLogin.Services;

public sealed record DashboardNavItem(
    string Title,
    string Slug,
    string AccessNote = "",
    bool IsSection = false,
    string? PagePath = null,
    string[]? AllowedRoles = null
); // <-- Added AllowedRoles

public sealed record DashboardNavGroup(
    string Title,
    string Icon,
    IReadOnlyList<DashboardNavItem> Items
);

public sealed record RoleDashboardDefinition(
    string RoleCode,
    string RoleName,
    string Slug,
    string ScopeLabel,
    string Eyebrow,
    string WelcomeTitle,
    string Description,
    IReadOnlyList<DashboardNavGroup> Groups
);

public sealed record DashboardModuleMatch(DashboardNavGroup Group, DashboardNavItem Item);

public interface IRoleDashboardCatalog
{
    IReadOnlyCollection<RoleDashboardDefinition> All { get; }
    RoleDashboardDefinition? FindByRoleCode(string? roleCode);
    RoleDashboardDefinition? FindBySlug(string? slug);
    DashboardModuleMatch? FindModule(string? roleCode, string? moduleSlug);
}

public sealed class RoleDashboardCatalog : IRoleDashboardCatalog
{
    // Updated helper to accept optional pagePath
    private static DashboardNavItem Item(
        string title,
        string slug,
        string access = "",
        string? pagePath = null
    ) => new(title, slug, access, false, pagePath);

    private static DashboardNavItem Section(string title) =>
        new(title, string.Empty, string.Empty, true);

    private static DashboardNavGroup Group(
        string title,
        string icon,
        params DashboardNavItem[] items
    ) => new(title, icon, items);

    private static readonly RoleDashboardDefinition[] Definitions =
    [
        new(
            "SYSTEM_DEVELOPER",
            "System Developer",
            "system-developer",
            "Technical / system control",
            "Platform administration",
            "Keep every HRMS service connected.",
            "Configure the platform, manage access controls and support HR modules without taking over HR business authority.",
            [
                Group(
                    "System Setup",
                    "settings",
                    Section("IT Setup"),
                    Item("Menu Setup", "menu-setup", "Full"),
                    Item("Module Setup", "module-setup", "Full"),
                    Item("User Group Setup", "user-group-setup", "Full"),
                    Item("Access Right Setup", "access-right-setup", "Full"),
                    Item("User Access Group Setup", "user-access-group-setup", "Full"),
                    Item("System Parameter Setup", "system-parameter-setup", "Full"),
                    Section("HR Setup"),
                    // PagePath explicitly mapped for custom standalone pages
                    Item("Company", "company", "Support / View", pagePath: "/Dashboard/Company"),
                    Item(
                        "Branch / Site",
                        "branch-site",
                        "Support / View",
                        pagePath: "/Dashboard/BranchSite"
                    ),
                    Item("Department", "department", "Support / View"),
                    Item("Position", "position", "Support / View"),
                    Item("Job Grade", "job-grade", "Support / View"),
                    Item("HR Reference Data", "hr-reference-data", "Support / View")
                ),
                Group(
                    "Employee Management",
                    "people",
                    Item(
                        "Technical Support / View",
                        "employee-management-support",
                        "Support / View"
                    )
                ),
                Group(
                    "Recruitment",
                    "briefcase",
                    Item("Technical Support", "recruitment-support", "Support")
                ),
                Group(
                    "KPI & Appraisal",
                    "target",
                    Item("Technical Support", "kpi-appraisal-support", "Support")
                ),
                Group(
                    "e-Leave",
                    "calendar",
                    Item("My Leave", "my-leave", "Own"),
                    Item("Technical Support", "leave-support", "Support")
                ),
                Group(
                    "Payroll",
                    "wallet",
                    Item("My Payslip", "my-payslip", "Own"),
                    Item("Overtime Claims", "overtime-claims", "Full"),
                    Item("Technical Support", "payroll-support", "Support"),
                    Item("Allowance & Deductions", "allowance-deductions", "Full"),
                    Item("Payroll Records", "payroll-records", "Full"),
                    Item("Payroll Audit Logs", "payroll-audit", "Full")
                ),
                Group(
                    "Learning (LMS)",
                    "learning",
                    Item("Technical Support", "learning-support", "Support")
                ),
            ]
        ),
        new(
            "SUPER_ADMIN",
            "Super Admin",
            "super-admin",
            "Full HRMS administration",
            "Organisation administration",
            "Your HRMS command centre is ready.",
            "Manage system setup and every HR business module across the organisation from one connected workspace.",
            [
                Group(
                    "System Setup",
                    "settings",
                    Section("IT Setup"),
                    Item("Menu Setup", "menu-setup", "Manage"),
                    Item("Module Setup", "module-setup", "Manage"),
                    Item("User Group Setup", "user-group-setup", "Full"),
                    Item("Access Right Setup", "access-right-setup", "Full"),
                    Item("User Access Group Setup", "user-access-group-setup", "Full"),
                    Item("System Parameter Setup", "system-parameter-setup", "Full"),
                    Section("HR Setup"),
                    Item("Company", "company", "Full", pagePath: "/Dashboard/Company"),
                    Item("Branch / Site", "branch-site", "Full", pagePath: "/Dashboard/BranchSite"),
                    Item("Department", "department", "Full"),
                    Item("Position", "position", "Full"),
                    Item("Job Grade", "job-grade", "Full"),
                    Item("HR Reference Data", "hr-reference-data", "Full")
                ),
                Group(
                    "Employee Management",
                    "people",
                    Item("Employee Directory", "employee-list", "Full"),
                    Item("Employee Profile", "employee-profile", "Full"),
                    Item("Employment Management", "employment-management", "Full"),
                    Item("Employee Exit", "employee-exit", "Full")
                ),
                Group(
                    "Recruitment",
                    "briefcase",
                    Item("Job Vacancies", "job-vacancies", "Full"),
                    Item("Candidates / Applicants", "candidates-applicants", "Full"),
                    Item("Interviews", "interviews", "Full"),
                    Item("Job Offers", "job-offers", "Full"),
                    Item("Recruitment Records", "recruitment-records", "Full")
                ),
                Group(
                    "KPI & Appraisal",
                    "target",
                    Item("Corporate KPI", "corporate-kpi", "Full"),
                    Item("Site Operational KPI", "site-operational-kpi", "Full"),
                    Item("Staff Scorecard", "staff-scorecard", "Full"),
                    Item("360° Appraisal", "360-appraisal", "Full"),
                    Item("Appraisal Cycles", "appraisal-cycles", "Full")
                ),
                Group(
                    "e-Leave",
                    "calendar",
                    Item("My Leave", "my-leave", "Own"),
                    Item("Leave Approval", "leave-approval", "Full"),
                    Item("Leave Balance", "leave-balance", "Full"),
                    Item("Leave Records", "leave-records", "Full"),
                    Item("Holiday Calendar", "holiday-calendar", "Full"),
                    Item("Leave Setup", "leave-setup", "Full")
                ),
                Group(
                    "Payroll",
                    "wallet",
                    Item("My Payslip", "my-payslip", "Own"),
                    Item("Payroll Run", "payroll-run", "Full"),
                    Item("Payroll Setup", "payroll-setup", "Full"),
                    Item("Payroll Records", "payroll-records", "Full"),
                    Item("Salary Information", "salary-information", "Full"),
                    Item("Payroll Audit Logs", "payroll-audit-logs", "Full"),
                    Item("Overtime Claims", "overtime-claims", "Full"),
                    Item("Allowance & Deductions", "allowance-deductions", "Full"),
                    Item("Payroll Records", "payroll-records", "Full"),
                    Item("Payroll Audit Logs", "payroll-audit", "Full")
                ),
                Group(
                    "Learning (LMS)",
                    "learning",
                    Item("Courses / Training", "courses-training", "Full"),
                    Item("Training Assignment", "training-assignment", "Full"),
                    Item("Enrollment", "enrollment", "Full"),
                    Item("Training Progress", "training-progress", "Full"),
                    Item("Training Records", "training-records", "Full")
                ),
            ]
        ),
        new(
            "HR_MANAGER",
            "HR Manager",
            "hr-manager",
            "HR operational control",
            "People operations",
            "Everything your people team needs.",
            "Coordinate employee records, recruitment, performance, leave, payroll and learning from a focused HR workspace.",
            [
                Group(
                    "System Setup",
                    "settings",
                    Section("HR Setup"),
                    Item("Company", "company", "View / Manage", pagePath: "/Dashboard/Company"),
                    Item(
                        "Branch / Site",
                        "branch-site",
                        "Manage",
                        pagePath: "/Dashboard/BranchSite"
                    ),
                    Item("Department", "department", "Manage"),
                    Item("Position", "position", "Manage"),
                    Item("Job Grade", "job-grade", "Manage"),
                    Item("HR Reference Data", "hr-reference-data", "Manage")
                ),
                Group(
                    "Employee Management",
                    "people",
                    Item("Employee List", "employee-list", "Full"),
                    Section("Employee Profile"),
                    Item("Employment Information", "employment-information", "Full"),
                    Item("Personal Information", "personal-information", "Full"),
                    Item("Contact Information", "contact-information", "Full"),
                    Item("Emergency Contacts", "emergency-contacts", "Full"),
                    Item("Bank Information", "bank-information", "Full"),
                    Item("Statutory Information", "statutory-information", "Full"),
                    Item("Dependants", "dependants", "Full"),
                    Item("Documents", "documents", "Full"),
                    Section("Employment Management"),
                    Item("Assignment / Transfer", "assignment-transfer", "Full"),
                    Item("Promotion", "promotion", "Full"),
                    Item("Department / Position Change", "department-position-change", "Full"),
                    Item("Assignment History", "assignment-history", "Full"),
                    Section("Employee Exit"),
                    Item("Resignation / Termination", "resignation-termination", "Full"),
                    Item("Exit Details", "exit-details", "Full"),
                    Item("Clearance", "clearance", "Full")
                ),
                Group(
                    "Recruitment",
                    "briefcase",
                    Item("Job Vacancies", "job-vacancies", "Full"),
                    Item("Candidates / Applicants", "candidates-applicants", "Full"),
                    Item("Interviews", "interviews", "Full"),
                    Item("Job Offers", "job-offers", "Full"),
                    Item("Recruitment Records", "recruitment-records", "Full")
                ),
                Group(
                    "KPI & Appraisal",
                    "target",
                    Item("Corporate KPI", "corporate-kpi", "Full"),
                    Item("Site Operational KPI", "site-operational-kpi", "Full"),
                    Item("Staff Scorecard", "staff-scorecard", "Full"),
                    Item("360° Appraisal", "360-appraisal", "Full"),
                    Item("Appraisal Cycles", "appraisal-cycles", "Full")
                ),
                Group(
                    "e-Leave",
                    "calendar",
                    Item("My Leave", "my-leave", "Own"),
                    Item("Leave Approval", "leave-approval", "Full"),
                    Item("Leave Balance", "leave-balance", "Full"),
                    Item("Leave Records", "leave-records", "Full")
                ),
                Group(
                    "Payroll",
                    "wallet",
                    Item("My Payslip", "my-payslip", "Own"),
                    Item("Payroll Run", "payroll-run", "Full"),
                    Item("Payroll Setup", "payroll-setup", "Full"),
                    Item("Payroll Records", "payroll-records", "Full"),
                    Item("Salary Information", "salary-information", "Full"),
                    Item("Overtime Claims", "overtime-claims", "Full"),
                    Item("Allowance & Deductions", "allowance-deductions", "Full"),
                    Item("Payroll Records", "payroll-records", "Full"),
                    Item("Payroll Audit Logs", "payroll-audit", "Full")
                ),
                Group(
                    "Learning (LMS)",
                    "learning",
                    Item("Courses / Training", "courses-training", "Full"),
                    Item("Training Assignment", "training-assignment", "Full"),
                    Item("Enrollment", "enrollment", "Full"),
                    Item("Training Progress", "training-progress", "Full"),
                    Item("Training Records", "training-records", "Full")
                ),
            ]
        ),
        new(
            "MANAGER_SUPERVISOR",
            "Manager / Supervisor",
            "manager-supervisor",
            "Team / subordinate scope",
            "Team operations",
            "Lead your team with clarity.",
            "Review subordinate information, approvals, performance and learning while keeping sensitive data appropriately scoped.",
            [
                Group(
                    "System Setup",
                    "settings",
                    Section("HR Setup"),
                    Item(
                        "Branch / Site",
                        "branch-site",
                        "Own site / View",
                        pagePath: "/Dashboard/BranchSite"
                    )
                ),
                Group(
                    "Employee Management",
                    "people",
                    Item("My Profile", "my-profile", "Own"),
                    Section("My Team"),
                    Item("Employee List", "team-employee-list", "Subordinates only"),
                    Item(
                        "Basic Employment Information",
                        "team-employment-information",
                        "Team / View"
                    ),
                    Item("Contact Information", "team-contact-information", "Limited"),
                    Item("Assignment History", "team-assignment-history", "Team / View")
                ),
                Group(
                    "Recruitment",
                    "briefcase",
                    Item("Department Vacancies", "department-vacancies", "View / Request"),
                    Item("Candidates", "assigned-candidates", "Assigned only"),
                    Item("Interviews", "assigned-interviews", "Assigned interviewer")
                ),
                Group(
                    "KPI & Appraisal",
                    "target",
                    Item("My Appraisal", "my-appraisal", "Own"),
                    Item("Team Scorecards", "team-scorecards", "Team / View"),
                    Item("Team Appraisals", "team-appraisals", "Team / Limited"),
                    Item("Review Subordinates", "review-subordinates", "Team"),
                    Item("Assigned 360° Reviews", "assigned-360-reviews", "Assigned")
                ),
                Group(
                    "e-Leave",
                    "calendar",
                    Item("My Leave", "my-leave", "Own"),
                    Item("Team Leave", "team-leave", "Team / View")
                ),
                Group(
                    "Payroll",
                    "wallet",
                    Item("My Payslip", "my-payslip", "Own"),
                    Item("Confirm My Payslip", "payroll-run", "Own"),
                    Item("Salary Information", "salary-information", "Own"),
                    Item("Overtime Claims", "overtime-claims", "Full"),
                    Item("Payroll Records", "payroll-records", "Full"),
                    Item("Allowance & Deductions", "allowance-deductions", "Full")
                ),
                Group(
                    "Learning (LMS)",
                    "learning",
                    Item("My Training", "my-training", "Own"),
                    Item("Team Training", "team-training", "Team / View"),
                    Item("Recommend / Request Training", "recommend-training", "Team / Limited"),
                    Item("Team Training Progress", "team-training-progress", "Team / View")
                ),
            ]
        ),
        new(
            "EMPLOYEE",
            "Employee",
            "employee",
            "Self-service scope",
            "My HR workspace",
            "Your work life, organised in one place.",
            "Access your profile, leave, performance, payslips and learning records through a secure self-service workspace.",
            [
                Group(
                    "Employee Management",
                    "people",
                    Section("My Profile"),
                    Item("Employment Information", "my-employment-information", "Own / View"),
                    Item("Personal Information", "my-personal-information", "Own"),
                    Item("Contact Information", "my-contact-information", "Own"),
                    Item("Emergency Contacts", "my-emergency-contacts", "Own"),
                    Item("Bank Information", "my-bank-information", "Own"),
                    Item("Statutory Information", "my-statutory-information", "Own / Limited"),
                    Item("Dependants", "my-dependants", "Own"),
                    Item("Documents", "my-documents", "Own")
                ),
                Group(
                    "Recruitment",
                    "briefcase",
                    Item("Internal Job Vacancies", "internal-job-vacancies", "Optional")
                ),
                Group(
                    "KPI & Appraisal",
                    "target",
                    Item("My Scorecard", "my-scorecard", "Own / View"),
                    Item("My Appraisal", "my-appraisal", "Own"),
                    Item("Self Assessment", "self-assessment", "Own"),
                    Item("Assigned Peer Reviews", "assigned-peer-reviews", "Assigned")
                ),
                Group(
                    "e-Leave",
                    "calendar",
                    Item("My Leave", "my-leave", "Own"),
                    Item("Team Leave", "team-leave", "Team / View")
                ),
                Group(
                    "Payroll",
                    "wallet",
                    Item("My Payslip", "my-payslip", "Own only"),
                    Item("Confirm My Payslip", "payroll-run", "Own"),
                    Item("My Payroll History", "my-payroll-history", "Own / View"),
                    Item("Overtime Claims", "overtime-claims", "Full"),
                    Item("Payroll Records", "payroll-records", "Full"),
                    Item("Allowance & Deductions", "allowance-deductions", "Full")
                ),
                Group(
                    "Learning (LMS)",
                    "learning",
                    Item("Course Catalogue", "course-catalogue", "View"),
                    Item("My Training", "my-training", "Own"),
                    Item("My Enrollment", "my-enrollment", "Own"),
                    Item("My Training Progress", "my-training-progress", "Own / View"),
                    Item("My Training History", "my-training-history", "Own / View")
                ),
            ]
        ),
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
        if (definition is null || string.IsNullOrWhiteSpace(moduleSlug))
            return null;

        foreach (var group in definition.Groups)
        {
            var item = group.Items.FirstOrDefault(x =>
                !x.IsSection && x.Slug.Equals(moduleSlug, StringComparison.OrdinalIgnoreCase)
            );
            if (item is not null)
                return new DashboardModuleMatch(group, item);
        }

        return null;
    }
}
