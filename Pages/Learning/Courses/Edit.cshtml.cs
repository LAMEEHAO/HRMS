using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Learning.Courses;

public class EditModel : PageModel
{
    private readonly HrmsDbContext _db;

    public EditModel(HrmsDbContext db)
    {
        _db = db;
    }

    [BindProperty]
    public CourseFormInput Input { get; set; } = new();

    [BindProperty]
    public int CourseID { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var course = await _db.Courses
            .Include(c => c.Modules).ThenInclude(m => m.Blocks)
            .Include(c => c.Quiz).ThenInclude(q => q!.Questions).ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(c => c.CourseID == id);

        if (course is null)
        {
            return RedirectToPage("./Index");
        }

        CourseID = course.CourseID;
        Input = new CourseFormInput
        {
            Title = course.Title,
            Category = course.Category,
            ThumbnailUrl = course.ThumbnailUrl,
            Description = course.Description ?? string.Empty,
            IsMandatory = course.IsMandatory == true,
            CertificateValidityMonths = course.CertificateValidityMonths,
            Modules = course.Modules
                .OrderBy(m => m.SortOrder)
                .Select(m => new CourseFormModuleInput
                {
                    Title = m.Title,
                    DurationMinutes = m.DurationMinutes,
                    Blocks = m.Blocks
                        .OrderBy(b => b.SortOrder)
                        .Select(b => new CourseFormBlockInput { Type = b.Type, Content = b.Content })
                        .ToList(),
                })
                .ToList(),
            QuizEnabled = course.Quiz is not null,
            Quiz = course.Quiz is null
                ? new CourseFormQuizInput()
                : new CourseFormQuizInput
                {
                    Title = course.Quiz.Title,
                    PassingScore = course.Quiz.PassingScore,
                    DurationMinutes = course.Quiz.DurationMinutes,
                    Questions = course.Quiz.Questions
                        .OrderBy(q => q.SortOrder)
                        .Select(q =>
                        {
                            var orderedOptions = q.Options.OrderBy(o => o.SortOrder).ToList();
                            return new CourseFormQuestionInput
                            {
                                Text = q.Text,
                                Options = orderedOptions.Select(o => o.Text).ToList(),
                                CorrectOptionIndex = Math.Max(0, orderedOptions.FindIndex(o => o.IsCorrect)),
                            };
                        })
                        .ToList(),
                },
        };

        return Page();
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

        var course = await _db.Courses
            .Include(c => c.Modules).ThenInclude(m => m.Blocks)
            .Include(c => c.Quiz).ThenInclude(q => q!.Questions).ThenInclude(q => q.Options)
            .FirstOrDefaultAsync(c => c.CourseID == CourseID);

        if (course is null)
        {
            return RedirectToPage("./Index");
        }

        course.Title = string.IsNullOrWhiteSpace(Input.Title) ? "Untitled Course" : Input.Title.Trim();
        course.Category = string.IsNullOrWhiteSpace(Input.Category) ? null : Input.Category.Trim();
        course.ThumbnailUrl = string.IsNullOrWhiteSpace(Input.ThumbnailUrl) ? null : Input.ThumbnailUrl.Trim();
        // Total duration is derived, not manually entered — sum of every
        // module's duration, plus the quiz's estimated duration if enabled.
        course.DurationMinutes = Input.Modules.Sum(m => m.DurationMinutes)
            + (Input.QuizEnabled ? Input.Quiz.DurationMinutes : 0);
        course.Description = Input.Description?.Trim() ?? string.Empty;
        course.IsMandatory = Input.IsMandatory;
        course.CertificateValidityMonths = Input.CertificateValidityMonths;
        course.Status = targetStatus;

        // Simplest reliable way to sync a nested aggregate on edit: clear the
        // existing children (EF deletes the orphaned rows automatically, since
        // these are required relationships) and rebuild them from the form.
        course.Modules.Clear();
        course.Quiz = null;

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

        // Republishing invalidates whatever progress learners made against the
        // OLD content — the modules/blocks/quiz above were just wiped and
        // rebuilt with brand-new IDs, so any CompletedItemsCsv referencing the
        // old block IDs is already meaningless. Reset every existing enrollment
        // for this course back to a clean "In Progress, 0%" state so the
        // catalog and quiz stop showing stale completion from before the edit.
        // Editing always rebuilds Modules/Blocks/Quiz above with brand-new
        // IDs — that happens whether you Save as Draft or Publish — so any
        // enrollment's CompletedItemsCsv is stale either way. Reset on both.
        var affectedEnrollments = await _db.CourseEnrollments
            .Where(e => e.CourseID == course.CourseID)
            .ToListAsync();

        foreach (var enrollment in affectedEnrollments)
        {
            enrollment.Status = "In Progress";
            enrollment.ProgressPercentage = 0;
            enrollment.CompletedItemsCsv = string.Empty;
            enrollment.CompletionDate = null;
        }

        // A certificate earned under the OLD content shouldn't survive a
        // rebuild — revoke (delete) any certificate tied to an enrollment
        // that just got reset above. ExecuteDeleteAsync runs immediately
        // against the DB (it doesn't go through the change tracker), so
        // this is independent of the SaveChangesAsync call below.
        var affectedEnrollmentIds = affectedEnrollments.Select(e => e.EnrollmentID).ToList();
        await _db.Certificates
            .Where(c => affectedEnrollmentIds.Contains(c.EnrollmentID))
            .ExecuteDeleteAsync();

        await _db.SaveChangesAsync();

        var resetNote = affectedEnrollments.Count > 0
            ? $" {affectedEnrollments.Count} learner enrollment(s) were reset to 0% since the content changed."
            : string.Empty;

        TempData["StatusMessage"] = $"\"{course.Title}\" was updated and {(targetStatus == "Published" ? "published" : "saved as draft")}.{resetNote}";
        return RedirectToPage("./Index");
    }
}