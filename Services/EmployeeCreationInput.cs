using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Services;

/// <summary>
/// Everything the Add Employee page posts. Company, employee number, department and
/// job grade are deliberately absent: the service derives them on the server.
/// </summary>
public sealed class EmployeeCreationInput
{
    public NewEmployeeEmployment Employment { get; set; } = new();
    public NewEmployeePersonal Personal { get; set; } = new();
    public NewEmployeeContact Contact { get; set; } = new();
    public NewEmployeeStatutory Statutory { get; set; } = new();
    public NewEmployeeBank Bank { get; set; } = new();
    public List<NewEmployeeEmergencyContact> EmergencyContacts { get; set; } = [];
    /// <summary>Index of the primary row in <see cref="EmergencyContacts"/> (radio group).</summary>
    public int PrimaryEmergencyContact { get; set; }
    public List<NewEmployeeDependant> Dependants { get; set; } = [];
    public List<NewEmployeeEducation> Education { get; set; } = [];
    public List<NewEmployeePreviousEmployment> EmploymentHistory { get; set; } = [];
    /// <summary>The "I reviewed the duplicate-identity warning" checkbox.</summary>
    public bool AcknowledgeDuplicate { get; set; }
    /// <summary>
    /// Opaque token issued with the duplicate-identity warning. It names the identity
    /// that was acknowledged, so the acknowledgement is void once the identity changes.
    /// </summary>
    [StringLength(1024)] public string? DuplicateAcknowledgementToken { get; set; }
    /// <summary>
    /// Optional login account. Null (or <see cref="NewEmployeeLoginAccount.CreateLogin"/> false)
    /// creates the employee without a login (Add Employee always requests one). The password
    /// is never part of the input: the account gets a random unknown password and the employee
    /// sets a real one through the emailed setup link.
    /// </summary>
    public NewEmployeeLoginAccount? LoginAccount { get; set; }
}

public sealed class NewEmployeeEmployment
{
    [Required(ErrorMessage = "Full name is required.")]
    [StringLength(200)] public string? FullName { get; set; }
    [StringLength(200)] public string? PreferredName { get; set; }
    [Range(1, long.MaxValue, ErrorMessage = "Select a branch / site.")] public long BranchId { get; set; }
    [Range(1, long.MaxValue, ErrorMessage = "Select a position.")] public long PositionId { get; set; }
    public long? SuperiorId { get; set; }
    public DateOnly? DateOfJoining { get; set; }
    public long? EmploymentTypeId { get; set; }
    public long? StatusId { get; set; }
    public DateOnly? ProbationEndDate { get; set; }
    public DateOnly? ConfirmationDate { get; set; }
    public decimal? BasicSalary { get; set; }
}

public sealed class NewEmployeePersonal
{
    [StringLength(30)] public string? IdentityNumber { get; set; }
    [StringLength(30)] public string? PassportNumber { get; set; }
    public DateOnly? PassportExpiryDate { get; set; }
    [StringLength(100)] public string? WorkPassType { get; set; }
    public DateOnly? WorkPassExpiryDate { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    [StringLength(100)] public string? PlaceOfBirth { get; set; }
    [StringLength(2000)] public string? AcademicHonors { get; set; }
    public long? GenderId { get; set; }
    public long? RaceId { get; set; }
    public long? ReligionId { get; set; }
    public long? NationalityId { get; set; }
    public long? MaritalStatusId { get; set; }
}

public sealed class NewEmployeeContact
{
    [EmailAddress, StringLength(320)] public string? PersonalEmail { get; set; }
    [StringLength(50)] public string? MobileNumber { get; set; }
    [StringLength(50)] public string? HomePhone { get; set; }
    [StringLength(500)] public string? CurrentAddress { get; set; }
    [StringLength(500)] public string? PermanentAddress { get; set; }
    public bool PermanentSameAsCurrent { get; set; }
}

public sealed class NewEmployeeStatutory
{
    [StringLength(50)] public string? EpfNumber { get; set; }
    [StringLength(50)] public string? SocsoNumber { get; set; }
    [StringLength(50)] public string? IncomeTaxNumber { get; set; }
    public long? TaxResidencyId { get; set; }
}

public sealed class NewEmployeeBank
{
    public long? BankId { get; set; }
    [StringLength(200)] public string? BankName { get; set; }
    [StringLength(200)] public string? AccountHolder { get; set; }
    [StringLength(60)] public string? AccountNumber { get; set; }
}

public sealed class NewEmployeeEmergencyContact
{
    [StringLength(200)] public string? ContactName { get; set; }
    public long? RelationshipId { get; set; }
    [StringLength(50)] public string? ContactNumber { get; set; }
    [EmailAddress, StringLength(320)] public string? Email { get; set; }
}

public sealed class NewEmployeeDependant
{
    [StringLength(200)] public string? FullName { get; set; }
    public long? RelationshipId { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    [StringLength(30)] public string? IcOrPassport { get; set; }
}

public sealed class NewEmployeeEducation
{
    public long? SourceApplicantEducationId { get; set; }
    [StringLength(300)] public string? Institution { get; set; }
    public long? EducationLevelId { get; set; }
    [StringLength(300)] public string? FieldOfStudy { get; set; }
    [StringLength(50)] public string? GradeOrCgpa { get; set; }
    public int? StartYear { get; set; }
    public int? EndYear { get; set; }
    [StringLength(2000)] public string? HonorsAwards { get; set; }
}

public sealed class NewEmployeePreviousEmployment
{
    public long? SourceApplicantEmploymentHistoryId { get; set; }
    [StringLength(300)] public string? CompanyName { get; set; }
    [StringLength(200)] public string? Position { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public decimal? CommencingSalary { get; set; }
    public decimal? LastSalary { get; set; }
    [StringLength(500)] public string? ReasonForLeaving { get; set; }
}

/// <summary>
/// The "Login account" card. The email is typed by HR (nothing is generated); the setup link
/// is emailed to it after the employee is saved. Exactly one user group is chosen. Validation lives in EmployeeCreationService and
/// runs only when <see cref="CreateLogin"/> is ticked, so an unticked card never blocks a save.
/// </summary>
public sealed class NewEmployeeLoginAccount
{
    /// <summary>True on Add Employee; retained for other workflows that may create employee data without access.</summary>
    public bool CreateLogin { get; set; } = true;
    public string? LoginEmail { get; set; }
    /// <summary>The single user group (dbo.roles id). Re-validated on the server.</summary>
    public long? UserGroupId { get; set; }
}

/// <summary>Identity already encrypted elsewhere (e.g. an applicant record), copied unchanged.</summary>
public sealed record PreparedIdentity(
    byte[]? Ciphertext,
    byte[]? BlindIndex,
    byte[]? PassportCiphertext = null,
    byte[]? PassportBlindIndex = null);
public sealed record PreparedStatutory(
    byte[]? EpfNumber,
    byte[]? SocsoNumber,
    byte[]? IncomeTaxNumber,
    long? TaxResidencyId);

/// <summary>
/// Server-side options that must never come from the form. Accepted-offer conversion
/// can reuse <see cref="EmployeeCreationService"/> by passing the applicant's
/// ciphertext, its own assignment remarks and an audit source.
/// </summary>
public sealed record EmployeeCreationOptions(
    string AssignmentRemarks = "Initial employment assignment",
    string Source = "ADD_EMPLOYEE_PAGE",
    PreparedIdentity? Identity = null,
    PreparedStatutory? Statutory = null,
    ProcessedPicture? ProfilePicture = null);

/// <summary>
/// <see cref="LoginEmail"/>/<see cref="UserGroupName"/>/<see cref="UserId"/> are set only when a
/// login account was created. <see cref="LoginWarning"/> is a non-blocking note (login works
/// before a future join date).
/// </summary>
public sealed record EmployeeCreationResult(long EmployeeId, string EmployeeNo, string FullName, string? Warning,
    long? UserId = null, string? LoginEmail = null, string? UserGroupName = null, string? LoginWarning = null);
