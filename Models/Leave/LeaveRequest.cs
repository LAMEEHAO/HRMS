using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class LeaveRequest
{
    [Key] public int RequestID { get; set; }
    public int? EmployeeID { get; set; }
    public int? LeaveTypeID { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal TotalDaysRequested { get; set; }
    public string? Reason { get; set; }
    [MaxLength(50)] public string? Status { get; set; }
    public int? ApproverID { get; set; }
    public DateTime? AppliedOn { get; set; }
    public Employee? Employee { get; set; }
    public LeaveType? LeaveType { get; set; }
}
