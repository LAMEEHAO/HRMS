using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models.EmployeeDetails;

public class EmployeeAllowance
{
    [Key]
    public int EmployeeAllowanceID { get; set; }

    [Required]
    public long EmployeeID { get; set; }

    [Required]
    [MaxLength(100)]
    public string AllowanceName { get; set; } = string.Empty;

    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    // Monthly / Daily / OneTime
    [Required]
    [MaxLength(20)]
    public string Frequency { get; set; } = "Monthly";

    public DateTime EffectiveFrom { get; set; }

    public DateTime? EffectiveTo { get; set; }

    public bool IsActive { get; set; } = true;

    public bool IsTaxable { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public string? CreatedBy { get; set; }


    [ForeignKey(nameof(EmployeeID))]
    public virtual Employee? Employee { get; set; }
}