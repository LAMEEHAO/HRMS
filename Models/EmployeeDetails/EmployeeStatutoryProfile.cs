using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Models.EmployeeDetails;

public class EmployeeStatutoryProfile
{
    [Key]
    public int EmployeeStatutoryProfileID { get; set; }

    [Required]
    public long EmployeeID { get; set; }

    public bool EpfApplicable { get; set; } = true;

    public bool SocsoApplicable { get; set; } = true;

    public bool EisApplicable { get; set; } = true;

    public bool PcbApplicable { get; set; } = true;

    [MaxLength(50)]
    public string? EpfNumber { get; set; }

    [MaxLength(50)]
    public string? SocsoNumber { get; set; }

    [MaxLength(50)]
    public string? EisNumber { get; set; }

    [MaxLength(50)]
    public string? TaxNumber { get; set; }

    public DateTime EffectiveFrom { get; set; }

    public DateTime? EffectiveTo { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public string? CreatedBy { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }

    public virtual Employee? Employee { get; set; }
}