using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class CourseQuiz
{
    [Key] public int QuizID { get; set; }
    public int CourseID { get; set; }
    [Required, MaxLength(200)] public string Title { get; set; } = "Final Assessment";
    public int PassingScore { get; set; } = 80;
    public int DurationMinutes { get; set; } = 15;
    public Course? Course { get; set; }
    public ICollection<QuizQuestion> Questions { get; set; } = new List<QuizQuestion>();
}
