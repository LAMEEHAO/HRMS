using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class CourseContentBlock
{
    [Key] public int BlockID { get; set; }
    public int ModuleID { get; set; }
    public ContentBlockType Type { get; set; }
    [Required] public string Content { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public CourseModule? Module { get; set; }
}
