namespace HrmsLogin.Models;

public class ApprovalBackup
{
    public int Id { get; set; }
    public long CompanyId { get; set; }
    public long ApproverUserId { get; set; }
    public long BackupUserId { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
}
