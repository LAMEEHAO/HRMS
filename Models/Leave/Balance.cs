using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

public class LeaveBalance
{
    [Key] public int BalanceID { get; set; }
    public long? EmployeeID { get; set; }
    public int? LeaveTypeID { get; set; }
    public int Year { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal TotalDays { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? UsedDays { get; set; }
    public Employee? Employee { get; set; }
    public LeaveType? LeaveType { get; set; }
}