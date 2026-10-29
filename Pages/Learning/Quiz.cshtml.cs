using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class QuizModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    CourseCertificateService certificateService,
    IHrmsAuditWriter audit) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public Course CourseData { get; private set; } = null!;
    public CourseQuiz QuizData { get; private set; } = null!;
    public CourseEnrollment? Enrollment { get; private set; }

    public bool ShowResult { get; set; }
    public bool ResultPassed { get; set; }
    public int ResultScore { get; set; }
    public int ResultCorrectCount { get; set; }
    public long? GeneratedCertificateId { get; set; }

    [BindProperty]
    public Dictionary<long, int> Answers { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(
        long courseId,
        string? roleDashboard,
        CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();

        var course = await db.Courses
            .Include(c => c.Quiz)
                .ThenInclude(q => q!.Questions.OrderBy(x => x.SortOrder))
                    .ThenInclude(q => q.Options.OrderBy(o => o.OptionIndex))
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || course.Quiz is null) return NotFound();
        CourseData = course;
        QuizData = course.Quiz;

        var employeeIdStr = User.FindFirstValue("employee_id");
        if (long.TryParse(employeeIdStr, out var employeeId) && employeeId > 0)
        {
            Enrollment = await db.CourseEnrollments
                .Include(e => e.Certificate)
                .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId && e.DeletedAt == null, ct);

            if (Enrollment?.Status == "Completed")
            {
                ShowResult = true;
                ResultPassed = true;
                ResultScore = Enrollment.QuizScore ?? 100;
                ResultCorrectCount = QuizData.Questions.Count;
                GeneratedCertificateId = Enrollment.Certificate?.Id;
            }
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSubmitAsync(
        long courseId,
        string? roleDashboard,
        CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();

        var course = await db.Courses
            .Include(c => c.Quiz)
                .ThenInclude(q => q!.Questions.OrderBy(x => x.SortOrder))
                    .ThenInclude(q => q.Options.OrderBy(o => o.OptionIndex))
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || course.Quiz is null) return NotFound();
        CourseData = course;
        QuizData = course.Quiz;

        var employeeIdStr = User.FindFirstValue("employee_id");
        if (!long.TryParse(employeeIdStr, out var employeeId) || employeeId <= 0)
        {
            return Forbid();
        }

        Enrollment = await db.CourseEnrollments
            .Include(e => e.Certificate)
            .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId && e.DeletedAt == null, ct);

        if (Enrollment is null) return RedirectToPage("/Learning/MyTraining", new { roleDashboard });

        var total = QuizData.Questions.Count;
        var correct = 0;

        foreach (var q in QuizData.Questions)
        {
            if (Answers.TryGetValue(q.Id, out var selectedIndex) && selectedIndex == q.CorrectOptionIndex)
            {
                correct++;
            }
        }

        var score = total == 0 ? 100 : (int)Math.Round(correct * 100.0 / total);
        ResultScore = score;
        ResultCorrectCount = correct;
        ResultPassed = score >= QuizData.PassingScore;
        ShowResult = true;

        Enrollment.QuizScore = score;
        Enrollment.UpdatedAt = DateTimeOffset.UtcNow;

        if (ResultPassed)
        {
            Enrollment.Status = "Completed";
            Enrollment.ProgressPercentage = 100;
            Enrollment.CompletionDate = DateTimeOffset.UtcNow;

            var cert = await certificateService.IssueIfNotExistsAsync(Enrollment, CourseData, ct);
            audit.Record(
                "CourseCertificate",
                AuditAction.Create,
                cert?.Id ?? Enrollment.Id,
                $"Passed quiz for '{CourseData.Title}' with score {score}% and issued certificate {cert?.CertificateCode}",
                new
                {
                    action = "certificate_issued",
                    courseId = course.Id,
                    courseTitle = CourseData.Title,
                    employeeId = employeeId,
                    score = score,
                    passed = true,
                    certificateNumber = cert?.CertificateCode,
                    companyId = CourseData.CompanyId
                }
            );
            await db.SaveChangesAsync(ct);
            GeneratedCertificateId = cert?.Id;
        }
        else
        {
            audit.Record(
                "CourseQuiz",
                AuditAction.Update,
                course.Id,
                $"Attempted quiz for '{CourseData.Title}' with score {score}% (Passing score: {QuizData.PassingScore}%) - Failed",
                new
                {
                    action = "quiz_failed",
                    courseId = course.Id,
                    courseTitle = CourseData.Title,
                    employeeId = employeeId,
                    score = score,
                    passed = false,
                    passingScore = QuizData.PassingScore,
                    companyId = CourseData.CompanyId
                }
            );
            await db.SaveChangesAsync(ct);
        }

        return Page();
    }
}
