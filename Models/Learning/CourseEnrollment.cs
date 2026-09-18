using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class CourseEnrollment
{
    [Key] public int EnrollmentID { get; set; }
    public int CourseID { get; set; }
    [Required, MaxLength(50)] public string Status { get; set; } = "In Progress";
    public int ProgressPercentage { get; set; }
    public DateTime? CompletionDate { get; set; }
    [MaxLength(450)] public string UserId { get; set; } = string.Empty;
    [MaxLength(2000)] public string CompletedItemsCsv { get; set; } = string.Empty;
    public DateTime EnrolledAt { get; set; } = DateTime.UtcNow;
    public Course? Course { get; set; }
    public ApplicationUser? User { get; set; }
}
