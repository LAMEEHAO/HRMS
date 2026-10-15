namespace HrmsLogin.Models;

public sealed class RecruitmentStatusHistory
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public long? OfferId { get; set; }
    public string OldStatus { get; set; } = "";
    public string NewStatus { get; set; } = "";
    public string? Reason { get; set; }
    public string ActorKind { get; set; } = "HR";
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed partial class JobRequisition
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string RequisitionNo { get; set; } = "";
    public long? DepartmentId { get; set; }
    public long? PositionId { get; set; }
    public long? RequestedByEmployeeId { get; set; }
    public int Headcount { get; set; }
    public long? ReasonId { get; set; }
    public string Justification { get; set; } = "";
    public DateOnly? TargetStartDate { get; set; }
    public long StatusId { get; set; }
    public int ApprovalLevels { get; set; } = 1;
    public long? FirstApproverId { get; set; }
    public long? SecondApproverId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class JobRequisitionApproval
{
    public long Id { get; set; }
    public long RequisitionId { get; set; }
    public int LevelNo { get; set; }
    public long ApproverUserId { get; set; }
    public string Decision { get; set; } = "";
    public string? Comment { get; set; }
    public DateTimeOffset DecidedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class JobPosting
{
    public long Id { get; set; }
    public long VacancyId { get; set; }
    public long PlatformId { get; set; }
    public string? AdUrl { get; set; }
    public DateOnly PostedDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public string Status { get; set; } = "ACTIVE";
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class InterviewFeedback
{
    public long Id { get; set; }
    public long InterviewId { get; set; }
    public long InterviewerEmployeeId { get; set; }
    // Legacy overall ratings are retained. Structured scorecards use WeightedScore.
    public int? OverallScore { get; set; }
    public long? RecommendationId { get; set; }
    public decimal? WeightedScore { get; set; }
    public string? ScoresJson { get; set; }
    public int Revision { get; set; }
    public string? Strengths { get; set; }
    public string? Concerns { get; set; }
    public string? Comments { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ApplicationDecision
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public long? InterviewId { get; set; }
    public long DecisionId { get; set; }
    public string? Reason { get; set; }
    public long DecidedByUserId { get; set; }
    public DateTimeOffset DecidedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ApplicationInvitation
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public long? OfferId { get; set; }
    public string Purpose { get; set; } = "";
    public byte[] TokenHash { get; set; } = [];
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? LastSentAt { get; set; }
    public byte[]? DraftCiphertext { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class RecruitmentEmail
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? ApplicationId { get; set; }
    public string TemplateCode { get; set; } = "";
    public byte[] Payload { get; set; } = [];
    public string Status { get; set; } = "PENDING";
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string DeduplicationKey { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class ApplicationInterviewer
{
    public DateTimeOffset? WaivedAt { get; set; }
    public long? WaivedBy { get; set; }
    public string? WaiverReason { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public long? CreatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public long Id { get; set; }
    public long InterviewId { get; set; }
    public long? InterviewerEmployeeId { get; set; }
    public long? InterviewerUserId { get; set; }
    public bool IsLeadInterviewer { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
public sealed class ApplicantDocument
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public long? DocumentTypeId { get; set; }
    public string FileObjectKey { get; set; } = "";
    public string? Metadata { get; set; }
    public string? Checksum { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class OnboardingStageDefinition
{
    public long Id { get; set; }
    public long? CompanyId { get; set; }
    public string StageCode { get; set; } = "";
    public string StageName { get; set; } = "";
    public string? Description { get; set; }
    public int Sequence { get; set; } = 1;
    public bool IsFinalStage { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class OnboardingTaskTemplate
{
    public long Id { get; set; }
    public long? CompanyId { get; set; }
    public long StageDefinitionId { get; set; }
    public string TaskCode { get; set; } = "";
    public string TaskName { get; set; } = "";
    public string? Description { get; set; }
    public string Category { get; set; } = "General";
    public string OwnerRole { get; set; } = "HR";
    public bool IsRequired { get; set; } = true;
    public int RelativeDueDays { get; set; }
    public int Sequence { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class OnboardingTask
{
    public long Id { get; set; }
    public long OnboardingCaseId { get; set; }
    public long? StageDefinitionId { get; set; }
    public string TaskCode { get; set; } = "";
    public string TaskName { get; set; } = "";
    public string? Description { get; set; }
    public string? Category { get; set; }
    public int Sequence { get; set; } = 1;
    public long? AssignedToUserId { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public long? StatusId { get; set; }
    public bool IsRequired { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class RecruitmentStoredFile
{
    public string FileKey { get; set; } = "";
    public byte[] FileData { get; set; } = [];
    public string ContentType { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Checksum { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}
