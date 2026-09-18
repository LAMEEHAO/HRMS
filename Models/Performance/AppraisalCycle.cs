using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class AppraisalCycle
{
    [Key] public int CycleID { get; set; }
    [Required, MaxLength(100)] public string Name { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    [MaxLength(50)] public string? Status { get; set; }
    public ICollection<Appraisal> Appraisals { get; set; } = new List<Appraisal>();
    public ICollection<StaffScorecard> Scorecards { get; set; } = new List<StaffScorecard>();
}
