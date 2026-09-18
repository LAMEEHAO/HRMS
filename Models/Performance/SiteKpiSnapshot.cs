using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class SiteKpiSnapshot
{
    [Key] public int SnapshotId { get; set; }
    public int SiteId { get; set; }
    public DateTime PeriodMonth { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? CollectionRatePercent { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? ComplaintSlaPercent { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? GuardPatrolSuccessPercent { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal? ResidentSatisfactionScore { get; set; }
    public Site? Site { get; set; }
}
