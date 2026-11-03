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
    ICourseAccessService courseAccess,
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
        int? QuizScore,
        bool? QuizPassed,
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
        bool? QuizPassed,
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
        if (!companyId.HasValue) return Forbid();

        var employeeId = GetCurrentEmployeeId();

        if (employeeId.HasValue)
        {
            IsManager = CanManage ||
                await db.Employees.AnyAsync(e => e.SuperiorId == employeeId.Value && e.CompanyId == companyId.Value && e.DeletedAt == null, ct) ||
                await db.Departments.AnyAsync(d => d.DepartmentHeadId == employeeId.Value && d.CompanyId == companyId.Value && d.DeletedAt == null, ct);

            var emp = await db.Employees
                .AsNoTracking()
                .Where(e => e.Id == employeeId.Value && e.CompanyId == companyId.Value)
                .Select(e => new { e.Id, e.DepartmentId })
                .FirstOrDefaultAsync(ct);

            var curEmpId = emp?.Id ?? 0;
            var curDeptId = emp?.DepartmentId ?? 0;

            var myEnrollments = await db.CourseEnrollments
                .AsNoTracking()
                .Include(e => e.Course)
                    .ThenInclude(c => c!.Quizzes)
                .Include(e => e.Certificates)
                .Include(e => e.Progress)
                .Where(e => e.EmployeeId == employeeId.Value && e.CompanyId == companyId.Value && e.DeletedAt == null && e.Course != null && e.Course.DeletedAt == null)
                .OrderByDescending(e => e.EnrolledAt)
                .ToListAsync(ct);

            InProgress = myEnrollments
                .Where(e => e.Status == "In Progress")
                .Select(e =>
                {
                    var passingScore = e.Course?.Quiz?.PassingScore ?? 80;
                    var quizPassed = e.QuizScore.HasValue ? (e.QuizScore.Value >= passingScore) : (bool?)null;
                    return new InProgressView(
                        e.CourseId,
                        e.Id,
                        e.Course!.Title,
                        e.Course.Category,
                        e.Course.ThumbnailUrl,
                        e.ProgressPercentage,
                        e.QuizScore,
                        quizPassed,
                        e.EnrolledAt,
                        e.DueDate
                    );
                }).ToList();

            var now = DateTimeOffset.UtcNow;
            Completed = myEnrollments
                .Where(e => e.Status == "Completed")
                .Select(e =>
                {
                    var activeCert = e.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
                    var isExpired = activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value < now;
                    var daysUntil = activeCert?.ExpiryDate.HasValue == true
                        ? (int)Math.Ceiling((activeCert.ExpiryDate.Value - now).TotalDays)
                        : (int?)null;
                    var passingScore = e.Course?.Quiz?.PassingScore ?? 80;
                    var quizPassed = e.QuizScore.HasValue ? (e.QuizScore.Value >= passingScore || activeCert != null) : (bool?)null;

                    return new CompletedView(
                        e.CourseId,
                        e.Id,
                        e.Course!.Title,
                        e.Course.Category,
                        e.Course.ThumbnailUrl,
                        e.QuizScore,
                        quizPassed,
                        e.CompletionDate,
                        activeCert?.Id,
                        activeCert?.CertificateCode,
                        activeCert?.ExpiryDate,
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
                .Where(c => c.DeletedAt == null && c.Status == "Published" && c.IsMandatory && (c.CompanyId == null || c.CompanyId == companyId.Value))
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
                    var activeCert = enr?.Certificates.FirstOrDefault(cert => cert.DeletedAt == null && cert.SupersededAt == null);
                    var isExpiredRefresher = activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value < now;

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
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var employeeId = GetCurrentEmployeeId();
        if (!employeeId.HasValue) return Forbid();

        var access = await courseAccess.ValidateCourseAccessAsync(courseId, User, ct);
        if (access.IsNotFound) return NotFound();
        if (access.IsForbidden || !access.IsAllowed) return Forbid();

        var course = access.Course!;

        var enrollment = await db.CourseEnrollments
            .Include(e => e.Certificates)
            .Include(e => e.Progress)
            .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId.Value && e.DeletedAt == null, ct);

        if (enrollment is null)
        {
            ErrorMessage = "You must be enrolled and previously completed to initiate recertification.";
            return RedirectToPage();
        }

        // Refuse when a recertification is already active (RecertStartedAt has a value)
        if (enrollment.RecertStartedAt.HasValue)
        {
            ErrorMessage = "A recertification cycle is already in progress for this course.";
            Message = ErrorMessage;
            return RedirectToPage();
        }

        var activeCert = enrollment.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
        var now = DateTimeOffset.UtcNow;

        // F.2: Recertify is allowed only when the certificate is expired or expires within window (default 60 days)
        if (!CourseCertificateService.IsEligibleForRecertification(activeCert, now))
        {
            ErrorMessage = "Recertification is only available when your certificate has expired or expires within 60 days.";
            return RedirectToPage();
        }

        // F.2 & Items 2-4: Track recertification cycle and start timestamp
        enrollment.RecertCycle = (enrollment.RecertCycle <= 0 ? 1 : enrollment.RecertCycle) + 1;
        enrollment.RecertStartedAt = now;

        // F.2: It must NOT flip a compliant learner back to In Progress while the old certificate is still valid
        var isExpired = activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value <= now;
        if (isExpired)
        {
            enrollment.Status = "In Progress";
        }

        // Reset module progress for the new recertification cycle (F.3)
        var existingProgress = await db.CourseEnrollmentProgress
            .Where(p => p.EnrollmentId == enrollment.Id)
            .ToListAsync(ct);
        db.CourseEnrollmentProgress.RemoveRange(existingProgress);
        enrollment.Progress.Clear();

        enrollment.ProgressPercentage = 0;
        enrollment.DueDate = course.DueDays.HasValue && course.DueDays.Value > 0
            ? now.AddDays(course.DueDays.Value)
            : now.AddDays(30);
        enrollment.UpdatedAt = now;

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
                isExpiredPriorToRenewal = isExpired,
                certificateCode = activeCert?.CertificateCode,
                companyId = companyId.Value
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
