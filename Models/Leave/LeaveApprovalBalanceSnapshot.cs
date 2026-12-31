using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("LeaveApprovalBalanceSnapshots")]
public sealed class LeaveApprovalBalanceSnapshot
{
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int LeaveApplicationId { get; set; }
    public bool IsPaid { get; set; }
    public string DeductionsJson { get; set; } = "{}";
}
