namespace HrmsLogin.Models;

public sealed class InterviewApprovalRule
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long? DepartmentId { get; set; }
    public long RoleId { get; set; }
    public long? ApproverUserId { get; set; }
    public long? AlternateUserId { get; set; }
    public int Version { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}
