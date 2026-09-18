using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class JobOpening
{
    [Key] public int JobOpeningID { get; set; }
    [Required, MaxLength(150)] public string Title { get; set; } = string.Empty;
    [MaxLength(150)] public string? Site { get; set; }
    public int Openings { get; set; } = 1;
    public int Applicants { get; set; }
    [MaxLength(50)] public string Status { get; set; } = "Open";
}
