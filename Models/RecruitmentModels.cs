namespace HrmsLogin.Models;

public sealed partial class JobVacancy
{
    public long? RequisitionId { get; set; }
    public long? EmploymentTypeId { get; set; }
    public long? BranchId { get; set; }
    public decimal? SalaryMinimum { get; set; }
    public decimal? SalaryMaximum { get; set; }
    public string? Requirements { get; set; }
    public string? OverrideReason { get; set; }
    public string? PublicSlug { get; set; }
    public string? PublicSummary { get; set; }
    public string? PublicBenefits { get; set; }
    public bool ShowSalaryOnCareerPage { get; set; }
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PositionId { get; set; }
    public string VacancyCode { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public int Openings { get; set; }
    public long StatusId { get; set; }
    public DateOnly OpeningDate { get; set; }
    public DateOnly? ClosingDate { get; set; }
    public DateOnly? TargetStartDate { get; set; }
    public long? HiringManagerId { get; set; }
    public long? RecruiterUserId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed partial class JobApplication
{
    public string? RejectionReason { get; set; }
    public string? CoverNote { get; set; }
    public DateTimeOffset? ShortlistedAt { get; set; }
    public long Id { get; set; }
    public long VacancyId { get; set; }
    public long AppliedCompanyId { get; set; }
    public long AppliedPositionId { get; set; }
    public string ApplicationNo { get; set; } = "";
    public DateTimeOffset ApplicationDate { get; set; }
    public long StatusId { get; set; }
    public long? SourceId { get; set; }
    public decimal? ExpectedSalary { get; set; }
    public int? NoticePeriodDays { get; set; }
    public DateOnly? AvailabilityDate { get; set; }
    public int? FormConfigVersion { get; set; }
    public long? ConvertedEmployeeId { get; set; }
    public DateTimeOffset? ConvertedAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>Append-only HR screening assessment. Corrections are recorded as a new row.</summary>
public sealed class ApplicationScreeningAssessment
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public int OverallRating { get; set; }
    public int QualificationMatch { get; set; }
    public int ExperienceMatch { get; set; }
    public int SalaryCompatibility { get; set; }
    public int AvailabilityAssessment { get; set; }
    public string? Strengths { get; set; }
    public string? Concerns { get; set; }
    public string? InternalComments { get; set; }
    public string? Recommendation { get; set; }
    public long AssessedByUserId { get; set; }
    public DateTimeOffset AssessedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed partial class JobOffer
{
    public long? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public bool SalaryOverride { get; set; }
    public string? OverrideReason { get; set; }
    public long? EmploymentTypeId { get; set; }
    public string SalaryFrequency { get; set; } = "MONTHLY";
    public int ProbationMonths { get; set; } = 3;
    public DateOnly? ContractEndDate { get; set; }
    public string OfferTemplateCode { get; set; } = "STANDARD_PERMANENT";
    public string? SpecialTerms { get; set; }
    public string? OfferPdfFileKey { get; set; }
    public string? OfferPdfFileName { get; set; }
    public string? OfferPdfChecksum { get; set; }
    public DateTimeOffset? OfferPdfUploadedAt { get; set; }
    public long? OfferPdfUploadedBy { get; set; }
    public string? SignedOfferPdfFileKey { get; set; }
    public string? SignedOfferPdfFileName { get; set; }
    public string? SignedOfferPdfChecksum { get; set; }
    public DateTimeOffset? SignedOfferPdfUploadedAt { get; set; }
    public long? SignedOfferPdfUploadedBy { get; set; }
    public string? SignedOfferPdfUploadedByKind { get; set; }
    public long? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public string? ReturnedReason { get; set; }
    public long? SentBy { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? TermsHash { get; set; }
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public string OfferNo { get; set; } = "";
    public DateOnly OfferDate { get; set; }
    public long PositionId { get; set; }
    public DateOnly? ProposedStartDate { get; set; }
    public decimal BasicSalary { get; set; }
    public long StatusId { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset? RejectedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ApprovalWorkflowDefinition
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string ProcessCode { get; set; } = "JOB_OFFER";
    public long? DepartmentId { get; set; }
    public string WorkflowName { get; set; } = "";
    public int VersionNo { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public DateOnly? EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ApprovalWorkflowStep
{
    public long Id { get; set; }
    public long WorkflowDefinitionId { get; set; }
    public int StepOrder { get; set; } = 1;
    public string StepName { get; set; } = "";
    public string ApproverSelectionMethod { get; set; } = "ROLE";
    public long? ApproverUserId { get; set; }
    public string? ApproverRoleCode { get; set; }
    public bool IsRequired { get; set; } = true;
    public decimal? MinSalaryThreshold { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ApprovalRequest
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string ProcessCode { get; set; } = "JOB_OFFER";
    public long EntityId { get; set; }
    public long ApplicationId { get; set; }
    public long? WorkflowDefinitionId { get; set; }
    public string WorkflowNameSnapshot { get; set; } = "";
    public int WorkflowVersionSnapshot { get; set; } = 1;
    public string Status { get; set; } = "PENDING";
    public int CurrentStepOrder { get; set; } = 1;
    public long SubmittedByUserId { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string TermsHashSnapshot { get; set; } = "";
    public string? CancellationReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ApprovalTask
{
    public long Id { get; set; }
    public long ApprovalRequestId { get; set; }
    public long OfferId { get; set; }
    public int StepOrder { get; set; } = 1;
    public string StepName { get; set; } = "";
    public string ApproverSelectionMethod { get; set; } = "ROLE";
    public long? AssignedUserId { get; set; }
    public string? AssignedRoleCode { get; set; }
    public bool IsRequired { get; set; } = true;
    public string Status { get; set; } = "PENDING";
    public long? DecidedByUserId { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionComment { get; set; }
    public long? ReassignedFromUserId { get; set; }
    public long? ReassignedByUserId { get; set; }
    public DateTimeOffset? ReassignedAt { get; set; }
    public string? ReassignReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class JobOfferDocumentVersion
{
    public long Id { get; set; }
    public long OfferId { get; set; }
    public long ApplicationId { get; set; }
    public int VersionNo { get; set; } = 1;
    public string TemplateCode { get; set; } = "STANDARD_PERMANENT";
    public string OfferNo { get; set; } = "";
    public string Subject { get; set; } = "";
    public string DocumentHtml { get; set; } = "";
    public string TermsSnapshotJson { get; set; } = "";
    public long? ApprovalRequestId { get; set; }
    public long? GeneratedByUserId { get; set; }
    public DateTimeOffset GeneratedAt { get; set; }
    public string? SentToEmail { get; set; }
    public long? EmailOutboxId { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? OfferPdfFileKey { get; set; }
    public string? OfferPdfFileName { get; set; }
    public string? OfferPdfChecksum { get; set; }
    public string? SignedOfferPdfFileKey { get; set; }
    public string? SignedOfferPdfFileName { get; set; }
    public string? SignedOfferPdfChecksum { get; set; }
    public DateTimeOffset? SignedOfferPdfUploadedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class CompanyOfferLetterTemplate
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Title { get; set; } = "";
    public string? EmploymentTypeLabel { get; set; }
    public string? Description { get; set; }
    public string VersionLabel { get; set; } = "v1.0";
    public string FileObjectKey { get; set; } = "";
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long FileSizeBytes { get; set; }
    public string Checksum { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
public sealed class ApplicantPersonalDetail
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public string FullName { get; set; } = "";
    public string? PreferredName { get; set; }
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
    public string? Address { get; set; }
    public string? AddressCity { get; set; }
    public string? AddressPostcode { get; set; }
    public string? AddressState { get; set; }
    public string? AddressCountry { get; set; }
    public string? PermanentAddress { get; set; }
    public string? PersonalEmail { get; set; }
    public string? MobileNo { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ApplicantEmergencyContact
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public string ContactName { get; set; } = "";
    public string Relationship { get; set; } = "";
    public long? RelationshipId { get; set; }
    public string ContactNo { get; set; } = "";
    public string? Email { get; set; }
    public bool IsPrimary { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ApplicantDependent
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public string FullName { get; set; } = "";
    public long? RelationshipId { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public byte[]? EncryptedIcOrPassport { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed partial class ApplicantFillUpForm
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public string Status { get; set; } = "FILLUP_INVITED";
    public int ProgressPercent { get; set; }
    public long? AssignedRecruiterUserId { get; set; }
    public long? LatestInvitationId { get; set; }
    public int CurrentSubmissionVersion { get; set; }
    public string? CorrectionReason { get; set; }
    public DateTimeOffset? InvitedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public DateTimeOffset? ReadyAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>Immutable, protected snapshot created for every candidate submission.</summary>
public sealed class ApplicantFillUpSubmission
{
    public long Id { get; set; }
    public long FillUpFormId { get; set; }
    public long ApplicationId { get; set; }
    public int VersionNo { get; set; }
    public byte[] ProtectedPayload { get; set; } = [];
    public DateTimeOffset SubmittedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ApplicantStatutoryInfo
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public byte[]? EncryptedEpfNo { get; set; }
    public byte[]? EncryptedSocsoNo { get; set; }
    public byte[]? EncryptedIncomeTaxNo { get; set; }
    public long? TaxResidencyId { get; set; }
    public long? BankId { get; set; }
    public string? AccountHolderName { get; set; }
    public byte[]? EncryptedBankAccountNo { get; set; }
    public string? BankAccountNoLast4 { get; set; }
    public DateTimeOffset? PrehireSubmittedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ApplicantDeclaration
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public bool CriminalRecordDeclaration { get; set; }
    public bool MedicalCheckupDeclaration { get; set; }
    public string? HealthNotes { get; set; }
    public bool DataConsent { get; set; }
    public string? PrivacyNoticeVersion { get; set; }
    public string? SubmittedIpAddress { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ApplicantEducation
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public long EducationLevelId { get; set; }
    public string Institution { get; set; } = "";
    public string? FieldOfStudy { get; set; }
    public string? GradeOrCgpa { get; set; }
    public int? StartYear { get; set; }
    public int? EndYear { get; set; }
    public string? HonorsAwards { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ApplicantEmploymentHistory
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public string CompanyName { get; set; } = "";
    public string Position { get; set; } = "";
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public decimal? CommencingSalary { get; set; }
    public decimal? LastSalary { get; set; }
    public string? ReasonForLeaving { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ApplicantReference
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public string RefereeName { get; set; } = "";
    public string? Relationship { get; set; }
    public string? ContactNo { get; set; }
    public string? Email { get; set; }
    public string? CompanyName { get; set; }
    public string? Occupation { get; set; }
    public int? YearsKnown { get; set; }
    public bool ConsentObtained { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed partial class ApplicationInterview
{
    public DateOnly? DecisionDueDate { get; set; }
    public DateTimeOffset? FeedbackLockedAt { get; set; }
    public int CalendarSequence { get; set; }
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public int RoundNo { get; set; }
    public DateTimeOffset ScheduledStart { get; set; }
    public DateTimeOffset ScheduledEnd { get; set; }
    public long? InterviewTypeId { get; set; }
    public string? Location { get; set; }
    public string? MeetingUrl { get; set; }
    public long? StatusId { get; set; }
    public long? OutcomeId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeeEducation
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public long? SourceApplicantEducationId { get; set; }
    public long EducationLevelId { get; set; }
    public string Institution { get; set; } = "";
    public string? FieldOfStudy { get; set; }
    public string? GradeOrCgpa { get; set; }
    public int? StartYear { get; set; }
    public int? EndYear { get; set; }
    public string? HonorsAwards { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeeEmploymentHistory
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public long? SourceApplicantEmploymentHistoryId { get; set; }
    public string CompanyName { get; set; } = "";
    public string Position { get; set; } = "";
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public decimal? CommencingSalary { get; set; }
    public decimal? LastSalary { get; set; }
    public string? ReasonForLeaving { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class EmployeeSalaryHistory
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public decimal BasicSalary { get; set; }
    public long SalaryTypeId { get; set; }
    public long? SalaryChangeReasonId { get; set; }
    public string CurrencyCode { get; set; } = "MYR";
    public long? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public string? Remarks { get; set; }
}
