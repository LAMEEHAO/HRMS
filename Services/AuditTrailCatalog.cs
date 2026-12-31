namespace HrmsLogin.Services;

public sealed record AuditTrailModule(
    string Slug,
    string Code,
    string ParentCode,
    string Title,
    string[] EntityTypes,
    string Coverage,
    bool Reused = false
);

/// <summary>Explicit source ownership; never infer a module from free-text descriptions.</summary>
public static class AuditTrailCatalog
{
    public static IReadOnlyList<AuditTrailModule> All { get; } =
    [
        new(
            "system-audit-trail",
            "SYSTEM_AUDIT_TRAIL",
            "SYSTEM",
            "System Setup",
            [
                "Module",
                "UserGroup",
                "Role",
                "AccessRight",
                "UserAccessGroup",
                "UserCompanyAccess",
                "SystemSetting",
                "BranchSite",
                "Department",
                "Position",
                "JobGrade",
                "CompanyJobGrade",
                "Company",
                "ReferenceValue",
                "EmailTemplate",
                "CompanyEmailTemplate",
            ],
            "New HR master-data creates and updates are recorded. Older events may lack details; historical module actions are not reconstructed or backfilled."
        ),
        new(
            "employee-audit-trail",
            "EMPLOYEE_AUDIT_TRAIL",
            "EMPLOYEE",
            "Employee Management",
            [
                "Employee",
                "EmployeeAssignment",
                "EmployeeReporting",
                "EmployeeExit",
                "EmployeePersonalProfile",
                "EmployeeStatutoryProfile",
                "EmployeeContactDetail",
                "EmployeeEmergencyContact",
                "EmployeeDependent",
                "EmployeeLanguage",
                "EmployeeProfessionalMembership",
                "EmployeeConflictOfInterest",
                "EmployeeBankAccount",
                "EmployeeDocument",
                "EmployeeSensitiveView",
                "EmployeeLoginCreation",
                "EmployeeImport",
                "UserAccount",
            ],
            "Shows recorded staff changes and staff-linked login activity. Older events may have limited details. Private profile values are kept out of audit history."
        ),
        new(
            "recruitment-audit-trail",
            "RECRUITMENT_AUDIT_TRAIL",
            "RECRUITMENT",
            "Recruitment",
            [
                "Recruitment",
                "Recruitment requisition",
                "Requisition approval setup",
                "Recruitment posting",
                "JobPosting",
                "Job vacancy",
                "JobVacancy",
                "Recruitment invitation",
                "Recruitment email verification",
                "Recruitment draft",
                "JobApplication",
                "Application screening",
                "Employee fill-up form",
                "Applicant document",
                "Recruitment interview",
                "Interview template",
                "Interview scorecard",
                "Job offer",
                "Recruitment offer",
                "Approval workflow definition",
                "Offer approval request",
                "Approval task",
                "Onboarding",
                "OnboardingCase",
                "Onboarding task",
                "Recruitment archive",
                "Recruitment email",
                "RecruitmentFormConfig",
            ],
            "Some setup and availability operations are not captured. Related generic and specific events retain their original identities; record histories are not copied here."
        ),
        new(
            "appraisal-audit-trail", "APPRAISAL_AUDIT_TRAIL", "APPRAISAL", "KPI & Appraisal",
            ["Appraisal", "AppraisalCycle", "AppraisalTemplate", "AppraisalGoal", "AppraisalAccessDenied", "AppraisalTask", "FeedbackRound", "FeedbackAccessDenied"],
            "Records new KPI workflow operations. Existing appraisal status history is preserved; missing historical events are not reconstructed."
        ),
        new(
            "asset-audit-trail",
            "ASSET_AUDIT_TRAIL",
            "ASSET_MANAGEMENT",
            "Asset Management",
            ["Asset", "AssetCategory", "AssetExitClearance", "AssetExitClearanceItem"],
            "Existing asset events and exit-clearance decisions are reused. Some details were not recorded in older events."
        ),
        new(
            "leave-setup-audit",
            "LEAVE_SETUP_AUDIT",
            "LEAVE",
            "e-Leave",
            ["LeaveType", "PublicHoliday", "WorkingShift", "DepartmentShift", "LeaveSetup"],
            "Setup history only: leave submissions and decisions do not yet have complete audit capture. Existing setup permissions do not expose private leave transactions.",
            true
        ),
        new(
            "payslip-claims-audit-trail",
            "PAYSLIP_CLAIMS_AUDIT_TRAIL",
            "PAYSLIP",
            "Payslip & Claims",
            ["EmployeeBonus"],
            "Audit capture is incomplete: claims, overtime, allowances, deductions and payslip creation do not yet have complete immutable event histories."
        ),
        new(
            "payroll-audit",
            "PAYROLL_AUDIT",
            "PAYROLL",
            "Payroll",
            ["PayrollSetup", "EmployeeEpfSetting", "EmployeeTabungHajiSetting", "CompensationReview"],
            "Audit capture is incomplete for payroll transactions. Legacy calculation rows lack recorded company and timezone attribution and are excluded from company views; existing records are preserved.",
            true
        ),
    ];

    public static AuditTrailModule? Find(string? slug) =>
        All.SingleOrDefault(m => string.Equals(m.Slug, slug, StringComparison.OrdinalIgnoreCase));

    public static readonly string[] GlobalTypes =
    [
        "Module",
        "UserGroup",
        "Role",
        "AccessRight",
        "UserAccessGroup",
        "SystemSetting",
        "EmailTemplate",
        "ReferenceValue",
    ];
}
