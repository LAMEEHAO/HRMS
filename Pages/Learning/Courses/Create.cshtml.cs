using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HQHRMS.Pages.Learning.Courses;

public class CreateModel : PageModel
{
    private readonly HrmsDbContext _db;

    public CreateModel(HrmsDbContext db)
    {
        _db = db;
    }

    [BindProperty]
    public CourseFormInput Input { get; set; } = new();

    public void OnGet()
    {
    }

    public Task<IActionResult> OnPostSaveDraftAsync() => SaveAsync("Draft");

    public Task<IActionResult> OnPostPublishAsync() => SaveAsync("Published");

    private async Task<IActionResult> SaveAsync(string targetStatus)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        if (targetStatus == "Published")
        {
            var hasBlocks = Input.Modules.Any(m => m.Blocks.Count > 0);
            if (!hasBlocks)
            {
                ModelState.AddModelError(string.Empty,
                    "You must add at least one content block before publishing. Try \"Save as Draft\" instead.");
                return Page();
            }

            if (Input.QuizEnabled && Input.Quiz.Questions.Count == 0)
            {
                ModelState.AddModelError(string.Empty,
                    "You must add at least one quiz question, or turn the quiz off.");
                return Page();
            }
        }

        // Total duration is derived, not manually entered — sum of every
        // module's duration, plus the quiz's estimated duration if enabled.
        var totalDuration = Input.Modules.Sum(m => m.DurationMinutes)
            + (Input.QuizEnabled ? Input.Quiz.DurationMinutes : 0);

        var course = new Course
        {
            Title = string.IsNullOrWhiteSpace(Input.Title) ? "Untitled Course" : Input.Title.Trim(),
            Category = string.IsNullOrWhiteSpace(Input.Category) ? null : Input.Category.Trim(),
            ThumbnailUrl = string.IsNullOrWhiteSpace(Input.ThumbnailUrl) ? null : Input.ThumbnailUrl.Trim(),
            DurationMinutes = totalDuration,
            Description = Input.Description?.Trim() ?? string.Empty,
            IsMandatory = Input.IsMandatory,
            CertificateValidityMonths = Input.CertificateValidityMonths,
            Status = targetStatus,
            CreatedAt = DateTime.UtcNow,
        };

        foreach (var (m, mi) in Input.Modules.Select((m, i) => (m, i)))
        {
            var module = new CourseModule
            {
                Title = m.Title.Trim(),
                DurationMinutes = m.DurationMinutes,
                SortOrder = mi,
            };

            foreach (var (b, bi) in m.Blocks.Select((b, i) => (b, i)))
            {
                module.Blocks.Add(new CourseContentBlock
                {
                    Type = b.Type,
                    Content = b.Content.Trim(),
                    SortOrder = bi,
                });
            }

            course.Modules.Add(module);
        }

        if (Input.QuizEnabled)
        {
            var quiz = new CourseQuiz
            {
                Title = string.IsNullOrWhiteSpace(Input.Quiz.Title) ? "Final Assessment" : Input.Quiz.Title.Trim(),
                PassingScore = Input.Quiz.PassingScore,
                DurationMinutes = Input.Quiz.DurationMinutes,
            };

            foreach (var (q, qi) in Input.Quiz.Questions.Select((q, i) => (q, i)))
            {
                var question = new QuizQuestion
                {
                    Text = q.Text.Trim(),
                    SortOrder = qi,
                };

                foreach (var (o, oi) in q.Options.Select((o, i) => (o, i)))
                {
                    question.Options.Add(new QuizOption
                    {
                        Text = (o ?? string.Empty).Trim(),
                        SortOrder = oi,
                        IsCorrect = oi == q.CorrectOptionIndex,
                    });
                }

                quiz.Questions.Add(question);
            }

            course.Quiz = quiz;
        }

        _db.Courses.Add(course);
        await _db.SaveChangesAsync();

        TempData["StatusMessage"] = $"\"{course.Title}\" was {(targetStatus == "Published" ? "published" : "saved as draft")}.";
        return RedirectToPage("./Index");
    }
}