using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class Appraisal
{
    [Key] public int AppraisalID { get; set; }
    public int? CycleID { get; set; }
    public int? EmployeeID { get; set; }
    [NotMapped] public int? EvaluatorID { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? SelfScore { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? ManagerScore { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? FinalScore { get; set; }
    [MaxLength(50)] public string? Status { get; set; }
    public AppraisalCycle? Cycle { get; set; }
    public Employee? Employee { get; set; }
    public ICollection<KpiMetric> Metrics { get; set; } = new List<KpiMetric>();
    public ICollection<AppraisalReviewer> Reviewers { get; set; } = new List<AppraisalReviewer>();
}
