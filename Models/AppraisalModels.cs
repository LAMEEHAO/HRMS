using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models;

public sealed class AppraisalCycle
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    [MaxLength(100)] public string CycleCode { get; set; } = "";
    [MaxLength(200)] public string CycleName { get; set; } = "";
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public long StatusId { get; set; }
    public bool IsActive { get; set; } = true;
    public int WorkflowVersion { get; set; } = 1;
    [MaxLength(30)] public string WorkflowState { get; set; } = "LEGACY";
    public long? TemplateVersionId { get; set; }
    public string? CycleManagersJson { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public IReadOnlyList<long> CycleManagerIds => CycleManagersJson == null ? [] :
        System.Text.Json.JsonSerializer.Deserialize<long[]>(CycleManagersJson) ?? [];

    public bool CanOpenAs(long userId)
    {
        if (CycleManagersJson == null) return true;
        var managers = CycleManagerIds;
        return managers.Count == 0 ? CreatedBy == userId : managers.Contains(userId);
    }
    public DateOnly? GoalsDue { get; set; }
    public DateOnly? SelfDue { get; set; }
    public DateOnly? ManagerDue { get; set; }
    public DateOnly? FinalizationDue { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class AppraisalForm
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    [MaxLength(100)] public string FormCode { get; set; } = "";
    [MaxLength(200)] public string FormName { get; set; } = "";
    [MaxLength(1000)] public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class AppraisalFormVersion
{
    public long Id { get; set; }
    public long AppraisalFormId { get; set; }
    public int VersionNo { get; set; }
    [MaxLength(200)] public string VersionName { get; set; } = "";
    public long StatusId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public long? PublishedBy { get; set; }
    public bool IsImmutable { get; set; }
    public int ScoringVersion { get; set; } = 1;
    public bool IsRetired { get; set; }
    public string? ScoringPolicyJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class AppraisalCriterion
{
    public long Id { get; set; }
    public long FormVersionId { get; set; }
    [MaxLength(100)] public string CriterionCode { get; set; } = "";
    [MaxLength(200)] public string CriterionName { get; set; } = "";
    [MaxLength(1000)] public string? Description { get; set; }
    public int DisplayOrder { get; set; }
    public decimal WeightPercentage { get; set; }
    public decimal MinScore { get; set; }
    public decimal MaxScore { get; set; }
    public bool IsRequired { get; set; } = true;
    public long? SectionId { get; set; }
    [MaxLength(20)] public string CriterionKind { get; set; } = "RATING";
    [MaxLength(2000)] public string? RatingGuidance { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class Appraisal
{
    public long Id { get; set; }
    public long AppraisalCycleId { get; set; }
    public long EmployeeId { get; set; }
    public long FormVersionId { get; set; }
    public long SupervisorId { get; set; }
    public long StatusId { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? SupervisorSubmittedAt { get; set; }
    public DateTimeOffset? HrReviewedAt { get; set; }
    public decimal? TotalScore { get; set; }
    public long? FinalRatingId { get; set; }
    public string? EmployeeComments { get; set; }
    public string? SupervisorComments { get; set; }
    public string? HrComments { get; set; }
    public int WorkflowVersion { get; set; } = 1;
    [MaxLength(30)] public string WorkflowState { get; set; } = "LEGACY";
    public int ReviewRevision { get; set; } = 1;
    public long? GoalAgreementId { get; set; }
    public DateTimeOffset? SelfSubmittedAt { get; set; }
    public long? ManagerSubmittedBy { get; set; }
    public long? AssignedHrEmployeeId { get; set; }
    public long? FinalizedBy { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    [MaxLength(8000)] public string? FinalFeedback { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class AppraisalScore
{
    public long Id { get; set; }
    public long AppraisalId { get; set; }
    public long CriterionId { get; set; }
    public decimal Score { get; set; }
    public decimal WeightedScore { get; set; }
    public string? EmployeeComments { get; set; }
    public string? SupervisorComments { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class AppraisalStatusHistory
{
    public long Id { get; set; }
    public long AppraisalId { get; set; }
    public long? OldStatusId { get; set; }
    public long NewStatusId { get; set; }
    public long? ChangedBy { get; set; }
    public DateTimeOffset ChangedAt { get; set; } = DateTimeOffset.UtcNow;
    [MaxLength(1000)] public string? Remarks { get; set; }
}

public sealed class AppraisalFormSection
{
    public long Id { get; set; }
    public long FormVersionId { get; set; }
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "RATING";
    public decimal Weight { get; set; }
    public int DisplayOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class AppraisalGoal
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long CycleId { get; set; }
    [MaxLength(20)] public string Kind { get; set; } = "EMPLOYEE";
    public long OwnerEmployeeId { get; set; }
    public long? BranchId { get; set; }
    public long? AppraisalId { get; set; }
    public long? CurrentVersionId { get; set; }
    public long? PublishedVersionId { get; set; }
    public decimal? ProgressActual { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class AppraisalGoalAgreement
{
    public long Id { get; set; }
    public long AppraisalId { get; set; }
    public int Revision { get; set; }
    [MaxLength(20)] public string State { get; set; } = "DRAFT";
    public long? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public long? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    [MaxLength(1000)] public string? Reason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class AppraisalGoalVersion
{
    public long Id { get; set; }
    public long GoalId { get; set; }
    public int VersionNo { get; set; }
    public long? AgreementId { get; set; }
    public long? SectionId { get; set; }
    public long? ParentVersionId { get; set; }
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(2000)] public string? Description { get; set; }
    [MaxLength(20)] public string Direction { get; set; } = "HIGHER";
    [MaxLength(50)] public string Unit { get; set; } = "";
    [MaxLength(10)] public string RollupMode { get; set; } = "MANUAL";
    public decimal Target { get; set; }
    public decimal Weight { get; set; }
    public bool IsRequired { get; set; } = true;
    public DateOnly DueDate { get; set; }
    public bool IsPublished { get; set; }
    public bool IsRemoved { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class AppraisalReviewInput
{
    public long Id { get; set; }
    public long AppraisalId { get; set; }
    public int Revision { get; set; }
    [MaxLength(10)] public string Phase { get; set; } = "SELF";
    public long? CriterionId { get; set; }
    public long? GoalVersionId { get; set; }
    public decimal? Value { get; set; }
    public bool NotApplicable { get; set; }
    [MaxLength(1000)] public string? NotApplicableReason { get; set; }
    [MaxLength(8000)] public string? Comments { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class AppraisalReviewVersion
{
    public bool RequiresRelease { get; set; }
    public long Id { get; set; }
    public long AppraisalId { get; set; }
    public int Revision { get; set; }
    [MaxLength(30)] public string Kind { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    public Guid OperationId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public long CreatedBy { get; set; }
}


// Historical HR actions remain read-only in this release; no payroll or position writes.
public sealed class AppraisalHrAction
{
    public long Id { get; set; }
    public long AppraisalId { get; set; }
    public long ActionTypeId { get; set; }
    public long ActionStatusId { get; set; }
    public DateOnly? EffectiveDate { get; set; }
    public decimal? PreviousSalary { get; set; }
    public decimal? NewSalary { get; set; }
    public long? PreviousPositionId { get; set; }
    public long? NewPositionId { get; set; }
    public long? PreviousJobGradeId { get; set; }
    public long? NewJobGradeId { get; set; }
    public string? Remarks { get; set; }
    public long? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class AppraisalKpiMeasurement
{
    public long Id { get; set; }
    public long GoalVersionId { get; set; }
    public decimal? Actual { get; set; }
    public decimal? Numerator { get; set; }
    public decimal? Denominator { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public long RecordedBy { get; set; }
}
