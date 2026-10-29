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
    ICurrentCompanyContext companyContext,
    IHrmsAuditWriter audit) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool IsManager { get; private set; }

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
        DateTimeOffset? DueDate = null,
        bool IsRecertificationDue = false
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
        DateTimeOffset? ExpiryDate,
        bool IsExpired,
        int? DaysUntilExpiry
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
            IsManager = CanManage ||
                await db.Employees.AnyAsync(e => e.SuperiorId == employeeId.Value && e.DeletedAt == null, ct) ||
                await db.Departments.AnyAsync(d => d.DepartmentHeadId == employeeId.Value && d.DeletedAt == null, ct);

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

            var now = DateTimeOffset.UtcNow;
            Completed = myEnrollments
                .Where(e => e.Status == "Completed")
                .Select(e =>
                {
                    var isExpired = e.Certificate?.ExpiryDate.HasValue == true && e.Certificate.ExpiryDate.Value < now;
                    var daysUntil = e.Certificate?.ExpiryDate.HasValue == true
                        ? (int)Math.Ceiling((e.Certificate.ExpiryDate.Value - now).TotalDays)
                        : (int?)null;

                    return new CompletedView(
                        e.CourseId,
                        e.Id,
                        e.Course!.Title,
                        e.Course.Category,
                        e.Course.ThumbnailUrl,
                        e.QuizScore,
                        e.CompletionDate,
                        e.Certificate?.Id,
                        e.Certificate?.CertificateCode,
                        e.Certificate?.ExpiryDate,
                        isExpired,
                        daysUntil
                    );
                }).ToList();

            // A course is genuinely complete if completed AND the certificate has not expired
            var activeValidCompletedCourseIds = Completed
                .Where(c => !c.IsExpired)
                .Select(c => c.CourseId)
                .ToHashSet();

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
                .Where(c => !activeValidCompletedCourseIds.Contains(c.Id))
                .Select(c =>
                {
                    var isEnrolled = enrollmentDict.TryGetValue(c.Id, out var enr);
                    var isExpiredRefresher = enr?.Certificate?.ExpiryDate.HasValue == true && enr.Certificate.ExpiryDate.Value < now;

                    return new ActionRequiredView(
                        c.Id,
                        c.Title,
                        c.Description,
                        c.DurationMinutes,
                        c.ThumbnailUrl,
                        isEnrolled && !isExpiredRefresher,
                        isExpiredRefresher ? 0 : (enr?.ProgressPercentage ?? 0),
                        enr?.DueDate,
                        isExpiredRefresher
                    );
                }).ToList();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostRecertifyAsync(long courseId, CancellationToken ct)
    {
        var employeeId = GetCurrentEmployeeId();
        if (!employeeId.HasValue) return Forbid();

        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);
        if (course is null) return NotFound();

        var enrollment = await db.CourseEnrollments
            .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId.Value && e.DeletedAt == null, ct);

        if (enrollment is null)
        {
            var companyId = companyContext.CompanyId ?? User.GetCompanyId();
            enrollment = new CourseEnrollment
            {
                CompanyId = companyId ?? 1,
                CourseId = courseId,
                EmployeeId = employeeId.Value,
                Status = "In Progress",
                ProgressPercentage = 0,
                CompletedItemsCsv = string.Empty,
                EnrolledAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.CourseEnrollments.Add(enrollment);
        }
        else
        {
            enrollment.Status = "In Progress";
            enrollment.ProgressPercentage = 0;
            enrollment.CompletedItemsCsv = string.Empty;
            enrollment.QuizScore = null;
            enrollment.CompletionDate = null;
            enrollment.EnrolledAt = DateTimeOffset.UtcNow;
            enrollment.DueDate = course.DueDays.HasValue && course.DueDays.Value > 0
                ? DateTimeOffset.UtcNow.AddDays(course.DueDays.Value)
                : DateTimeOffset.UtcNow.AddDays(30);
            enrollment.UpdatedAt = DateTimeOffset.UtcNow;
        }

        audit.Record(
            "CourseEnrollment",
            AuditAction.Update,
            enrollment.Id,
            $"Activated annual recertification refresher for course '{course.Title}'",
            new
            {
                action = "recertify",
                courseId = course.Id,
                courseTitle = course.Title,
                employeeId = employeeId.Value,
                companyId = enrollment.CompanyId
            }
        );
        await db.SaveChangesAsync(ct);
        Message = $"Refresher enrollment activated for '{course.Title}'. Complete the modules and assessment to renew your certificate.";
        return RedirectToPage("/Learning/Player", new { courseId });
    }

    private long? GetCurrentEmployeeId()
    {
        var claim = User.FindFirstValue("employee_id");
        return long.TryParse(claim, out var empId) ? empId : null;
    }
}
