using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models.EmployeeDetails;

public class EmployeeSalary
{
    [Key]
    public int EmployeeSalaryID { get; set; }

    [Required]
    public long EmployeeID { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    [Range(0, 999999999)]
    public decimal BasicSalary { get; set; }

    [Required]
    public DateTime EffectiveFrom { get; set; }

    public DateTime? EffectiveTo { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public string? CreatedBy { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }

    [ForeignKey(nameof(EmployeeID))]
    public virtual Employee? Employee { get; set; }
}