using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace HrmsLogin.Models;

[Table("appraisal_tasks", Schema = "dbo")]
public sealed class AppraisalTask
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long EmployeeId { get; set; }
    public long? AssignerId { get; set; }
    public long? CycleId { get; set; }
    public long? GoalId { get; set; }
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(8000)] public string Description { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "TODO";
    [MaxLength(12)] public string Priority { get; set; } = "NORMAL";
    public DateOnly StartDate { get; set; }
    public DateOnly OriginalDue { get; set; }
    public DateOnly DueDate { get; set; }
    public long CreatedBy { get; set; }
    public Guid RequestId { get; set; }
    public int Occurrence { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public int Weight { get; set; } = 1;
    public int? Quality { get; set; }
    public DateTimeOffset? FirstSubmittedAt { get; set; }
    public bool? SubmittedOnTime { get; set; }
    public Guid? SeriesId { get; set; }
    public bool DueSoonSent { get; set; }
    public bool OverdueSent { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
    public List<AppraisalTaskFile> Files { get; set; } = [];
    public List<AppraisalTaskComment> Comments { get; set; } = [];
}

[Table("appraisal_task_files", Schema = "dbo")]
public sealed class AppraisalTaskFile
{
    public long Id { get; set; }
    public long AppraisalTaskId { get; set; }
    [MaxLength(150)] public string Name { get; set; } = "";
    public bool Submission { get; set; }
    [JsonIgnore] public byte[] Data { get; set; } = [];
}

[Table("appraisal_task_comments", Schema = "dbo")]
public sealed class AppraisalTaskComment
{
    public long Id { get; set; }
    public long AppraisalTaskId { get; set; }
    public long AuthorId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    [MaxLength(4000)] public string Text { get; set; } = "";
}

[Table("appraisal_task_policies", Schema = "dbo")]
public sealed class AppraisalTaskPolicy
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)] public long CycleId { get; set; }
    public int Completion { get; set; } = 40;
    public int OnTime { get; set; } = 30;
    public int Quality { get; set; } = 30;
    public int Contribution { get; set; }
    [Timestamp] public byte[] Version { get; set; } = [];
}
