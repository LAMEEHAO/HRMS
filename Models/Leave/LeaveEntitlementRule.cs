using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("LeaveEntitlementRules")]
public class LeaveEntitlementRule
{
    [Key]
    public int Id { get; set; }
    public int LeaveTypeID { get; set; }

    [Column(TypeName = "decimal(9,2)")]
    public decimal MinYearsService { get; set; }

    [Column(TypeName = "decimal(9,2)")]
    public decimal? MaxYearsService { get; set; } // exclusive; null = no limit

    [MaxLength(50)]
    public string? Grade { get; set; }

    [MaxLength(50)]
    public string? EmploymentType { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal Days { get; set; }

    [MaxLength(200)]
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}
