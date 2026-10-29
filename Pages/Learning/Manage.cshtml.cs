using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class ManageModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }

    public List<AdminCourseView> AdminCourses { get; private set; } = new();

    public int TotalCourses => AdminCourses.Count;
    public int PublishedCourses => AdminCourses.Count(c => c.Status == "Published");
    public int DraftCourses => AdminCourses.Count(c => c.Status == "Draft");
    public int TotalEnrollments => AdminCourses.Sum(c => c.EnrollmentsCount);

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed record AdminCourseView(
        long Id,
        string Title,
        string? Category,
        string Status,
        bool IsMandatory,
        string TrainingType,
        int ModulesCount,
        bool HasQuiz,
        int EnrollmentsCount,
        DateTimeOffset CreatedAt
    );

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (access is null)
        {
            access = await navigation.GetModuleAccessAsync(User, "course-catalogue", ct);
            if (access is null) return Forbid();
        }

        CanManage = access.CanCreate || access.CanEdit;
        if (!CanManage)
        {
            // If employee does not have manage rights, redirect to My Training
            return RedirectToPage("/Learning/MyTraining", new { roleDashboard });
        }

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();

        var courses = await db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId))
            .Include(c => c.Modules)
            .Include(c => c.Quiz)
            .Include(c => c.Enrollments)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        AdminCourses = courses.Select(c => new AdminCourseView(
            c.Id,
            c.Title,
            c.Category,
            c.Status,
            c.IsMandatory,
            c.TrainingType,
            c.Modules.Count,
            c.Quiz is not null,
            c.Enrollments.Count,
            c.CreatedAt
        )).ToList();

        return Page();
    }

    public async Task<IActionResult> OnPostTogglePublishAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);
        if (course is null || (course.CompanyId != null && course.CompanyId != companyId))
        {
            ErrorMessage = "Course not found.";
            return RedirectToPage();
        }

        course.Status = course.Status == "Published" ? "Draft" : "Published";
        course.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        Message = $"Course '{course.Title}' is now marked as {course.Status}.";
        return RedirectToPage();
    }
}
