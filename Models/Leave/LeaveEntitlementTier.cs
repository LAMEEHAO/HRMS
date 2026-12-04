using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("LeaveEntitlementTiers")]
public class LeaveEntitlementTier
{
    [Key]
    public int Id { get; set; }
    public int LeaveTypeID { get; set; }
    public int MinYearsOfService { get; set; } // 5 = "5 completed years or more"

    [Column(TypeName = "decimal(18,2)")]
    public decimal Days { get; set; }
}
