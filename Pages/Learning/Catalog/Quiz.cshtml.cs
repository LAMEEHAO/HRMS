using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HQHRMS.Services;

namespace HQHRMS.Pages.Learning.Catalog;

// Final assessment — shown once every module in the course is completed.
// All questions are on one form; submitting grades everything at once and
// marks "quiz" as a completed item (finishing the course) if the learner
// meets the passing score.
public class QuizModel : PageModel
{
    private readonly HrmsDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly CertificateService _certificateService;

    public QuizModel(HrmsDbContext db, UserManager<ApplicationUser> userManager, CertificateService certificateService)
    {
        _db = db;
        _userManager = userManager;
        _certificateService = certificateService;
    }

    public Course CourseData { get; set; } = default!;
    public bool ShowResult { get; set; }

    [TempData]
    public int ResultScore { get; set; }
    [TempData]
    public bool ResultPassed { get; set; }
    [TempData]
    public int ResultCorrectCount { get; set; }

    public async Task<IActionResult> OnGetAsync(int courseId, bool result = false)
    {
        var gate = await LoadAndGateAsync(courseId);
        if (gate is not null) return gate;

        // TempData is read-once: only shows the result screen right after
        // the redirect from OnPostSubmitAsync. A later refresh falls back
        // to the quiz form (fine — same as "retake").
        ShowResult = result && TempData.ContainsKey(nameof(ResultScore));
        return Page();
    }

    public async Task<IActionResult> OnPostSubmitAsync(int courseId, Dictionary<int, int> Answers)
    {
        var gate = await LoadAndGateAsync(courseId);
        if (gate is not null) return gate;

        var quiz = CourseData.Quiz!;
        var correct = 0;

        foreach (var q in quiz.Questions)
        {
            if (Answers.TryGetValue(q.QuestionID, out var selectedOptionId))
            {
                var correctOption = q.Options.FirstOrDefault(o => o.IsCorrect);
                if (correctOption is not null && correctOption.OptionID == selectedOptionId)
                {
                    correct++;
                }
            }
        }

        var total = quiz.Questions.Count;
        var scorePct = total == 0 ? 0 : (int)Math.Round(correct * 100.0 / total);
        var passed = scorePct >= quiz.PassingScore;

        if (passed)
        {
            var userId = _userManager.GetUserId(User)!;
            var enrollment = await _db.CourseEnrollments
                .FirstOrDefaultAsync(e => e.CourseID == courseId && e.UserId == userId);

            if (enrollment is not null)
            {
                var completed = SplitCsv(enrollment.CompletedItemsCsv);
                if (!completed.Contains("quiz"))
                {
                    completed.Add("quiz");
                }

                enrollment.CompletedItemsCsv = string.Join(",", completed);
                enrollment.ProgressPercentage = 100;
                enrollment.Status = "Completed";
                enrollment.CompletionDate = DateTime.UtcNow;
                await _certificateService.IssueIfNotExistsAsync(enrollment, CourseData);

                await _db.SaveChangesAsync();
            }
        }

        ResultScore = scorePct;
        ResultPassed = passed;
        ResultCorrectCount = correct;

        return RedirectToPage(new { courseId, result = true });
    }

    // Loads the course/quiz and enforces that every module must already be
    // completed before the quiz can be taken; redirects otherwise.
    private async Task<IActionResult?> LoadAndGateAsync(int courseId)
    {
        var course = await _db.Courses
            .Include(c => c.Modules.OrderBy(m => m.SortOrder))
            .Include(c => c.Quiz)
                .ThenInclude(q => q!.Questions.OrderBy(qq => qq.SortOrder))
                    .ThenInclude(qq => qq.Options.OrderBy(o => o.SortOrder))
            .FirstOrDefaultAsync(c => c.CourseID == courseId && c.Status == "Published");

        if (course is null || course.Quiz is null)
        {
            return RedirectToPage("/Learning/Catalog/Index");
        }

        var userId = _userManager.GetUserId(User)!;
        var enrollment = await _db.CourseEnrollments
            .FirstOrDefaultAsync(e => e.CourseID == courseId && e.UserId == userId);

        if (enrollment is null)
        {
            return RedirectToPage("/Learning/Catalog/Index");
        }

        var completed = SplitCsv(enrollment.CompletedItemsCsv);
        var allModulesCompleted = course.Modules.All(m => completed.Contains(m.ModuleID.ToString()));

        if (!allModulesCompleted)
        {
            return RedirectToPage("/Learning/Catalog/Track", new { id = courseId });
        }

        CourseData = course;
        return null;
    }

    private static List<string> SplitCsv(string? csv) =>
        (csv ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
}