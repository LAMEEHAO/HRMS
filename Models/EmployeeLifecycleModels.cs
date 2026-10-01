namespace HrmsLogin.Models;

public sealed class EmployeeChangeHistory
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public long ChangeTypeId { get; set; }
    public long? ChangeReasonId { get; set; }
    public string FieldName { get; set; } = "";
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public long? ChangedBy { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
}

public sealed class EmployeeExit
{
    public long Id { get; set; }
    public long EmployeeId { get; set; }
    public long? ExitTypeId { get; set; }
    public DateOnly? NoticeDate { get; set; }
    public DateOnly? LastWorkingDate { get; set; }
    public long? ExitReasonId { get; set; }
    public string? InterviewNotes { get; set; }
    public long? ClearanceStatusId { get; set; }
    public long? ApprovedBy { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}
