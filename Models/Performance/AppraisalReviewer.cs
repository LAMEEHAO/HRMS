using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class AppraisalReviewer
{
    [Key] public int AppraisalReviewerID { get; set; }
    public int AppraisalId { get; set; }
    public int EmployeeId { get; set; }
    [Required, MaxLength(30)] public string ReviewerType { get; set; } = string.Empty;
    [Column(TypeName = "decimal(18,2)")] public decimal? Score { get; set; }
    [MaxLength(2000)] public string? Comments { get; set; }
    [Required, MaxLength(30)] public string Status { get; set; } = "Assigned";
    public DateTime? SubmittedOn { get; set; }
    public Appraisal? Appraisal { get; set; }
    public Employee? Employee { get; set; }
}
