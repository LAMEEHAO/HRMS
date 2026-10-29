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
    ICurrentCompanyContext companyContext,
    IHrmsAuditWriter audit) : PageModel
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
        DateTimeOffset CreatedAt,
        string TargetAudienceType,
        string AudienceSummary,
        bool AutoEnroll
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
            return RedirectToPage("/Learning/MyTraining", new { roleDashboard });
        }

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();

        var courses = await db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId))
            .Include(c => c.Modules)
            .Include(c => c.Quiz)
            .Include(c => c.Enrollments)
            .Include(c => c.TargetDepartments)
                .ThenInclude(td => td.Department)
            .Include(c => c.TargetEmployees)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        AdminCourses = courses.Select(c =>
        {
            var audType = c.TargetAudienceType ?? "ALL";
            var audSummary = audType switch
            {
                "DEPARTMENT" => FormatDeptSummary(c.TargetDepartments),
                "INDIVIDUAL" => $"{c.TargetEmployees.Count(te => te.DeletedAt == null)} Staff",
                _ => "All Employees"
            };

            return new AdminCourseView(
                c.Id,
                c.Title,
                c.Category,
                c.Status,
                c.IsMandatory,
                c.TrainingType,
                c.Modules.Count,
                c.Quiz is not null,
                c.Enrollments.Count,
                c.CreatedAt,
                audType,
                audSummary,
                c.AutoEnroll
            );
        }).ToList();

        return Page();
    }

    private static string FormatDeptSummary(List<CourseTargetDepartment> targets)
    {
        var active = targets.Where(t => t.DeletedAt == null && t.Department != null).ToList();
        if (active.Count == 0) return "No Depts";
        if (active.Count <= 2)
            return string.Join(", ", active.Select(d => d.Department!.DepartmentCode));
        return $"{active.Count} Depts";
    }

    public async Task<IActionResult> OnPostTogglePublishAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        var course = await db.Courses
            .Include(c => c.TargetDepartments)
            .Include(c => c.TargetEmployees)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || (course.CompanyId != null && course.CompanyId != companyId))
        {
            ErrorMessage = "Course not found.";
            return RedirectToPage();
        }

        course.Status = course.Status == "Published" ? "Draft" : "Published";
        course.UpdatedAt = DateTimeOffset.UtcNow;
        var actionOp = course.Status == "Published" ? "publish" : "unpublish";
        audit.Record(
            "Course",
            AuditAction.Update,
            course.Id,
            course.Status == "Published"
                ? $"Published course '{course.Title}'"
                : $"Unpublished course '{course.Title}' to draft",
            new
            {
                operation = actionOp,
                action = actionOp,
                courseTitle = course.Title,
                isPublished = course.Status == "Published",
                status = course.Status,
                targetAudience = course.TargetAudienceType,
                companyId = companyId
            }
        );

        if (course.Status == "Published" && course.AutoEnroll)
        {
            await RunAutoEnrollAsync(course, companyId, ct);
        }

        await db.SaveChangesAsync(ct);

        Message = $"Course '{course.Title}' is now marked as {course.Status}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSyncEnrollmentsAsync(long courseId, CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        var course = await db.Courses
            .Include(c => c.TargetDepartments)
            .Include(c => c.TargetEmployees)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null || (course.CompanyId != null && course.CompanyId != companyId))
        {
            ErrorMessage = "Course not found.";
            return RedirectToPage();
        }

        var addedCount = await RunAutoEnrollAsync(course, companyId, ct);
        audit.Record(
            "Course",
            AuditAction.Update,
            course.Id,
            $"Assigned target audience & enrolled {addedCount} employee(s) for course '{course.Title}'",
            new
            {
                operation = "assign",
                action = "assign",
                courseTitle = course.Title,
                targetAudience = course.TargetAudienceType,
                enrolledCount = addedCount,
                companyId = companyId
            }
        );
        await db.SaveChangesAsync(ct);

        Message = addedCount > 0
            ? $"Successfully assigned and enrolled {addedCount} target employee(s) in '{course.Title}'."
            : $"All targeted employees are already enrolled in '{course.Title}'.";

        return RedirectToPage();
    }

    private async Task<int> RunAutoEnrollAsync(Course course, long? companyId, CancellationToken ct)
    {
        List<long> targetEmployeeIds = new();

        if (course.TargetAudienceType == "ALL")
        {
            targetEmployeeIds = await db.Employees
                .Where(e => (companyId == null || e.CompanyId == companyId.Value) && e.DeletedAt == null && e.IsActive)
                .Select(e => e.Id)
                .ToListAsync(ct);
        }
        else if (course.TargetAudienceType == "DEPARTMENT")
        {
            var deptIds = course.TargetDepartments
                .Where(td => td.DeletedAt == null)
                .Select(td => td.DepartmentId)
                .ToList();

            if (deptIds.Count > 0)
            {
                targetEmployeeIds = await db.Employees
                    .Where(e => (companyId == null || e.CompanyId == companyId.Value) && e.DeletedAt == null && e.IsActive && deptIds.Contains(e.DepartmentId))
                    .Select(e => e.Id)
                    .ToListAsync(ct);
            }
        }
        else if (course.TargetAudienceType == "INDIVIDUAL")
        {
            targetEmployeeIds = course.TargetEmployees
                .Where(te => te.DeletedAt == null)
                .Select(te => te.EmployeeId)
                .ToList();
        }

        if (targetEmployeeIds.Count == 0) return 0;

        var alreadyEnrolled = await db.CourseEnrollments
            .Where(e => e.CourseId == course.Id && targetEmployeeIds.Contains(e.EmployeeId) && e.DeletedAt == null)
            .Select(e => e.EmployeeId)
            .ToHashSetAsync(ct);

        var newTargetIds = targetEmployeeIds.Where(id => !alreadyEnrolled.Contains(id)).ToList();
        var dueDate = course.DueDays.HasValue && course.DueDays.Value > 0
            ? (DateTimeOffset?)DateTimeOffset.UtcNow.AddDays(course.DueDays.Value)
            : null;

        foreach (var empId in newTargetIds)
        {
            db.CourseEnrollments.Add(new CourseEnrollment
            {
                CompanyId = companyId ?? 1,
                CourseId = course.Id,
                EmployeeId = empId,
                Status = "In Progress",
                ProgressPercentage = 0,
                CompletedItemsCsv = "",
                EnrolledAt = DateTimeOffset.UtcNow,
                DueDate = dueDate,
                CreatedAt = DateTimeOffset.UtcNow
            });
        }

        return newTargetIds.Count;
    }
}
