namespace HrmsLogin.Models;

public sealed partial class ApplicationInterview
{
    public long? ScorecardTemplateId { get; set; }
    public string? CriteriaJson { get; set; }
    public string? InterviewMode { get; set; }
    public string? SchedulingNotes { get; set; }
    public DateTimeOffset? EvaluationsReleasedAt { get; set; }
    public long? EvaluationsReleasedBy { get; set; }
    public DateTimeOffset? OnHoldAt { get; set; }
}

public sealed class InterviewScorecardTemplate
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Name { get; set; } = "";
    public long? PositionId { get; set; }
    public long? VacancyId { get; set; }
    public int? RoundNo { get; set; }
    public bool IsActive { get; set; } = true;
    public string CriteriaJson { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class InterviewFeedbackRevision
{
    public long Id { get; set; }
    public long FeedbackId { get; set; }
    public int Revision { get; set; }
    public byte[] SubmissionCiphertext { get; set; } = [];
    public string Reason { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
}

public sealed class InterviewEvent
{
    public long Id { get; set; }
    public long InterviewId { get; set; }
    public string Action { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
}
