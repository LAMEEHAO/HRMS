namespace HrmsLogin.Models;

public interface IEmployeeDetailAudit
{
    DateTimeOffset CreatedAt { get; set; }
    DateTimeOffset? UpdatedAt { get; set; }
    long? CreatedBy { get; set; }
    long? UpdatedBy { get; set; }
    byte[] RowVersion { get; set; }
    DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeePersonalProfile : IEmployeeDetailAudit
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public byte[]? EncryptedNricOrPassport { get; set; }
    public byte[]? NricOrPassportBlindIndex { get; set; }
    public byte[]? EncryptedPassportNo { get; set; }
    public byte[]? PassportNoBlindIndex { get; set; }
    public DateOnly? PassportExpiryDate { get; set; }

    public string? WorkPassType { get; set; }
    public DateOnly? WorkPassExpiryDate { get; set; }

    public DateOnly? DateOfBirth { get; set; }
    public string? PlaceOfBirth { get; set; }
    public string? AcademicHonors { get; set; }
    public long? GenderId { get; set; }
    public long? RaceId { get; set; }
    public long? ReligionId { get; set; }
    public long? NationalityId { get; set; }
    public long? MaritalStatusId { get; set; }
    public int DependentsCount { get; set; }
    public bool DisabilityStatus { get; set; }
    public string? OkuRegistrationNumber { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeeContactDetail : IEmployeeDetailAudit
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public string? PersonalEmail { get; set; }
    public string? MobileNumber { get; set; }
    public string? HomePhone { get; set; }
    public string? CurrentAddress { get; set; }
    public string? PermanentAddress { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeeEmergencyContact
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public string ContactName { get; set; } = string.Empty;
    public long? RelationshipId { get; set; }
    public string? ContactNumber { get; set; }
    public string? Email { get; set; }
    public bool IsPrimary { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class EmployeeDependent : IEmployeeDetailAudit
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public long? RelationshipId { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public byte[]? EncryptedIcOrPassport { get; set; }
    public bool IsNominee { get; set; }
    public decimal? NominationPercentage { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeeBankAccount : IEmployeeDetailAudit
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public long? BankNameId { get; set; }
    public string AccountHolderName { get; set; } = string.Empty;
    public byte[]? EncryptedAccountNumber { get; set; }
    public string? AccountNumberLast4 { get; set; }
    public bool IsPrimary { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeeStatutoryProfile : IEmployeeDetailAudit
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public byte[]? EncryptedEpfNumber { get; set; }
    public byte[]? EncryptedSocsoNumber { get; set; }
    public byte[]? EncryptedIncomeTaxNumber { get; set; }
    public long? TaxResidencyId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeeDocument : IEmployeeDetailAudit
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public long? DocumentTypeId { get; set; }
    public string FileObjectKey { get; set; } = string.Empty;
    public string? Metadata { get; set; }
    public string? Checksum { get; set; }
    public DateOnly? IssueDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public long? VerificationStatusId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeeLanguage : IEmployeeDetailAudit
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public string Language { get; set; } = string.Empty;
    public int WrittenRating { get; set; } = 3;
    public int SpokenRating { get; set; } = 3;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeeProfessionalMembership : IEmployeeDetailAudit
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public string Institution { get; set; } = string.Empty;
    public string? GradeOfMembership { get; set; }
    public string? DateJoined { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeeConflictOfInterest : IEmployeeDetailAudit
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public string DeclarationType { get; set; } = string.Empty;
    public string PersonOrEntityName { get; set; } = string.Empty;
    public string? RelationshipOrPosition { get; set; }
    public string? Details { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}
