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
    ICurrentCompanyContext companyContext,
    ICourseAccessService courseAccess,
    IHrmsAuditWriter audit) : PageModel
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
        int ProgressPercentage,
        string TargetAudienceType = "ALL"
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

        var manageAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        CanManage = manageAccess is not null && (manageAccess.CanCreate || manageAccess.CanEdit);
        SelectedCategory = category;
        SearchQuery = q;

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var employeeId = GetCurrentEmployeeId();

        long? employeeDepartmentId = null;
        if (employeeId.HasValue)
        {
            employeeDepartmentId = await db.Employees
                .Where(e => e.Id == employeeId.Value && e.CompanyId == companyId.Value)
                .Select(e => (long?)e.DepartmentId)
                .FirstOrDefaultAsync(ct);
        }

        var query = db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && c.Status == "Published" && (c.CompanyId == null || c.CompanyId == companyId.Value));

        // If not manager, enforce Target Audience scope
        if (!CanManage)
        {
            var curEmpId = employeeId ?? 0;
            var curDeptId = employeeDepartmentId ?? 0;

            query = query.Where(c =>
                c.TargetAudienceType == "ALL" ||
                (c.TargetAudienceType == "DEPARTMENT" && c.TargetDepartments.Any(td => td.DepartmentId == curDeptId && td.DeletedAt == null)) ||
                (c.TargetAudienceType == "INDIVIDUAL" && c.TargetEmployees.Any(te => te.EmployeeId == curEmpId && te.DeletedAt == null))
            );
        }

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
                .Where(e => e.EmployeeId == employeeId.Value && e.CompanyId == companyId.Value && e.DeletedAt == null)
                .ToListAsync(ct);
            enrollments = list.ToDictionary(e => e.CourseId, e => e);
        }

        CatalogCourses = courses.Select(c =>
        {
            var isEnrolled = enrollments.TryGetValue(c.Id, out var enrollment);
            var safeThumb = LearningUrlValidator.SanitizeRenderUrl(c.ThumbnailUrl);

            return new CourseCardView(
                c.Id,
                c.Title,
                c.Category,
                c.Description,
                c.DurationMinutes,
                c.IsMandatory,
                c.TrainingType,
                safeThumb,
                c.Modules.Count(m => m.DeletedAt == null),
                c.Quiz is not null && c.Quiz.DeletedAt == null,
                isEnrolled,
                enrollment?.Status,
                enrollment?.ProgressPercentage ?? 0,
                c.TargetAudienceType ?? "ALL"
            );
        }).ToList();

        Categories = await db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && c.Status == "Published" && (c.CompanyId == null || c.CompanyId == companyId.Value) && c.Category != null)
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

        var access = await courseAccess.ValidateCourseAccessAsync(courseId, User, ct);
        if (access.IsNotFound)
        {
            ErrorMessage = "Course is not available for enrollment.";
            return RedirectToPage(new { category = SelectedCategory, q = SearchQuery });
        }
        if (access.IsForbidden || !access.IsAllowed)
        {
            ErrorMessage = access.FailureReason ?? "Access denied.";
            return RedirectToPage(new { category = SelectedCategory, q = SearchQuery });
        }

        var course = access.Course!;

        // B.2: Self-enrolment is allowed ONLY for published courses with TargetAudienceType ALL visible to caller's company.
        // Targeted courses (DEPARTMENT, INDIVIDUAL) are entered only through assignment.
        if (!string.Equals(course.TargetAudienceType ?? "ALL", "ALL", StringComparison.OrdinalIgnoreCase))
        {
            ErrorMessage = "Targeted courses are entered only through assignment.";
            return RedirectToPage(new { category = SelectedCategory, q = SearchQuery });
        }

        var enrollment = await courseAccess.EnrollAsync(courseId, User, ct);
        if (enrollment is null)
        {
            ErrorMessage = "Unable to enroll in course.";
            return RedirectToPage(new { category = SelectedCategory, q = SearchQuery });
        }

        Message = $"Successfully enrolled in '{course.Title}'! You can begin learning now.";
        return RedirectToPage("/Learning/Player", new { courseId });
    }

    private long? GetCurrentEmployeeId()
    {
        var claim = User.FindFirstValue("employee_id");
        return long.TryParse(claim, out var empId) ? empId : null;
    }
}
