using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class Course
{
    [Key] public int CourseID { get; set; }
    [Required, MaxLength(200)] public string Title { get; set; } = string.Empty;
    [MaxLength(100)] public string? Category { get; set; }
    public int? DurationMinutes { get; set; }
    public bool? IsMandatory { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? Description { get; set; }
    [Required, MaxLength(20)] public string Status { get; set; } = "Published";
    public ICollection<CourseEnrollment> Enrollments { get; set; } = new List<CourseEnrollment>();
    public ICollection<CourseModule> Modules { get; set; } = new List<CourseModule>();
    public CourseQuiz? Quiz { get; set; }
    [MaxLength(500)] public string? ThumbnailUrl { get; set; }
    public int? CertificateValidityMonths { get; set; }
}
