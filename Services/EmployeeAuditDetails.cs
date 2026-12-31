namespace HrmsLogin.Services;

/// <summary>Employee fields safe to retain as values, and private fields safe to identify by label only.</summary>
internal static class EmployeeAuditDetails
{
    private static readonly HashSet<string> Entities =
        new(AuditTrailCatalog.Find("employee-audit-trail")!.EntityTypes, StringComparer.Ordinal);

    private static readonly Dictionary<string, string> Assignment = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BranchId"] = "Site ID",
        ["DepartmentId"] = "Department ID",
        ["PositionId"] = "Position ID",
        ["JobGradeId"] = "Job grade ID",
        ["SuperiorId"] = "Supervisor ID",
        ["EffectiveDate"] = "Effective date",
        ["ScheduleStatus"] = "Schedule status",
        ["ReasonId"] = "Assignment reason ID",
    };

    private static readonly Dictionary<string, string> Employee = new(Assignment, StringComparer.OrdinalIgnoreCase)
    {
        ["EmployeeNo"] = "Employee number",
        ["DateOfJoining"] = "Hire date",
        ["full_name"] = "Full name",
        ["preferred_name"] = "Preferred name",
        ["EmploymentTypeId"] = "Employment type ID",
        ["employment_type_id"] = "Employment type ID",
        ["status_id"] = "Employment status",
        ["Status"] = "Employment status",
        ["IsActive"] = "Active employment",
        ["confirmation_date"] = "Confirmation date",
        ["probation_end_date"] = "Probation end date",
        ["ProbationEndDate"] = "Probation end date",
        ["ResignationDate"] = "Notice date",
        ["LastWorkingDate"] = "Last working date",
    };

    private static readonly Dictionary<string, string> Exit = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Status"] = "Employment status",
        ["IsActive"] = "Active employment",
        ["NoticeDate"] = "Notice date",
        ["LastWorkingDate"] = "Last working date",
        ["ExitTypeId"] = "Exit type ID",
        ["ExitReasonId"] = "Exit reason ID",
    };

    private static readonly Dictionary<string, string> Login = new(StringComparer.OrdinalIgnoreCase)
    {
        ["IsActive"] = "Login enabled",
        ["LockedAt"] = "Locked at",
        ["LockReasonId"] = "Lock reason ID",
        ["FailedLoginAttempts"] = "Failed login attempts",
        ["LoginFailureLockedUntil"] = "Login locked until",
        ["RoleId"] = "User group ID",
        ["DisplayName"] = "Display name",
    };

    private static readonly Dictionary<string, string> Document = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DocumentTypeId"] = "Document type ID",
        ["IssueDate"] = "Issue date",
        ["ExpiryDate"] = "Expiry date",
        ["Removed"] = "Removed",
    };

    private static readonly Dictionary<string, string> PrivateLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dateOfBirth"] = "Date of birth",
        ["passportExpiryDate"] = "Passport expiry date",
        ["gender"] = "Gender",
        ["race"] = "Race",
        ["religion"] = "Religion",
        ["nationality"] = "Nationality",
        ["maritalStatus"] = "Marital status",
        ["disabilityStatus"] = "Disability status",
        ["okuRegistrationNumber"] = "OKU registration number",
        ["personalEmail"] = "Personal email",
        ["mobileNumber"] = "Mobile number",
        ["homePhone"] = "Home phone",
        ["currentAddress"] = "Current address",
        ["permanentAddress"] = "Permanent address",
        ["contactName"] = "Contact name",
        ["relationship"] = "Relationship",
        ["contactNumber"] = "Contact number",
        ["email"] = "Email",
        ["fullName"] = "Full name",
        ["isPrimary"] = "Primary contact",
        ["isNominee"] = "Nominee",
        ["nominationPercentage"] = "Nomination percentage",
        ["bank"] = "Bank",
        ["accountHolderName"] = "Account holder name",
        ["accountNumber"] = "Account number",
        ["validFrom"] = "Valid from",
        ["validUntil"] = "Valid until",
        ["epfNumber"] = "EPF number",
        ["socsoNumber"] = "SOCSO number",
        ["incomeTaxNumber"] = "Income tax number",
        ["taxResidency"] = "Tax residency",
    };

    public static bool IsEmployeeEvent(string entityType) => Entities.Contains(entityType);

    public static string? PrivateFieldLabel(string key) => PrivateLabels.GetValueOrDefault(key);

    public static IReadOnlyDictionary<string, string>? Fields(string entityType) => entityType switch
    {
        "Employee" => Employee,
        "EmployeeAssignment" or "EmployeeReporting" => Assignment,
        "EmployeeExit" => Exit,
        "UserAccount" => Login,
        "EmployeeDocument" => Document,
        _ => null,
    };
}
