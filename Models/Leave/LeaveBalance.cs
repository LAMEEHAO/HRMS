using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

public class LeaveBalance
{
    [Key]
    public int BalanceID { get; set; }
    public long EmployeeID { get; set; }
    public int LeaveTypeID { get; set; }
    public int Year { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalDays { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal UsedDays { get; set; } = 0m;
    public Employee? Employee { get; set; }
    public LeaveType? LeaveType { get; set; }

    public bool IsManuallyAdjusted { get; set; }

    [MaxLength(450)]
    public string? AdjustedBy { get; set; }
    public DateTime? AdjustedAt { get; set; }

    [MaxLength(500)]
    public string? AdjustmentRemark { get; set; }

    // LeaveType
    public bool CarryForwardEnabled { get; set; }

    [Column(TypeName = "decimal(9,2)")]
    public decimal? CarryForwardMaxDays { get; set; }
    public int? CarryForwardExpiryMonths { get; set; }

    // LeaveBalance
    [Column(TypeName = "decimal(9,2)")]
    public decimal CarriedForwardDays { get; set; }

    [Column(TypeName = "date")]
    public DateTime? CarryForwardExpiresOn { get; set; }
}
