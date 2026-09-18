using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class CourseModule
{
    [Key] public int ModuleID { get; set; }
    public int CourseID { get; set; }
    [Required, MaxLength(200)] public string Title { get; set; } = string.Empty;
    public int DurationMinutes { get; set; }
    public int SortOrder { get; set; }
    public Course? Course { get; set; }
    public ICollection<CourseContentBlock> Blocks { get; set; } = new List<CourseContentBlock>();
}
