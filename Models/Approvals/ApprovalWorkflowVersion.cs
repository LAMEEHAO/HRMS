using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models.Approvals;

public sealed class ApprovalWorkflowVersion
{
    public long Id { get; set; }

    public long ApprovalWorkflowId { get; set; }

    public int VersionNumber { get; set; }

    public ApprovalWorkflowVersionStatus Status { get; set; } = ApprovalWorkflowVersionStatus.Draft;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public long? CreatedByEmployeeId { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public long? PublishedByEmployeeId { get; set; }

    [Timestamp]
    public byte[] RowVersion { get; set; } = [];

    public ApprovalWorkflow ApprovalWorkflow { get; set; } = null!;

    public ICollection<ApprovalWorkflowStep> Steps { get; set; } = new List<ApprovalWorkflowStep>();
}
