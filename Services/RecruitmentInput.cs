using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace HrmsLogin.Services;

public sealed class RecruitmentInput
{
    public long? RequisitionId { get; set; }
    public long? VacancyBranchId { get; set; }
    public long? VacancyEmploymentTypeId { get; set; }
    public decimal? SalaryMinimum { get; set; }
    public decimal? SalaryMaximum { get; set; }
    [StringLength(4000)] public string? Requirements { get; set; }
    [StringLength(2000)] public string? Reason { get; set; }
    [StringLength(2000)] public string? OverrideReason { get; set; }
    public bool AcknowledgeRecruitmentDuplicate { get; set; }
    public bool ConfirmVacancyClosure { get; set; }
    public List<long> InterviewerIds { get; set; } = [];
    public long? LeadInterviewerId { get; set; }
    public bool AcknowledgeInterviewClash { get; set; }
    public bool AllowRoundSkip { get; set; }
    public bool Reopen { get; set; }
    [StringLength(2000)] public string? PublicSummary { get; set; }
    [StringLength(4000)] public string? PublicBenefits { get; set; }
    public bool ShowSalaryOnCareerPage { get; set; }
    public string? PublicSlug { get; set; }
    public long? Id { get; set; }
    public string? RowVersion { get; set; }
    public long PositionId { get; set; }
    public long VacancyId { get; set; }
    public long ApplicationId { get; set; }
    [StringLength(200)] public string? Title { get; set; }
    [StringLength(4000)] public string? Description { get; set; }
    public int Openings { get; set; } = 1;
    public DateOnly OpeningDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateOnly? ClosingDate { get; set; }
    public DateOnly? TargetStartDate { get; set; }
    public long? HiringManagerId { get; set; }
    public string Status { get; set; } = "";
    [StringLength(200)] public string? FullName { get; set; }
    [StringLength(200)] public string? PreferredName { get; set; }
    [StringLength(100)] public string? IdentityNumber { get; set; }
    [StringLength(100)] public string? PassportNumber { get; set; }
    [StringLength(100)] public string? OldIdentityCardNo { get; set; }
    [StringLength(100)] public string? PlaceOfBirth { get; set; }
    public int? Age { get; set; }
    public DateOnly? PassportExpiryDate { get; set; }
    [StringLength(100)] public string? WorkPassType { get; set; }
    public DateOnly? WorkPassExpiryDate { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public long? GenderId { get; set; }
    public long? RaceId { get; set; }
    public long? ReligionId { get; set; }
    public long? NationalityId { get; set; }
    public long? MaritalStatusId { get; set; }
    [StringLength(500)] public string? Address { get; set; }
    [StringLength(500)] public string? PermanentAddress { get; set; }
    [StringLength(500)] public string? CorrespondenceAddress { get; set; }
    [StringLength(20)] public string? CorrespondencePostcode { get; set; }
    [StringLength(100)] public string? AddressCity { get; set; }
    [StringLength(20)] public string? AddressPostcode { get; set; }
    [StringLength(100)] public string? AddressState { get; set; }
    [StringLength(100)] public string? AddressCountry { get; set; } = "Malaysia";
    [EmailAddress, StringLength(320)] public string? PersonalEmail { get; set; }
    [Phone, StringLength(50)] public string? MobileNo { get; set; }
    [Phone, StringLength(50)] public string? HomePhone { get; set; }
    public long? SourceId { get; set; }
    [StringLength(100)] public string? VacancySource { get; set; }
    [StringLength(200)] public string? VacancySourceOther { get; set; }
    public decimal? ExpectedSalary { get; set; }
    public int? NoticePeriodDays { get; set; }
    public DateOnly? AvailabilityDate { get; set; }
    [StringLength(4000)] public string? Skills { get; set; }
    [StringLength(4000)] public string? Certifications { get; set; }
    [StringLength(4000)] public string? Qualifications { get; set; }
    [StringLength(2000)] public string? Languages { get; set; }
    [StringLength(2000)] public string? CoverNote { get; set; }
    [StringLength(100)] public string? EpfNo { get; set; }
    [StringLength(100)] public string? SocsoNo { get; set; }
    [StringLength(100)] public string? IncomeTaxNo { get; set; }
    public long? TaxResidencyId { get; set; }
    [StringLength(100)] public string? BankName { get; set; }
    public long? BankId { get; set; }
    [StringLength(200)] public string? BankAccountHolderName { get; set; }
    [StringLength(60)] public string? BankAccountNumber { get; set; }
    public bool DataConsent { get; set; }
    public bool InformationDeclaration { get; set; }
    // Stored inside the existing protected draft/submission JSON, not new DB columns.
    public PreInterviewInput? PreInterview { get; set; }
    public TechnicalRatingsInput TechnicalRatings { get; set; } = new();
    public List<FamilyMemberInput> FamilyMembers { get; set; } = [];
    public List<ProfessionalMembershipInput> ProfessionalMemberships { get; set; } = [];
    public bool? CurrentlyPursuingCourse { get; set; }
    [StringLength(1000)] public string? PursuingCourseDetails { get; set; }
    [StringLength(2000)] public string? AcademicHonors { get; set; }
    public CurrentEmploymentDetailInput CurrentEmployment { get; set; } = new();
    public CandidateHealthInput Health { get; set; } = new();
    public List<CandidateLanguageProficiencyInput> LanguagesProficiency { get; set; } = [];
    public CandidateOtherInfoInput OtherInfo { get; set; } = new();
    [StringLength(50)] public string? PrivacyNoticeVersion { get; set; }
    public List<EducationInput> Education { get; set; } = [];
    public List<EmploymentInput> Employment { get; set; } = [];
    public List<RefereeInput> References { get; set; } = [];
    public List<EmergencyContactInput> EmergencyContacts { get; set; } = [];
    public List<DependantInput> Dependants { get; set; } = [];
    public int RoundNo { get; set; } = 1;
    public long? ScorecardTemplateId { get; set; }
    public string? InterviewMode { get; set; }
    [StringLength(2000)] public string? SchedulingNotes { get; set; }
    public DateTimeOffset ScheduledStart { get; set; } = DateTimeOffset.Now.AddDays(1);
    public DateTimeOffset ScheduledEnd { get; set; } = DateTimeOffset.Now.AddDays(1).AddHours(1);
    public long? InterviewTypeId { get; set; }
    public long? OutcomeId { get; set; }
    [StringLength(300)] public string? Location { get; set; }
    [Url, StringLength(1000)] public string? MeetingUrl { get; set; }
    public DateOnly OfferDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateOnly? ProposedStartDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public DateOnly? ContractEndDate { get; set; }
    public decimal BasicSalary { get; set; }
    [StringLength(30)] public string SalaryFrequency { get; set; } = "MONTHLY";
    [StringLength(60)] public string OfferTemplateCode { get; set; } = "UPLOADED_PDF";
    [StringLength(2000)] public string? SpecialTerms { get; set; }
    [StringLength(30)] public string? OfferAction { get; set; }
    [StringLength(100)] public string? OfferPdfFileKey { get; set; }
    [StringLength(255)] public string? OfferPdfFileName { get; set; }
    [StringLength(64)] public string? OfferPdfChecksum { get; set; }
    public long BranchId { get; set; }
    public long? SuperiorId { get; set; }
    public long EmploymentTypeId { get; set; }
    [Range(0,24)] public int ProbationMonths { get; set; } = 3;
    public bool AcknowledgeDuplicate { get; set; }
    [StringLength(1024)] public string? DuplicateAcknowledgementToken { get; set; }
    [EmailAddress, StringLength(320)] public string? LoginEmail { get; set; }
    public long? UserGroupId { get; set; }
}

[ValidateNever]
public sealed class OfferApprovalDecisionInput
{
    public long OfferId { get; set; }
    public string? RowVersion { get; set; }
    [Required, StringLength(40)] public string Decision { get; set; } = "APPROVE";
    [StringLength(2000)] public string? Comment { get; set; }
}

[ValidateNever]
public sealed class OfferApprovalReassignInput
{
    public long OfferId { get; set; }
    public long TaskId { get; set; }
    public long NewApproverUserId { get; set; }
    [StringLength(2000)] public string? Reason { get; set; } = "";
}

[ValidateNever]
public sealed class OfferWorkflowConfigInput
{
    public long? Id { get; set; }
    public long? DepartmentId { get; set; }
    [Required, StringLength(200)] public string WorkflowName { get; set; } = "Company Job Offer Approval";
    public bool IsActive { get; set; } = true;
    public DateOnly? EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public List<OfferWorkflowStepInput> Steps { get; set; } = [];
}

[ValidateNever]
public sealed class OfferWorkflowStepInput
{
    public int StepOrder { get; set; } = 1;
    [Required, StringLength(200)] public string StepName { get; set; } = "";
    [Required, StringLength(40)] public string ApproverSelectionMethod { get; set; } = "ROLE";
    public long? ApproverUserId { get; set; }
    [StringLength(100)] public string? ApproverRoleCode { get; set; }
    public bool IsRequired { get; set; }
    public decimal? MinSalaryThreshold { get; set; }
}

[ValidateNever]
public sealed class FillUpActionInput
{
    public long FormId { get; set; }
    public string? RowVersion { get; set; }
    [StringLength(30)] public string Action { get; set; } = "";
    [StringLength(2000)] public string? Reason { get; set; }
}

[ValidateNever]
public sealed class ScreeningActionInput
{
    public long ApplicationId { get; set; }
    public string? RowVersion { get; set; }
    [StringLength(30)] public string Action { get; set; } = "";
    [StringLength(2000)] public string? Reason { get; set; }
    public bool SendCandidateEmail { get; set; }
    [Range(1,5)] public int OverallRating { get; set; } = 3;
    [Range(1,5)] public int QualificationMatch { get; set; } = 3;
    [Range(1,5)] public int ExperienceMatch { get; set; } = 3;
    [Range(1,5)] public int SalaryCompatibility { get; set; } = 3;
    [Range(1,5)] public int AvailabilityAssessment { get; set; } = 3;
    [StringLength(2000)] public string? Strengths { get; set; }
    [StringLength(2000)] public string? Concerns { get; set; }
    [StringLength(2000)] public string? InternalComments { get; set; }
    [StringLength(100)] public string? Recommendation { get; set; }
}
public sealed class EducationInput
{
    public long? Id { get; set; }
    public long EducationLevelId { get; set; }
    [StringLength(300)] public string? Institution { get; set; }
    [StringLength(300)] public string? FieldOfStudy { get; set; }
    [StringLength(50)] public string? GradeOrCgpa { get; set; }
    public int? StartYear { get; set; }
    public int? EndYear { get; set; }
    [StringLength(2000)] public string? HonorsAwards { get; set; }
}
public sealed class EmploymentInput
{
    public long? Id { get; set; }
    [StringLength(300)] public string? CompanyName { get; set; }
    [StringLength(200)] public string? Position { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public decimal? LastSalary { get; set; }
    public decimal? CommencingSalary { get; set; }
    [StringLength(50)] public string? JoinedMonthYear { get; set; }
    [StringLength(50)] public string? LeftMonthYear { get; set; }
    [StringLength(500)] public string? ReasonForLeaving { get; set; }
}
public sealed class RefereeInput
{
    public long? Id { get; set; }
    [StringLength(200)] public string? RefereeName { get; set; }
    [StringLength(100)] public string? Relationship { get; set; }
    [Phone, StringLength(50)] public string? ContactNo { get; set; }
    [EmailAddress, StringLength(320)] public string? Email { get; set; }
    [StringLength(300)] public string? CompanyName { get; set; }
    [StringLength(200)] public string? Occupation { get; set; }
    public int? YearsKnown { get; set; }
    public bool ConsentObtained { get; set; }
}

public sealed class TechnicalRatingsInput
{
    [Range(1, 10)] public int? Programming { get; set; }
    [Range(1, 10)] public int? DatabaseProgramming { get; set; }
    [Range(1, 10)] public int? MobileAppProgramming { get; set; }
    [Range(1, 10)] public int? CrystalReportDesign { get; set; }
    [Range(1, 10)] public int? OvertimeTolerance { get; set; }
}

public sealed class FamilyMemberInput
{
    [StringLength(50)] public string MemberType { get; set; } = "";
    [StringLength(200)] public string? Name { get; set; }
    [StringLength(20)] public string? Gender { get; set; }
    public int? Age { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    [StringLength(200)] public string? Occupation { get; set; }
    [StringLength(200)] public string? Employer { get; set; }
}

public sealed class ProfessionalMembershipInput
{
    [StringLength(300)] public string? Institution { get; set; }
    [StringLength(200)] public string? GradeOfMembership { get; set; }
    [StringLength(50)] public string? DateJoined { get; set; }
}

public sealed class CurrentEmploymentDetailInput
{
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    [StringLength(200)] public string? CurrentPosition { get; set; }
    [StringLength(200)] public string? CommencingPosition { get; set; }
    [StringLength(300)] public string? OrganizationName { get; set; }
    public decimal? BasicSalary { get; set; }
    public decimal? Allowance { get; set; }
    [StringLength(50)] public string? LastBonusMonths { get; set; }
    public bool IsPermanent { get; set; } = true;
    public int? ContractDurationMonths { get; set; }
    [StringLength(200)] public string? ReportingTo { get; set; }
    public int? EmployeesSupervised { get; set; }
    [StringLength(1000)] public string? ReasonForLeaving { get; set; }
    [StringLength(2000)] public string? Responsibilities { get; set; }
    public bool ObjectionToContactPresentEmployer { get; set; }
    [StringLength(300)] public string? ContactPersonAndNo { get; set; }
}

public sealed class CandidateHealthInput
{
    [StringLength(50)] public string StateOfHealth { get; set; } = "Good";
    public bool HasMajorIllness { get; set; }
    [StringLength(1000)] public string? MajorIllnessDetails { get; set; }
    public bool HasHospitalisation { get; set; }
    [StringLength(1000)] public string? HospitalisationDetails { get; set; }
    public bool HasPerpetualIllness { get; set; }
    public bool IsPregnant { get; set; }
    [StringLength(1000)] public string? SportsHobbies { get; set; }
}

public sealed class CandidateLanguageProficiencyInput
{
    [StringLength(100)] public string Language { get; set; } = "";
    [Range(1, 5)] public int WrittenRating { get; set; } = 3;
    [Range(1, 5)] public int SpokenRating { get; set; } = 3;
}

public sealed class CompanyRelativeInput
{
    [StringLength(200)] public string? Name { get; set; }
    [StringLength(200)] public string? Designation { get; set; }
    [StringLength(100)] public string? Relationship { get; set; }
}

public sealed class CompanyDirectorshipInput
{
    [StringLength(300)] public string? CompanyName { get; set; }
    [StringLength(200)] public string? Occupation { get; set; }
    [StringLength(50)] public string? DateOfAppointment { get; set; }
    [StringLength(100)] public string? TotalSharesHeld { get; set; }
    [StringLength(500)] public string? Remark { get; set; }
}

public sealed class CandidateOtherInfoInput
{
    public bool HasIrCases { get; set; }
    [StringLength(1000)] public string? IrCaseDetails { get; set; }
    public bool AppliedOrWorkedHereBefore { get; set; }
    [StringLength(200)] public string? PreviousPosition { get; set; }
    [StringLength(100)] public string? PreviousPeriodEmployed { get; set; }
    public bool HasRelativesInCompany { get; set; }
    public List<CompanyRelativeInput> Relatives { get; set; } = [];
    public List<CompanyDirectorshipInput> Directorships { get; set; } = [];
}

public sealed class EmergencyContactInput
{
    public long? Id { get; set; }
    [StringLength(200)] public string? ContactName { get; set; }
    [StringLength(100)] public string? Relationship { get; set; }
    public long? RelationshipId { get; set; }
    [Phone, StringLength(50)] public string? ContactNo { get; set; }
    [EmailAddress, StringLength(320)] public string? Email { get; set; }
    public bool IsPrimary { get; set; }
}

public sealed class DependantInput
{
    public long? Id { get; set; }
    [StringLength(200)] public string? FullName { get; set; }
    public long? RelationshipId { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    [StringLength(100)] public string? IcOrPassport { get; set; }
}

public sealed class PublicApplicationInput
{
    [StringLength(200), Required] public string? FullName { get; set; }
    [EmailAddress, StringLength(320), Required] public string? PersonalEmail { get; set; }
    [Phone, StringLength(50), Required] public string? MobileNo { get; set; }
    [StringLength(500)] public string? Address { get; set; }
    [StringLength(100)] public string? AddressCity { get; set; }
    [StringLength(20)] public string? AddressPostcode { get; set; }
    [StringLength(100)] public string? AddressState { get; set; }
    [StringLength(100)] public string? AddressCountry { get; set; } = "Malaysia";
    public long? SourceId { get; set; }
    public decimal? ExpectedSalary { get; set; }
    public int? NoticePeriodDays { get; set; }
    [StringLength(2000)] public string? CoverNote { get; set; }
    public bool DataConsent { get; set; }
    [StringLength(50)] public string PrivacyNoticeVersion { get; set; } = "RECRUITMENT_V1";

    public RecruitmentInput ToRecruitmentInput() => new()
    {
        FullName = FullName,
        PersonalEmail = PersonalEmail,
        MobileNo = MobileNo,
        Address = Address,
        AddressCity = AddressCity,
        AddressPostcode = AddressPostcode,
        AddressState = AddressState,
        AddressCountry = AddressCountry,
        SourceId = SourceId,
        ExpectedSalary = ExpectedSalary,
        NoticePeriodDays = NoticePeriodDays,
        CoverNote = CoverNote,
        DataConsent = DataConsent,
        PrivacyNoticeVersion = PrivacyNoticeVersion
    };
}

[ValidateNever]
public sealed class ApplicationDecisionInput
{
    public long ApplicationId { get; set; }
    public string? RowVersion { get; set; }
    public string Action { get; set; } = "OFFER";
    [StringLength(2000), Required] public string? Notes { get; set; }
    public bool SendRejectionEmail { get; set; }

    public RecruitmentWorkflowInput ToWorkflowInput() => new()
    {
        ApplicationId = ApplicationId,
        RowVersion = RowVersion,
        Action = Action,
        Notes = Notes,
        SendRejectionEmail = SendRejectionEmail
    };
}
