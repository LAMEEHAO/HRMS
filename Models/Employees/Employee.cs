using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class Employee
{
    [Key] public int EmployeeID { get; set; }
    [Required, MaxLength(50)] public string EmployeeCode { get; set; } = string.Empty;
    [Required, MaxLength(200)] public string FullName { get; set; } = string.Empty;
    [Required, MaxLength(200)] public string Email { get; set; } = string.Empty;
    public int? DepartmentID { get; set; }
    public int? SiteId { get; set; }
    [MaxLength(100)] public string? Position { get; set; }
    public DateTime HireDate { get; set; }
    [Column(TypeName = "decimal(18,2)")] public decimal BaseSalary { get; set; }
    public int? ManagerID { get; set; }
    [MaxLength(50)] public string? Status { get; set; }
    public DateTime? TerminationDate { get; set; }

    public Department? Department { get; set; }
    public Site? Site { get; set; }
    public Employee? Manager { get; set; }
    public ICollection<Appraisal> Appraisals { get; set; } = new List<Appraisal>();
    public ICollection<StaffScorecard> Scorecards { get; set; } = new List<StaffScorecard>();
    public ICollection<AppraisalReviewer> ReviewerAssignments { get; set; } = new List<AppraisalReviewer>();
}
