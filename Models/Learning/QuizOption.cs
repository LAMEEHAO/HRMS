using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class QuizOption
{
    [Key] public int OptionID { get; set; }
    public int QuestionID { get; set; }
    [Required] public string Text { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsCorrect { get; set; }
    public QuizQuestion? Question { get; set; }
}
