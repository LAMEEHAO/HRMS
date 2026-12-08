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
public sealed class MyTrainingModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    ICourseAccessService courseAccess,
    IHrmsAuditWriter audit,
    ICompanyTimeService? companyTime = null) : PageModel
{
    private readonly ICompanyTimeService _companyTime = companyTime ?? new CompanyTimeService(db, companyContext);
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool CanAssignUsers { get; private set; }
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
        DateTimeOffset? DueDate = null,
        int VersionNo = 1,
        DateOnly? AvailableFrom = null,
        DateOnly? AvailableUntil = null,
        bool IsUpcoming = false,
        bool IsExpiredWindow = false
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
        int? DaysUntilExpiry,
        int VersionNo = 1,
        bool IsRetiredVersion = false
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
        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        CanAssignUsers = assignAccess is not null;

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var employeeId = GetCurrentEmployeeId();

        if (employeeId.HasValue)
        {
            var teamAccess = await navigation.GetModuleAccessAsync(User, "team-training", ct)
                ?? await navigation.GetModuleAccessAsync(User, "team-training-progress", ct);
            IsManager = CanManage ||
                (teamAccess is not null && await db.Employees.AnyAsync(e => e.SuperiorId == employeeId.Value && e.Id != employeeId.Value && e.CompanyId == companyId.Value && e.DeletedAt == null && e.IsActive, ct));

            var emp = await db.Employees
                .AsNoTracking()
                .Where(e => e.Id == employeeId.Value && e.CompanyId == companyId.Value)
                .Select(e => new { e.Id, e.DepartmentId })
                .FirstOrDefaultAsync(ct);

            var curEmpId = emp?.Id ?? 0;
            var curDeptId = emp?.DepartmentId ?? 0;

            var myEnrollments = await db.CourseEnrollments
                .AsNoTracking()
                .AsSplitQuery()
                .Include(e => e.Version)
                    .ThenInclude(v => v!.Quiz)
                .Include(e => e.Course)
                    .ThenInclude(c => c!.Versions)
                .Include(e => e.Course)
                    .ThenInclude(c => c!.Quizzes)
                .Include(e => e.Certificates)
                .Where(e => e.EmployeeId == employeeId.Value
                    && e.CompanyId == companyId.Value
                    && e.DeletedAt == null
                    && !e.RemovedByHr
                    && e.Course != null
                    && e.Course.DeletedAt == null)
                .OrderByDescending(e => e.EnrolledAt)
                .ToListAsync(ct);

            var today = await _companyTime.GetTodayForCompanyAsync(companyId.Value, ct);

            // Hide incomplete enrolments from retired/superseded versions; learners can only study active/current versions.
            InProgress = myEnrollments
                .Where(e => e.Status != "Completed" && !CourseVersionService.IsRetiredOrSupersededEnrollment(e, e.Course))
                .Select(e =>
                {
                    var ver = e.Version;
                    var passingScore = ver?.Quiz?.PassingScore ?? e.Course?.Quiz?.PassingScore ?? 80;
                    var quizPassed = e.QuizScore.HasValue ? (e.QuizScore.Value >= passingScore) : (bool?)null;
                    var availState = ver != null
                        ? CourseVersionService.ResolveAvailabilityState(ver, today)
                        : CourseAvailabilityState.Active;
                    var isUpcoming = availState == CourseAvailabilityState.Scheduled;
                    var isExpiredWindow = availState == CourseAvailabilityState.Expired;

                    return new InProgressView(
                        e.CourseId,
                        e.Id,
                        ver is not null ? ver.ResolveTitle(e.Course) : e.Course!.Title,
                        ver is not null ? ver.ResolveCategory(e.Course) : e.Course?.Category,
                        ver is not null ? ver.ResolveThumbnailUrl(e.Course) : e.Course?.ThumbnailUrl,
                        e.ProgressPercentage,
                        e.QuizScore,
                        quizPassed,
                        e.EnrolledAt,
                        e.DueDate,
                        ver?.VersionNo ?? 1,
                        ver?.AvailableFrom,
                        ver?.AvailableUntil,
                        isUpcoming,
                        isExpiredWindow
                    );
                }).ToList();

            var now = DateTimeOffset.UtcNow;
            Completed = myEnrollments
                .Where(e => e.Status == "Completed")
                .Select(e =>
                {
                    var ver = e.Version;
                    var activeCert = e.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
                    var isExpired = activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value < now;
                    var daysUntil = activeCert?.ExpiryDate.HasValue == true
                        ? (int)Math.Ceiling((activeCert.ExpiryDate.Value - now).TotalDays)
                        : (int?)null;
                    var passingScore = ver?.Quiz?.PassingScore ?? e.Course?.Quiz?.PassingScore ?? 80;
                    var quizPassed = e.QuizScore.HasValue ? (e.QuizScore.Value >= passingScore || activeCert != null) : (bool?)null;

                    return new CompletedView(
                        e.CourseId,
                        e.Id,
                        ver is not null ? ver.ResolveTitle(e.Course) : e.Course!.Title,
                        ver is not null ? ver.ResolveCategory(e.Course) : e.Course?.Category,
                        ver is not null ? ver.ResolveThumbnailUrl(e.Course) : e.Course?.ThumbnailUrl,
                        e.QuizScore,
                        quizPassed,
                        e.CompletionDate,
                        activeCert?.Id,
                        activeCert?.CertificateCode,
                        activeCert?.ExpiryDate,
                        isExpired,
                        daysUntil,
                        ver?.VersionNo ?? 1,
                        CourseVersionService.IsRetiredOrSupersededEnrollment(e, e.Course)
                    );
                }).ToList();

            // A course is genuinely complete if completed AND the certificate has not expired
            var activeValidCompletedCourseIds = Completed
                .Where(c => !c.IsExpired)
                .Select(c => c.CourseId)
                .ToHashSet();

            var mandatoryCourses = await db.Courses
                .AsNoTracking()
                .AsSplitQuery()
                .Include(c => c.Versions.Where(v => v.DeletedAt == null))
                .Where(c => c.DeletedAt == null && c.Status == "Published" && (
                    (c.CompanyId == companyId.Value && c.IsMandatory && (
                        c.TargetAudienceType == "ALL" ||
                        (c.TargetAudienceType == "DEPARTMENT" && c.TargetDepartments.Any(td => td.DepartmentId == curDeptId && td.DeletedAt == null)) ||
                        (c.TargetAudienceType == "INDIVIDUAL" && c.TargetEmployees.Any(te => te.EmployeeId == curEmpId && te.DeletedAt == null))
                    )) ||
                    (c.CompanyId == null && c.EnrolmentMode == "REQUIRED" && (
                        c.AudienceScope == "ALL" ||
                        (c.AudienceScope == "SELECTED" && (
                            c.AudienceCompanies.Any(ac => ac.CompanyId == companyId.Value && ac.AllDepartments && ac.DeletedAt == null) ||
                            (curDeptId > 0 && c.AudienceDepartments.Any(ad => ad.CompanyId == companyId.Value && ad.DepartmentId == curDeptId && ad.DeletedAt == null))
                        ))
                    ))
                ))
                .ToListAsync(ct);

            // Safe multi-version lookup: group by CourseId (ignore superseded incomplete rows, prefer active In-Progress, else highest VersionNo)
            var enrollmentDict = myEnrollments
                .Where(e => !CourseVersionService.IsSupersededIncompleteEnrollment(e, e.Course))
                .GroupBy(e => e.CourseId)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderByDescending(e => e.Status != "Completed")
                          .ThenByDescending(e => e.Version?.VersionNo ?? 1)
                          .ThenByDescending(e => e.EnrolledAt)
                          .First());

            ActionRequired = mandatoryCourses
                .Where(c => !activeValidCompletedCourseIds.Contains(c.Id))
                .Where(c =>
                {
                    if (enrollmentDict.ContainsKey(c.Id)) return true;
                    var pubVer = c.LatestPublishedVersion;
                    if (pubVer is null) return true;
                    return CourseVersionService.ResolveAvailabilityState(pubVer, today) == CourseAvailabilityState.Active;
                })
                .Select(c =>
                {
                    var isEnrolled = enrollmentDict.TryGetValue(c.Id, out var enr);
                    var activeCert = enr?.Certificates.FirstOrDefault(cert => cert.DeletedAt == null && cert.SupersededAt == null);
                    var isExpiredRefresher = activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value < now;
                    var displayVer = enr?.Version ?? c.LatestPublishedVersion;

                    return new ActionRequiredView(
                        c.Id,
                        displayVer is not null ? displayVer.ResolveTitle(c) : c.Title,
                        displayVer is not null ? displayVer.ResolveDescription(c) : c.Description,
                        displayVer is not null ? displayVer.ResolveDurationMinutes(c) : c.DurationMinutes,
                        displayVer is not null ? displayVer.ResolveThumbnailUrl(c) : c.ThumbnailUrl,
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
        if (await navigation.GetModuleAccessAsync(User, "my-training", ct) is null &&
            await navigation.GetModuleAccessAsync(User, "courses-training", ct) is null) return Forbid();
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var employeeId = GetCurrentEmployeeId();
        if (!employeeId.HasValue) return Forbid();

        var course = await db.Courses
            .AsSplitQuery()
            .Include(c => c.Versions)
            .Include(c => c.AudienceCompanies)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null) return NotFound();
        if (course.CompanyId.HasValue && course.CompanyId.Value != companyId.Value) return Forbid();
        if (!course.CompanyId.HasValue && !await courseAccess.IsCourseAvailableToCompanyAsync(course, companyId.Value, ct))
        {
            return Forbid();
        }

        var existingEnrollments = await db.CourseEnrollments
            .AsSplitQuery()
            .Include(e => e.Certificates)
            .Include(e => e.Progress)
            .Include(e => e.Version)
            .Where(e => e.CourseId == courseId && e.EmployeeId == employeeId.Value && e.CompanyId == companyId.Value && e.DeletedAt == null)
            .OrderByDescending(e => e.Version != null ? e.Version.VersionNo : 1)
            .ThenByDescending(e => e.EnrolledAt)
            .ToListAsync(ct);

        var latestPublished = course.LatestPublishedVersion;
        var activeRecert = existingEnrollments
            .FirstOrDefault(e => !e.RemovedByHr && e.RecertStartedAt.HasValue && !CourseVersionService.IsRetiredOrSupersededEnrollment(e, course));
        if (activeRecert is not null)
        {
            ErrorMessage = Loc.T("A recertification cycle is already in progress for this course.");
            Message = ErrorMessage;
            return RedirectToPage();
        }

        if (latestPublished is not null)
        {
            var existingOnLatest = existingEnrollments.FirstOrDefault(e => e.CourseVersionId == latestPublished.Id && !e.RemovedByHr);
            if (existingOnLatest is not null && !string.Equals(existingOnLatest.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                return RedirectToPage("/Learning/Player", new { courseId, enrollmentId = existingOnLatest.Id });
            }
        }

        var enrollment = existingEnrollments
            .Where(e => !e.RemovedByHr && string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.Version?.VersionNo ?? 1)
            .ThenByDescending(e => e.CompletionDate ?? e.EnrolledAt)
            .FirstOrDefault();

        if (enrollment is null)
        {
            ErrorMessage = Loc.T("You must be enrolled and previously completed to initiate recertification.");
            return RedirectToPage();
        }

        var activeCert = enrollment.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
        var now = DateTimeOffset.UtcNow;

        // If a newer published version exists, recertify onto the latest published version while keeping the completed v1 row intact
        if (latestPublished is not null && latestPublished.Id != enrollment.CourseVersionId)
        {
            if (!CourseCertificateService.IsEligibleForRecertification(activeCert, now))
            {
                ErrorMessage = Loc.T("Recertification is only available when your certificate has expired or expires within 60 days.");
                return RedirectToPage();
            }

            if (!string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase))
            {
                ErrorMessage = Loc.T("Course is not published.");
                return RedirectToPage();
            }

            var dueDays = course.DueDays.HasValue && course.DueDays.Value > 0 ? course.DueDays.Value : 30;
            var candidateDue = now.AddDays(dueDays);
            var tzId = await db.Companies.AsNoTracking()
                .Where(c => c.Id == companyId.Value && c.DeletedAt == null)
                .Select(c => c.Timezone)
                .SingleOrDefaultAsync(ct);
            var companyZone = CompanyTimeService.Resolve(tzId);
            var dueDate = CourseVersionService.ClampDueDate(candidateDue, latestPublished.AvailableUntil, companyZone);

            long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId);
            var removedOnLatest = existingEnrollments.FirstOrDefault(e => e.CourseVersionId == latestPublished.Id && e.RemovedByHr);
            CourseEnrollment recertEnrollment;
            if (removedOnLatest is not null)
            {
                removedOnLatest.RemovedByHr = false;
                removedOnLatest.RemovalReason = null;
                removedOnLatest.Status = "In Progress";
                removedOnLatest.EnrolSource = "RECERT";
                removedOnLatest.ProgressPercentage = 0;
                removedOnLatest.CompletedItemsCsv = string.Empty;
                removedOnLatest.RecertCycle = (enrollment.RecertCycle <= 0 ? 1 : enrollment.RecertCycle) + 1;
                removedOnLatest.RecertStartedAt = now;
                removedOnLatest.EnrolledAt = now;
                removedOnLatest.DueDate = dueDate;
                removedOnLatest.UpdatedAt = now;
                recertEnrollment = removedOnLatest;
            }
            else
            {
                recertEnrollment = new CourseEnrollment
                {
                    CompanyId = companyId.Value,
                    CourseId = course.Id,
                    CourseVersionId = latestPublished.Id,
                    EmployeeId = employeeId.Value,
                    UserId = actorUserId > 0 ? actorUserId : enrollment.UserId,
                    Status = "In Progress",
                    EnrolSource = "RECERT",
                    ProgressPercentage = 0,
                    CompletedItemsCsv = string.Empty,
                    RecertCycle = (enrollment.RecertCycle <= 0 ? 1 : enrollment.RecertCycle) + 1,
                    RecertStartedAt = now,
                    EnrolledAt = now,
                    DueDate = dueDate,
                    CreatedAt = now
                };
                db.CourseEnrollments.Add(recertEnrollment);
            }

            await db.SaveChangesAsync(ct);
            audit.Record(
                "CourseEnrollment",
                AuditAction.Create,
                recertEnrollment.Id,
                $"Activated annual recertification refresher for course '{course.Title}' on v{latestPublished.VersionNo}",
                new
                {
                    action = "recertify",
                    courseId = course.Id,
                    courseTitle = course.Title,
                    employeeId = employeeId.Value,
                    versionId = latestPublished.Id,
                    versionNo = latestPublished.VersionNo,
                    certificateCode = activeCert?.CertificateCode,
                    companyId = companyId.Value
                }
            );
            await db.SaveChangesAsync(ct);

            Message = Loc.T("Refresher enrollment activated for '{0}'. Complete the modules and assessment to renew your certificate.", course.Title);
            return RedirectToPage("/Learning/Player", new { courseId, enrollmentId = recertEnrollment.Id });
        }

        // Same-version recertification
        if (enrollment.RecertStartedAt.HasValue)
        {
            ErrorMessage = Loc.T("A recertification cycle is already in progress for this course.");
            Message = ErrorMessage;
            return RedirectToPage();
        }

        // F.2: Recertify is allowed only when the certificate is expired or expires within window (default 60 days)
        if (!CourseCertificateService.IsEligibleForRecertification(activeCert, now))
        {
            ErrorMessage = Loc.T("Recertification is only available when your certificate has expired or expires within 60 days.");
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

        Message = Loc.T("Refresher enrollment activated for '{0}'. Complete the modules and assessment to renew your certificate.", course.Title);
        return RedirectToPage("/Learning/Player", new { courseId });
    }

    private long? GetCurrentEmployeeId()
    {
        var claim = User.FindFirstValue("employee_id");
        return long.TryParse(claim, out var empId) ? empId : null;
    }
}
