using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models;

public class LeaveApplication
{
    public int Id { get; set; }

    [Required]
    public string UserId { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string EmployeeName { get; set; } = string.Empty;

    [MaxLength(20)]
    public string EmployeeInitials { get; set; } = string.Empty;

    [MaxLength(200)]
    public string EmployeePosition { get; set; } = string.Empty;

    [Required]
    public string ApproverUserId { get; set; } = string.Empty;

    [Required, MaxLength(50)]
    public string LeaveType { get; set; } = "Annual Leave";

    [Required, MaxLength(30)]
    public string Duration { get; set; } = "Full day(s)";

    [Required]
    public DateTime FromDate { get; set; }

    [Required]
    public DateTime ToDate { get; set; }
    public decimal Days { get; set; }

    /// <summary>
    /// Company the employee belonged to when the leave was applied for. Null only on rows that
    /// pre-date this column; those are treated as belonging to the employee's current company.
    /// </summary>
    public long? CompanyId { get; set; }

    [Required, MaxLength(1000)]
    public string Reason { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string Status { get; set; } = "Pending";

    [MaxLength(500)]
    public string? AttachmentPath { get; set; }
    public DateTime SubmittedAt { get; set; } = DateTime.Now;
    public DateTime? ApprovedAt { get; set; }

    [MaxLength(1000)]
    public string? ApproverComment { get; set; }
}
