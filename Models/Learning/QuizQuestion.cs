using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class QuizQuestion
{
    [Key] public int QuestionID { get; set; }
    public int QuizID { get; set; }
    [Required] public string Text { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public CourseQuiz? Quiz { get; set; }
    public ICollection<QuizOption> Options { get; set; } = new List<QuizOption>();
}
