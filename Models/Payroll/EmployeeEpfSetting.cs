using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

[Table("EmployeeEpfSettings")]
public class EmployeeEpfSetting
{
    public int Id { get; set; }
    public long EmployeeId { get; set; }
    public bool IsExempt { get; set; }
    public bool IsMalaysianOrPr { get; set; } = true;
    public bool Age60Above { get; set; } = true;

    [Column(TypeName = "decimal(18,6)")]
    public decimal? EmployeeRateOverride { get; set; } // e.g. 0.11

    [Column(TypeName = "decimal(18,6)")]
    public decimal? EmployerRateOverride { get; set; }

    [Column(TypeName = "date")]
    public DateTime EffectiveFrom { get; set; }

    [Column(TypeName = "date")]
    public DateTime? EffectiveTo { get; set; }

    [MaxLength(500)]
    public string? Remarks { get; set; }

    [MaxLength(450)]
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
