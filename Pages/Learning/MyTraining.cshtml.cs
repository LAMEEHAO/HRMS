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
public sealed class MyTrainingModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }

    public List<ActionRequiredView> ActionRequired { get; private set; } = new();
    public List<InProgressView> InProgress { get; private set; } = new();
    public List<CompletedView> Completed { get; private set; } = new();

    public int InProgressCount => InProgress.Count;
    public int ActionRequiredCount => ActionRequired.Count;
    public int CompletedCount => Completed.Count;

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed record ActionRequiredView(
        long CourseId,
        string Title,
        string? Description,
        int? DurationMinutes,
        string? ThumbnailUrl,
        bool IsEnrolled,
        int ProgressPercentage,
        DateTimeOffset? DueDate = null
    );

    public sealed record InProgressView(
        long CourseId,
        long EnrollmentId,
        string Title,
        string? Category,
        string? ThumbnailUrl,
        int ProgressPercentage,
        DateTimeOffset EnrolledAt,
        DateTimeOffset? DueDate = null
    );

    public sealed record CompletedView(
        long CourseId,
        long EnrollmentId,
        string Title,
        string? Category,
        string? ThumbnailUrl,
        int? QuizScore,
        DateTimeOffset? CompletedDate,
        long? CertificateId,
        string? CertificateCode,
        DateTimeOffset? ExpiryDate
    );

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "my-training", ct);
        if (access is null)
        {
            access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
            if (access is null) return Forbid();
        }

        var manageAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        CanManage = manageAccess is not null && (manageAccess.CanCreate || manageAccess.CanEdit);

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        var employeeId = GetCurrentEmployeeId();

        if (employeeId.HasValue)
        {
            var emp = await db.Employees
                .AsNoTracking()
                .Where(e => e.Id == employeeId.Value)
                .Select(e => new { e.Id, e.DepartmentId })
                .FirstOrDefaultAsync(ct);

            var curEmpId = emp?.Id ?? 0;
            var curDeptId = emp?.DepartmentId ?? 0;

            var myEnrollments = await db.CourseEnrollments
                .AsNoTracking()
                .Include(e => e.Course)
                .Include(e => e.Certificate)
                .Where(e => e.EmployeeId == employeeId.Value && e.DeletedAt == null && e.Course != null && e.Course.DeletedAt == null)
                .OrderByDescending(e => e.EnrolledAt)
                .ToListAsync(ct);

            InProgress = myEnrollments
                .Where(e => e.Status == "In Progress")
                .Select(e => new InProgressView(
                    e.CourseId,
                    e.Id,
                    e.Course!.Title,
                    e.Course.Category,
                    e.Course.ThumbnailUrl,
                    e.ProgressPercentage,
                    e.EnrolledAt,
                    e.DueDate
                )).ToList();

            Completed = myEnrollments
                .Where(e => e.Status == "Completed")
                .Select(e => new CompletedView(
                    e.CourseId,
                    e.Id,
                    e.Course!.Title,
                    e.Course.Category,
                    e.Course.ThumbnailUrl,
                    e.QuizScore,
                    e.CompletionDate,
                    e.Certificate?.Id,
                    e.Certificate?.CertificateCode,
                    e.Certificate?.ExpiryDate
                )).ToList();

            var completedCourseIds = Completed.Select(c => c.CourseId).ToHashSet();
            var mandatoryCourses = await db.Courses
                .AsNoTracking()
                .Where(c => c.DeletedAt == null && c.Status == "Published" && c.IsMandatory && (c.CompanyId == null || c.CompanyId == companyId))
                .Where(c =>
                    c.TargetAudienceType == "ALL" ||
                    (c.TargetAudienceType == "DEPARTMENT" && c.TargetDepartments.Any(td => td.DepartmentId == curDeptId && td.DeletedAt == null)) ||
                    (c.TargetAudienceType == "INDIVIDUAL" && c.TargetEmployees.Any(te => te.EmployeeId == curEmpId && te.DeletedAt == null))
                )
                .ToListAsync(ct);

            var enrollmentDict = myEnrollments.ToDictionary(e => e.CourseId, e => e);
            ActionRequired = mandatoryCourses
                .Where(c => !completedCourseIds.Contains(c.Id))
                .Select(c =>
                {
                    var isEnrolled = enrollmentDict.TryGetValue(c.Id, out var enr);
                    return new ActionRequiredView(
                        c.Id,
                        c.Title,
                        c.Description,
                        c.DurationMinutes,
                        c.ThumbnailUrl,
                        isEnrolled,
                        enr?.ProgressPercentage ?? 0,
                        enr?.DueDate
                    );
                }).ToList();
        }

        return Page();
    }

    private long? GetCurrentEmployeeId()
    {
        var claim = User.FindFirstValue("employee_id");
        return long.TryParse(claim, out var empId) ? empId : null;
    }
}
