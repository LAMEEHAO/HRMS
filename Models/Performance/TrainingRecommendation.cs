using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class TrainingRecommendation
{
    [Key] public int RecommendationID { get; set; }
    [Required, MaxLength(200)] public string Weakness { get; set; } = string.Empty;
    [Required, MaxLength(200)] public string Course { get; set; } = string.Empty;
    [MaxLength(20)] public string Priority { get; set; } = "Medium";
    [MaxLength(20)] public string Uplift { get; set; } = "+5%";
    [MaxLength(40)] public string Status { get; set; } = "Unassigned";
    [MaxLength(150)] public string? EmployeeName { get; set; }
}
