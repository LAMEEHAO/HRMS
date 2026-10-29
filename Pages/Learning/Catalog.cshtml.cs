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
public sealed class CatalogModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public string? SelectedCategory { get; private set; }
    public string? SearchQuery { get; private set; }

    public List<CourseCardView> CatalogCourses { get; private set; } = new();
    public List<string> Categories { get; private set; } = new();

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed record CourseCardView(
        long Id,
        string Title,
        string? Category,
        string? Description,
        int? DurationMinutes,
        bool IsMandatory,
        string TrainingType,
        string? ThumbnailUrl,
        int ModulesCount,
        bool HasQuiz,
        bool IsEnrolled,
        string? EnrollmentStatus,
        int ProgressPercentage
    );

    public async Task<IActionResult> OnGetAsync(
        string? roleDashboard,
        string? category,
        string? q,
        CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "course-catalogue", ct);
        if (access is null)
        {
            access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
            if (access is null) return Forbid();
        }

        CanManage = access.CanCreate || access.CanEdit;
        SelectedCategory = category;
        SearchQuery = q;

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        var employeeId = GetCurrentEmployeeId();

        var query = db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && c.Status == "Published" && (c.CompanyId == null || c.CompanyId == companyId));

        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(c => c.Category == category);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(c => c.Title.Contains(term) || (c.Description != null && c.Description.Contains(term)));
        }

        var courses = await query
            .Include(c => c.Modules)
            .Include(c => c.Quiz)
            .OrderByDescending(c => c.IsMandatory)
            .ThenBy(c => c.Title)
            .ToListAsync(ct);

        var enrollments = new Dictionary<long, CourseEnrollment>();
        if (employeeId.HasValue)
        {
            var list = await db.CourseEnrollments
                .AsNoTracking()
                .Where(e => e.EmployeeId == employeeId.Value && e.DeletedAt == null)
                .ToListAsync(ct);
            enrollments = list.ToDictionary(e => e.CourseId, e => e);
        }

        CatalogCourses = courses.Select(c =>
        {
            var isEnrolled = enrollments.TryGetValue(c.Id, out var enrollment);
            return new CourseCardView(
                c.Id,
                c.Title,
                c.Category,
                c.Description,
                c.DurationMinutes,
                c.IsMandatory,
                c.TrainingType,
                c.ThumbnailUrl,
                c.Modules.Count,
                c.Quiz is not null,
                isEnrolled,
                enrollment?.Status,
                enrollment?.ProgressPercentage ?? 0
            );
        }).ToList();

        Categories = await db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && c.Status == "Published" && (c.CompanyId == null || c.CompanyId == companyId) && c.Category != null)
            .Select(c => c.Category!)
            .Distinct()
            .OrderBy(c => c)
            .ToListAsync(ct);

        return Page();
    }

    public async Task<IActionResult> OnPostEnrollAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        var employeeId = GetCurrentEmployeeId();
        if (!companyId.HasValue || !employeeId.HasValue)
        {
            ErrorMessage = "You must be linked to an employee record in the current company to enroll.";
            return RedirectToPage(new { category = SelectedCategory, q = SearchQuery });
        }

        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);
        if (course is null || course.Status != "Published")
        {
            ErrorMessage = "Course is not available for enrollment.";
            return RedirectToPage(new { category = SelectedCategory, q = SearchQuery });
        }

        var existing = await db.CourseEnrollments
            .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId.Value && e.DeletedAt == null, ct);

        if (existing is null)
        {
            var userId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? (long?)uid : null;
            var enrollment = new CourseEnrollment
            {
                CompanyId = companyId.Value,
                CourseId = courseId,
                EmployeeId = employeeId.Value,
                UserId = userId,
                Status = "In Progress",
                ProgressPercentage = 0,
                CompletedItemsCsv = string.Empty,
                EnrolledAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.CourseEnrollments.Add(enrollment);
            await db.SaveChangesAsync(ct);
            Message = $"Successfully enrolled in '{course.Title}'! You can begin learning now.";
        }
        else
        {
            Message = "You are already enrolled in this course.";
        }

        return RedirectToPage("/Learning/Player", new { courseId });
    }

    private long? GetCurrentEmployeeId()
    {
        var claim = User.FindFirstValue("employee_id");
        return long.TryParse(claim, out var empId) ? empId : null;
    }
}
