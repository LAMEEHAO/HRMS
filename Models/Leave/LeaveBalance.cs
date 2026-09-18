using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class LeaveBalance
{
    [Key] public int BalanceID { get; set; }
    public int? EmployeeID { get; set; }
    public int? LeaveTypeID { get; set; }
    public int Year { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal TotalDays { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? UsedDays { get; set; }
    public Employee? Employee { get; set; }
    public LeaveType? LeaveType { get; set; }
}
