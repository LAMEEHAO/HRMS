using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class Candidate
{
    [Key] public int CandidateID { get; set; }
    [Required, MaxLength(150)] public string FullName { get; set; } = string.Empty;
    [MaxLength(150)] public string? RoleTitle { get; set; }
    [MaxLength(150)] public string? Site { get; set; }
    [MaxLength(50)] public string Stage { get; set; } = "Screening";
    public int Score { get; set; }
    [MaxLength(80)] public string? Source { get; set; }
    [MaxLength(200)] public string? Email { get; set; }
    public DateTime UpdatedOn { get; set; } = DateTime.UtcNow;
}
