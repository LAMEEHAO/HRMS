using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models.Approvals;

public sealed class ApprovalInstanceStep
{
    public long Id { get; set; }

    public long ApprovalInstanceId { get; set; }

    public long CompanyId { get; set; }

    public int StepOrder { get; set; }

    [Required, MaxLength(150)]
    public string StepName { get; set; } = string.Empty;

    // Snapshot of the approver resolved at submission.
    public long? AssignedApproverEmployeeId { get; set; }

    public ApprovalStepStatus Status { get; set; } = ApprovalStepStatus.Waiting;

    public DateTimeOffset? ActionedAt { get; set; }

    public long? ActionedByEmployeeId { get; set; }

    [MaxLength(2000)]
    public string? Comments { get; set; }

    public ApprovalInstance Instance { get; set; } = null!;
}
