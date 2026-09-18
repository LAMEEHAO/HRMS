using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class Certificate
{
    [Key] public int CertificateID { get; set; }
    public int EnrollmentID { get; set; }
    [Required, MaxLength(50)] public string CertificateCode { get; set; } = string.Empty;
    public DateTime IssueDate { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiryDate { get; set; }
    public CourseEnrollment? Enrollment { get; set; }
}
