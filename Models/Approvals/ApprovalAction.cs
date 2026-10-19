using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models.Approvals;

public sealed class ApprovalAction
{
    public long Id { get; set; }

    public long CompanyId { get; set; }

    public long ApprovalInstanceId { get; set; }

    public long? ApprovalInstanceStepId { get; set; }

    public ApprovalActionType ActionType { get; set; }

    public long ActorEmployeeId { get; set; }

    // Set for reassignment/delegation or other relevant actions.
    public long? TargetEmployeeId { get; set; }

    [MaxLength(2000)]
    public string? Comments { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
