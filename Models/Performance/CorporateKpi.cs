using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class CorporateKpi
{
    [Key] public int CorporateKpiID { get; set; }
    [Required, MaxLength(200)] public string Name { get; set; } = string.Empty;
    [Required, MaxLength(80)] public string Category { get; set; } = "Finance";
    [Required, MaxLength(20)] public string Unit { get; set; } = "%";
    [Column(TypeName = "decimal(18,2)")] public decimal? TargetValue { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? CurrentValue { get; set; }
    [MaxLength(40)] public string? Period { get; set; }
    [MaxLength(150)] public string? Owner { get; set; }
    [MaxLength(500)] public string? Description { get; set; }
    [Required, MaxLength(30)] public string Status { get; set; } = "Active";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}
