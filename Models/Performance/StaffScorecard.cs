using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class StaffScorecard
{
    [Key] public int ScorecardID { get; set; }
    public int? CycleID { get; set; }
    public int? EmployeeID { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? ManagerScore { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? FinalScore { get; set; }
    [Required, MaxLength(50)] public string Status { get; set; } = "Draft";
    public AppraisalCycle? Cycle { get; set; }
    public Employee? Employee { get; set; }
    public ICollection<KpiMetric> Metrics { get; set; } = new List<KpiMetric>();
}
