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
public sealed class PlayerModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    CourseCertificateService certificateService,
    ICurrentCompanyContext companyContext) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public Course CourseData { get; private set; } = null!;
    public CourseModule? ActiveModule { get; private set; }
    public CourseEnrollment? Enrollment { get; private set; }
    public HashSet<string> CompletedModuleIds { get; private set; } = new();
    public bool IsActiveModuleCompleted => ActiveModule != null && CompletedModuleIds.Contains(ActiveModule.Id.ToString());
    public CourseModule? NextModule { get; private set; }
    public CourseModule? PrevModule { get; private set; }

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(
        long courseId,
        long? moduleId,
        string? roleDashboard,
        CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();

        var course = await db.Courses
            .Include(c => c.Modules.OrderBy(m => m.SortOrder))
                .ThenInclude(m => m.Blocks.OrderBy(b => b.SortOrder))
            .Include(c => c.Quiz)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null) return NotFound();
        CourseData = course;

        var employeeIdStr = User.FindFirstValue("employee_id");
        if (long.TryParse(employeeIdStr, out var employeeId) && employeeId > 0)
        {
            Enrollment = await db.CourseEnrollments
                .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId && e.DeletedAt == null, ct);

            // Auto-enroll if not enrolled yet
            if (Enrollment is null)
            {
                var companyId = companyContext.CompanyId ?? User.GetCompanyId() ?? 1;
                var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
                long.TryParse(userIdStr, out var userId);

                Enrollment = new CourseEnrollment
                {
                    CompanyId = companyId,
                    CourseId = courseId,
                    EmployeeId = employeeId,
                    UserId = userId > 0 ? userId : null,
                    Status = "In Progress",
                    ProgressPercentage = 0,
                    CompletedItemsCsv = string.Empty,
                    EnrolledAt = DateTimeOffset.UtcNow,
                    CreatedAt = DateTimeOffset.UtcNow
                };
                db.CourseEnrollments.Add(Enrollment);
                await db.SaveChangesAsync(ct);
            }

            if (!string.IsNullOrWhiteSpace(Enrollment.CompletedItemsCsv))
            {
                CompletedModuleIds = Enrollment.CompletedItemsCsv
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToHashSet();
            }
        }

        if (course.Modules.Count == 0)
        {
            return Page();
        }

        if (moduleId.HasValue)
        {
            ActiveModule = course.Modules.FirstOrDefault(m => m.Id == moduleId.Value) ?? course.Modules[0];
        }
        else
        {
            // Find first uncompleted module, or default to first
            ActiveModule = course.Modules.FirstOrDefault(m => !CompletedModuleIds.Contains(m.Id.ToString())) ?? course.Modules[0];
        }

        var activeIndex = course.Modules.IndexOf(ActiveModule);
        if (activeIndex > 0) PrevModule = course.Modules[activeIndex - 1];
        if (activeIndex < course.Modules.Count - 1) NextModule = course.Modules[activeIndex + 1];

        return Page();
    }

    public async Task<IActionResult> OnPostCompleteAsync(
        long courseId,
        long moduleId,
        string? roleDashboard,
        CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();

        var employeeIdStr = User.FindFirstValue("employee_id");
        if (!long.TryParse(employeeIdStr, out var employeeId) || employeeId <= 0)
        {
            return RedirectToPage(new { roleDashboard, courseId, moduleId });
        }

        var course = await db.Courses
            .Include(c => c.Modules.OrderBy(m => m.SortOrder))
            .Include(c => c.Quiz)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null) return NotFound();

        var enrollment = await db.CourseEnrollments
            .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId && e.DeletedAt == null, ct);

        if (enrollment is null) return RedirectToPage("/Learning/Index", new { roleDashboard });

        var completed = (enrollment.CompletedItemsCsv ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet();

        completed.Add(moduleId.ToString());
        enrollment.CompletedItemsCsv = string.Join(",", completed);

        var totalItems = course.Modules.Count + (course.Quiz != null ? 1 : 0);
        var progress = totalItems == 0 ? 100 : (int)Math.Round(completed.Count * 100.0 / totalItems);
        enrollment.ProgressPercentage = Math.Min(progress, 100);
        enrollment.UpdatedAt = DateTimeOffset.UtcNow;

        // If course has no quiz and all modules completed -> Course Completed!
        if (course.Quiz is null && completed.Count >= course.Modules.Count)
        {
            enrollment.Status = "Completed";
            enrollment.ProgressPercentage = 100;
            enrollment.CompletionDate = DateTimeOffset.UtcNow;
            var cert = await certificateService.IssueIfNotExistsAsync(enrollment, course, ct);
            await db.SaveChangesAsync(ct);

            Message = $"🎉 Congratulations! You have completed '{course.Title}'!";
            if (cert is not null)
            {
                return RedirectToPage("/Learning/Certificate", new { roleDashboard, certificateId = cert.Id });
            }
            return RedirectToPage("/Learning/Index", new { roleDashboard, tab = "my-learning" });
        }

        await db.SaveChangesAsync(ct);

        // Find next module
        var currentModIndex = course.Modules.FindIndex(m => m.Id == moduleId);
        if (currentModIndex >= 0 && currentModIndex < course.Modules.Count - 1)
        {
            var nextMod = course.Modules[currentModIndex + 1];
            return RedirectToPage(new { roleDashboard, courseId, moduleId = nextMod.Id });
        }

        // All modules completed, go to quiz if present
        if (course.Quiz != null)
        {
            return RedirectToPage("/Learning/Quiz", new { roleDashboard, courseId });
        }

        return RedirectToPage("/Learning/Index", new { roleDashboard, tab = "my-learning" });
    }

    public static string? GetVideoEmbedUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        var yt = System.Text.RegularExpressions.Regex.Match(url,
            @"(?:youtube\.com/watch\?v=|youtu\.be/|youtube\.com/embed/)([\w-]{6,})");
        if (yt.Success) return $"https://www.youtube.com/embed/{yt.Groups[1].Value}";

        var vimeo = System.Text.RegularExpressions.Regex.Match(url,
            @"vimeo\.com/(?:video/)?(\d+)");
        if (vimeo.Success) return $"https://player.vimeo.com/video/{vimeo.Groups[1].Value}";

        return null;
    }
}
