using System.ComponentModel.DataAnnotations;
namespace HrmsLogin.Models;

public sealed class FeedbackRound
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long CycleId { get; set; }
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(10)] public string Kind { get; set; } = "360";
    [MaxLength(20)] public string State { get; set; } = "DRAFT";
    public DateOnly DueDate { get; set; }
    [MaxLength(60000)] public string QuestionsJson { get; set; } = "[]";
    public long CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public byte[] RowVersion { get; set; } = [];
}
public sealed class FeedbackAssignment
{
    public long Id { get; set; }
    public long RoundId { get; set; }
    public long EmployeeId { get; set; }
    public long ReviewerId { get; set; }
    [MaxLength(20)] public string Perspective { get; set; } = "PEER";
    public string AnswersJson { get; set; } = "[]";
    public DateTimeOffset? SavedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public long? SubmittedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
public sealed class FeedbackSummary
{
    public long Id { get; set; }
    public long RoundId { get; set; }
    public long EmployeeId { get; set; }
    public string RatingsJson { get; set; } = "[]";
    [MaxLength(4000)] public string Strengths { get; set; } = "";
    [MaxLength(4000)] public string Development { get; set; } = "";
    public DateTimeOffset? ReleasedAt { get; set; }
    public long? ReleasedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
