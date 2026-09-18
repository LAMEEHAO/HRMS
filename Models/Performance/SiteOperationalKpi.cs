using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class SiteOperationalKpi
{
    [Key] public int SiteOperationalKpiID { get; set; }
    public int SiteId { get; set; }
    [Required, MaxLength(200)] public string MetricName { get; set; } = string.Empty;
    [Required, MaxLength(80)] public string Category { get; set; } = "Operations";
    [Required, MaxLength(20)] public string Unit { get; set; } = "%";
    [Column(TypeName = "decimal(18,2)")] public decimal? TargetValue { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? ActualValue { get; set; }
    [MaxLength(40)] public string? Period { get; set; }
    [MaxLength(500)] public string? Description { get; set; }
    [Required, MaxLength(30)] public string Status { get; set; } = "Active";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public Site? Site { get; set; }
}
