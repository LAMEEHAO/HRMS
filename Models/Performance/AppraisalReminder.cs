using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HQHRMS.Models;

public class AppraisalReminder
{
    [Key] public int AppraisalReminderID { get; set; }
    public int AppraisalReviewerID { get; set; }
    public DateTime SentOn { get; set; } = DateTime.UtcNow;
}
