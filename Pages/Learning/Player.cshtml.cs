using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class PlayerModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    CourseCertificateService certificateService,
    ICourseAccessService courseAccess,
    IHrmsAuditWriter audit,
    ISkillEarningService? skillEarningService = null) : PageModel
{
    private readonly ISkillEarningService skillEarningService = skillEarningService ?? new SkillEarningService(db, audit);
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public Course CourseData { get; private set; } = null!;
    public CourseModule? ActiveModule { get; private set; }
    public CourseEnrollment? Enrollment { get; private set; }
    public HashSet<string> CompletedModuleIds { get; private set; } = new();
    public bool IsActiveModuleCompleted => ActiveModule != null && CompletedModuleIds.Contains(ActiveModule.Id.ToString());
    public CourseModule? NextModule { get; private set; }
    public CourseModule? PrevModule { get; private set; }
    public bool CanSelfEnroll { get; private set; }
    public bool AllModulesCompleted { get; private set; }
    public int VersionNo { get; private set; } = 1;
    public bool IsLockedByAvailability { get; private set; }
    public bool IsUpcomingLock { get; private set; }
    public bool IsExpiredLock { get; private set; }
    public DateOnly? AvailableFrom { get; private set; }
    public DateOnly? AvailableUntil { get; private set; }

    [BindProperty(SupportsGet = true)]
    public long? EnrollmentId { get; set; }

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

        var access = await courseAccess.ValidateCourseAccessAsync(courseId, User, EnrollmentId, ct);
        if (access.IsNotFound) return NotFound();
        if (access.IsForbidden || !access.IsAllowed) return Forbid();

        var course = access.Course!;
        CourseData = course;
        AvailableFrom = access.AvailableFrom;
        AvailableUntil = access.AvailableUntil;

        var employeeId = access.EmployeeId;
        if (employeeId.HasValue && employeeId.Value > 0 && access.Enrollment is not null)
        {
            Enrollment = await db.CourseEnrollments
                .AsSplitQuery()
                .Include(e => e.Certificates)
                .Include(e => e.Progress)
                .Include(e => e.Version)
                .FirstOrDefaultAsync(e => e.Id == access.Enrollment.Id && e.DeletedAt == null, ct);
        }

        if (Enrollment is not null)
        {
            EnrollmentId = Enrollment.Id;
            var validModuleIds = course.Modules.Where(m => m.DeletedAt == null).Select(m => m.Id).ToHashSet();
            CompletedModuleIds = Enrollment.Progress
                .Where(p => validModuleIds.Contains(p.ModuleId))
                .Select(p => p.ModuleId.ToString())
                .ToHashSet();

            AllModulesCompleted = validModuleIds.Count > 0 && validModuleIds.All(id => CompletedModuleIds.Contains(id.ToString()));
        }
        else if (employeeId.HasValue && employeeId.Value > 0)
        {
            CanSelfEnroll = await courseAccess.CanSelfEnrollAsync(course, User, ct);
        }

        VersionNo = Enrollment?.Version?.VersionNo
            ?? course.Versions.Where(v => v.Status == "Published" && v.DeletedAt == null).OrderByDescending(v => v.VersionNo).Select(v => (int?)v.VersionNo).FirstOrDefault()
            ?? course.LatestVersion?.VersionNo
            ?? 1;

        if (access.IsUpcoming || access.IsExpired)
        {
            IsLockedByAvailability = true;
            IsUpcomingLock = access.IsUpcoming;
            IsExpiredLock = access.IsExpired;
            ErrorMessage ??= access.IsUpcoming && AvailableFrom.HasValue
                ? Loc.T("This course opens on {0}. You have been pre-assigned and can start on the opening date.", AvailableFrom.Value.ToString("dd MMM yyyy"))
                : (access.IsExpired && AvailableUntil.HasValue
                    ? Loc.T("This course closed on {0} and is no longer available to complete.", AvailableUntil.Value.ToString("dd MMM yyyy"))
                    : Loc.T("This course is currently locked."));
        }

        if (course.Modules.Count == 0)
        {
            return Page();
        }

        if (moduleId.HasValue)
        {
            ActiveModule = course.Modules.FirstOrDefault(m => m.Id == moduleId.Value && m.DeletedAt == null)
                ?? course.Modules.FirstOrDefault(m => m.DeletedAt == null);
        }
        else
        {
            // Find first uncompleted module, or default to first active
            ActiveModule = course.Modules.FirstOrDefault(m => m.DeletedAt == null && !CompletedModuleIds.Contains(m.Id.ToString()))
                ?? course.Modules.FirstOrDefault(m => m.DeletedAt == null);
        }

        if (ActiveModule != null)
        {
            var activeModules = course.Modules.Where(m => m.DeletedAt == null).ToList();
            var activeIndex = activeModules.IndexOf(ActiveModule);
            if (activeIndex > 0) PrevModule = activeModules[activeIndex - 1];
            if (activeIndex >= 0 && activeIndex < activeModules.Count - 1) NextModule = activeModules[activeIndex + 1];
        }

        return Page();
    }

    public async Task<IActionResult> OnPostStartAsync(long courseId, string? roleDashboard, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();

        var enrollment = await courseAccess.EnrollAsync(courseId, User, ct);
        if (enrollment is null)
        {
            ErrorMessage = Loc.T("Self-enrollment is only available for general compliance courses visible to your company. Targeted courses require assignment.");
            return RedirectToPage(new { roleDashboard, courseId });
        }

        Message = Loc.T("Course started! You can now track your learning progress.");
        return RedirectToPage(new { roleDashboard, courseId, enrollmentId = enrollment.Id });
    }

    public Task<IActionResult> OnPostCompleteModuleAsync(
        long courseId,
        long moduleId,
        string? roleDashboard,
        CancellationToken ct) => OnPostCompleteAsync(courseId, moduleId, roleDashboard, ct);

    public async Task<IActionResult> OnPostCompleteAsync(
        long courseId,
        long moduleId,
        string? roleDashboard,
        CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();

        var access = await courseAccess.ValidateCourseAccessAsync(courseId, User, EnrollmentId, ct);
        if (access.IsNotFound) return NotFound();
        if (access.IsForbidden || !access.IsAllowed) return Forbid();

        if (access.IsUpcoming || access.IsExpired)
        {
            ErrorMessage = access.IsUpcoming && access.AvailableFrom.HasValue
                ? Loc.T("This course opens on {0}.", access.AvailableFrom.Value.ToString("dd MMM yyyy"))
                : (access.IsExpired && access.AvailableUntil.HasValue
                    ? Loc.T("This course closed on {0} and is no longer available to complete.", access.AvailableUntil.Value.ToString("dd MMM yyyy"))
                    : Loc.T("This course is currently locked."));
            return RedirectToPage(new { roleDashboard, courseId, moduleId, enrollmentId = access.Enrollment?.Id ?? EnrollmentId });
        }

        var course = access.Course!;
        var employeeId = access.EmployeeId;
        if (!employeeId.HasValue || employeeId.Value <= 0)
        {
            return Forbid();
        }

        // Module must belong to this course and not be deleted
        var module = course.Modules.FirstOrDefault(m => m.Id == moduleId && m.DeletedAt == null);
        if (module is null) return NotFound();

        var enrollment = access.Enrollment is not null
            ? await db.CourseEnrollments
                .AsSplitQuery()
                .Include(e => e.Certificates)
                .Include(e => e.Progress)
                .FirstOrDefaultAsync(e => e.Id == access.Enrollment.Id && e.DeletedAt == null, ct)
            : await db.CourseEnrollments
                .AsSplitQuery()
                .Include(e => e.Certificates)
                .Include(e => e.Progress)
                .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId.Value && e.DeletedAt == null && !e.RemovedByHr, ct);

        if (enrollment is null)
        {
            return RedirectToPage("/Learning/MyTraining", new { roleDashboard });
        }

        var now = DateTimeOffset.UtcNow;

        // Record progress in dbo.course_enrollment_progress if not already recorded
        var existingProgress = enrollment.Progress.FirstOrDefault(p => p.ModuleId == moduleId);
        if (existingProgress is null)
        {
            var progressRow = new CourseEnrollmentProgress
            {
                EnrollmentId = enrollment.Id,
                ModuleId = moduleId,
                CompletedAt = now,
                CreatedAt = now
            };
            db.CourseEnrollmentProgress.Add(progressRow);
            enrollment.Progress.Add(progressRow);
        }

        var validModules = course.Modules.Where(m => m.DeletedAt == null).ToList();
        var completedModuleIds = enrollment.Progress
            .Where(p => validModules.Any(vm => vm.Id == p.ModuleId))
            .Select(p => p.ModuleId)
            .ToHashSet();

        var totalItems = validModules.Count + (course.Quiz != null && course.Quiz.DeletedAt == null ? 1 : 0);
        var progressPct = totalItems == 0 ? 100 : (int)Math.Round(completedModuleIds.Count * 100.0 / totalItems);
        enrollment.ProgressPercentage = Math.Min(progressPct, 100);
        enrollment.UpdatedAt = now;

        audit.Record(
            "CourseEnrollment",
            AuditAction.Update,
            enrollment.Id,
            $"Completed module '{module.Title}' in course '{course.Title}'",
            new
            {
                action = "complete_module",
                courseId = course.Id,
                moduleId = module.Id,
                employeeId = employeeId.Value,
                progressPercentage = enrollment.ProgressPercentage,
                companyId = course.CompanyId
            }
        );

        // Course completion for courses without quiz (F.3, Item 2)
        if (course.Quiz is null && completedModuleIds.Count >= validModules.Count)
        {
            var activeCert = enrollment.Certificate;
            var allModulesCompletedSinceRecertStart = enrollment.RecertStartedAt.HasValue
                && validModules.All(vm => enrollment.Progress.Any(p => p.ModuleId == vm.Id && p.CompletedAt >= enrollment.RecertStartedAt.Value));

            var isInitialIssue = activeCert == null;
            var isRecertificationRenewal = activeCert != null && allModulesCompletedSinceRecertStart;

            enrollment.Status = "Completed";
            enrollment.ProgressPercentage = 100;
            enrollment.CompletionDate = now;
            if (isRecertificationRenewal)
            {
                enrollment.RecertStartedAt = null;
            }
            await db.SaveChangesAsync(ct);
            await skillEarningService.AwardSkillsForCourseCompletionAsync(enrollment.Id, ct);

            CourseCertificate? cert = null;
            if (isInitialIssue || isRecertificationRenewal)
            {
                cert = await certificateService.IssueOrRenewCertificateAsync(enrollment, course, ct);
                audit.Record(
                    "CourseCertificate",
                    AuditAction.Create,
                    cert?.Id ?? enrollment.Id,
                    $"Completed course '{course.Title}' and issued certificate {cert?.CertificateCode}",
                    new
                    {
                        action = "certificate_issued",
                        courseId = course.Id,
                        courseTitle = course.Title,
                        employeeId = employeeId.Value,
                        certificateCode = cert?.CertificateCode,
                        certificateId = cert?.Id,
                        companyId = course.CompanyId
                    }
                );
                await db.SaveChangesAsync(ct);
            }

            Message = "🎉 " + Loc.T("Congratulations! You have completed '{0}'!", course.Title);
            if (cert is not null)
            {
                return RedirectToPage("/Learning/Certificate", new { roleDashboard, certificateId = cert.Id });
            }
            return RedirectToPage("/Learning/MyTraining", new { roleDashboard });
        }

        await db.SaveChangesAsync(ct);

        // Find next module
        var currentModIndex = validModules.FindIndex(m => m.Id == moduleId);
        if (currentModIndex >= 0 && currentModIndex < validModules.Count - 1)
        {
            var nextMod = validModules[currentModIndex + 1];
            return RedirectToPage(new { roleDashboard, courseId, moduleId = nextMod.Id, enrollmentId = enrollment.Id });
        }

        // All modules completed, go to quiz if present
        if (course.Quiz != null && course.Quiz.DeletedAt == null)
        {
            return RedirectToPage("/Learning/Quiz", new { roleDashboard, courseId, enrollmentId = enrollment.Id });
        }

        return RedirectToPage("/Learning/MyTraining", new { roleDashboard });
    }
}
