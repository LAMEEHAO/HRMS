using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class KpiMetric
{
    [Key] public int MetricID { get; set; }
    public int? AppraisalID { get; set; }
    public int? StaffScorecardID { get; set; }
    [Required, MaxLength(200)] public string MetricName { get; set; } = string.Empty;
    [Column(TypeName = "decimal(18,2)")] public decimal WeightPercentage { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? Score { get; set; }
    public string? Comments { get; set; }
    public Appraisal? Appraisal { get; set; }
    public StaffScorecard? StaffScorecard { get; set; }
}
