using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HrmsLogin.Services;

public interface ICourseAccessService
{
    Task<CourseAccessResult> ValidateCourseAccessAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<CourseAccessResult> ValidateCourseAccessAsync(long courseId, ClaimsPrincipal user, long? enrollmentId, CancellationToken ct = default);
    Task<CourseAccessResult> ValidateCourseAccessAsync(Course course, ClaimsPrincipal user, CancellationToken ct = default);
    Task<CourseAccessResult> ValidateCourseAccessAsync(Course course, ClaimsPrincipal user, long? enrollmentId, CancellationToken ct = default);
    Task<bool> CanSelfEnrollAsync(Course course, ClaimsPrincipal user, CancellationToken ct = default);
    Task<CourseEnrollment?> EnrollAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<int> AutoEnrollEmployeeAsync(long employeeId, CancellationToken ct = default);
    Task<int> AutoEnrollEmployeeAsync(long employeeId, long? overrideCompanyId, CancellationToken ct = default);
    Task<int> AutoEnrollEmployeeAsync(long employeeId, long? overrideCompanyId, long? overrideDepartmentId, bool? overrideIsActive = null, CancellationToken ct = default);
    Task<int> AutoEnrollCourseAsync(long courseId, CancellationToken ct = default);
    Task<int> AutoEnrollCourseAsync(long courseId, HrmsDbContext? targetDb, CancellationToken ct = default);
    Task<AssignResult> AssignEmployeesAsync(long courseId, List<long> employeeIds, ClaimsPrincipal actor, CancellationToken ct = default);
    Task<AssignResult> AssignEmployeesAsync(
        long courseId,
        List<long> employeeIds,
        ClaimsPrincipal actor,
        long? targetVersionId,
        int? dueDaysOverride = null,
        DateTimeOffset? explicitDueDate = null,
        CancellationToken ct = default);
    Task<bool> IsEligibleLearnerAsync(Course course, long companyId, long departmentId, long employeeId, CancellationToken ct = default);
    Task<bool> IsCourseAvailableToCompanyAsync(Course course, long companyId, CancellationToken ct = default);
    Task<bool> IsAuthorizedPlatformManagerAsync(ClaimsPrincipal user, CancellationToken ct = default);
}

public sealed record CourseAccessResult(
    bool IsAllowed,
    bool IsNotFound,
    bool IsForbidden,
    string? FailureReason = null,
    Course? Course = null,
    long? EmployeeId = null,
    long? CompanyId = null,
    bool HasManagementAccess = false,
    CourseEnrollment? Enrollment = null,
    bool IsUpcoming = false,
    bool IsExpired = false,
    DateOnly? AvailableFrom = null,
    DateOnly? AvailableUntil = null
);

public sealed record AssignResult(
    bool Succeeded,
    int AssignedCount,
    string Message,
    List<string> Errors
);

public sealed class CourseAccessService(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    IHrmsAuditWriter audit,
    IServiceScopeFactory? scopeFactory = null,
    ILogger<CourseAccessService>? logger = null,
    Func<HrmsDbContext>? dbContextFactory = null,
    ICompanyTimeService? companyTime = null) : ICourseAccessService
{
    private async Task<(DateOnly Today, TimeZoneInfo Zone)> GetCompanyTodayAndZoneAsync(HrmsDbContext ctx, long companyId, CancellationToken ct)
    {
        var tzId = await ctx.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId && c.DeletedAt == null)
            .Select(c => c.Timezone)
            .SingleOrDefaultAsync(ct);
        var zone = CompanyTimeService.Resolve(tzId);
        var today = companyTime is not null
            ? await companyTime.GetTodayForCompanyAsync(companyId, ct)
            : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
        return (today, zone);
    }

    public Task<CourseAccessResult> ValidateCourseAccessAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default)
        => ValidateCourseAccessAsync(courseId, user, null, ct);

    public async Task<CourseAccessResult> ValidateCourseAccessAsync(long courseId, ClaimsPrincipal user, long? enrollmentId, CancellationToken ct = default)
    {
        var course = await db.Courses
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Versions)
            .Include(c => c.AudienceCompanies)
            .Include(c => c.AudienceDepartments)
            .Include(c => c.TargetDepartments)
            .Include(c => c.TargetEmployees)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null)
        {
            return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, Loc.T("Course not found."));
        }

        return await ValidateCourseAccessAsync(course, user, enrollmentId, ct);
    }

    public Task<CourseAccessResult> ValidateCourseAccessAsync(Course course, ClaimsPrincipal user, CancellationToken ct = default)
        => ValidateCourseAccessAsync(course, user, null, ct);

    public async Task<CourseAccessResult> ValidateCourseAccessAsync(Course course, ClaimsPrincipal user, long? enrollmentId, CancellationToken ct = default)
    {
        if (course.DeletedAt != null)
        {
            return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, Loc.T("Course not found."));
        }

        var employeeIdStr = user.FindFirstValue("employee_id");
        long.TryParse(employeeIdStr, out var employeeId);

        var activeCompanyId = companyContext.CompanyId ?? user.GetCompanyId();
        if (!activeCompanyId.HasValue)
        {
            if (course.CompanyId == null && await IsAuthorizedPlatformManagerAsync(user, ct))
            {
                var targetVersion = course.LatestPublishedVersion ?? course.LatestVersion ?? course.Versions.OrderBy(v => v.VersionNo).FirstOrDefault();
                await LoadVersionContentAsync(course, targetVersion?.Id, ct);

                return new CourseAccessResult(
                    true,
                    IsNotFound: false,
                    IsForbidden: false,
                    Course: course,
                    EmployeeId: employeeId > 0 ? employeeId : null,
                    CompanyId: null,
                    HasManagementAccess: true,
                    AvailableFrom: targetVersion?.AvailableFrom,
                    AvailableUntil: targetVersion?.AvailableUntil
                );
            }

            return new CourseAccessResult(false, IsNotFound: false, IsForbidden: true, Loc.T("Active company required."));
        }

        // Shared course (CompanyId == null) is available if in audience; company course must belong to active company
        if (course.CompanyId.HasValue && course.CompanyId.Value != activeCompanyId.Value)
        {
            return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, Loc.T("Course not found in active company."));
        }

        var (today, _) = await GetCompanyTodayAndZoneAsync(db, activeCompanyId.Value, ct);

        // 1. Existing enrolment check FIRST:
        // A user's own active/current enrolment is checked first and pins the version they started,
        // even when the user has management (courses-training create/edit) rights.
        // Retired/superseded enrolments (e.g., v1 after v2 is published or v1 is retired) can no longer be opened.
        var hadSupersededEnrollment = false;
        if (employeeId > 0)
        {
            var empEnrollments = await db.CourseEnrollments
                .Include(e => e.Certificates)
                .Include(e => e.Version)
                .Where(e => e.CourseId == course.Id && e.EmployeeId == employeeId && e.CompanyId == activeCompanyId.Value && e.DeletedAt == null && !e.RemovedByHr)
                .ToListAsync(ct);

            var activeCurrentEnrollments = empEnrollments
                .Where(e => !CourseVersionService.IsRetiredOrSupersededEnrollment(e, course))
                .ToList();
            hadSupersededEnrollment = empEnrollments.Count > 0 && activeCurrentEnrollments.Count == 0;

            CourseEnrollment? existingEnrollment = null;
            if (activeCurrentEnrollments.Count > 0)
            {
                if (enrollmentId.HasValue && enrollmentId.Value > 0)
                {
                    existingEnrollment = activeCurrentEnrollments.FirstOrDefault(e => e.Id == enrollmentId.Value);
                }

                existingEnrollment ??= activeCurrentEnrollments
                    .OrderByDescending(e => e.Status != "Completed")
                    .ThenByDescending(e => e.Version?.VersionNo ?? 0)
                    .ThenByDescending(e => e.EnrolledAt)
                    .First();
            }

            if (existingEnrollment is not null)
            {
                long? targetVersionId = existingEnrollment.CourseVersionId;
                CourseVersion? versionEntity = existingEnrollment.Version;
                if (!targetVersionId.HasValue)
                {
                    var v1 = course.Versions.FirstOrDefault(v => v.VersionNo == 1 && v.DeletedAt == null);
                    targetVersionId = v1?.Id;
                    versionEntity ??= v1;
                }
                else
                {
                    versionEntity ??= course.Versions.FirstOrDefault(v => v.Id == targetVersionId.Value && v.DeletedAt == null);
                }

                await LoadVersionContentAsync(course, targetVersionId, ct);

                var isCompleted = string.Equals(existingEnrollment.Status, "Completed", StringComparison.OrdinalIgnoreCase);
                var availState = CourseVersionService.ResolveAvailabilityState(versionEntity, today);
                var isUpcoming = !isCompleted && availState == CourseAvailabilityState.Scheduled;
                var isExpired = !isCompleted && availState == CourseAvailabilityState.Expired;

                return new CourseAccessResult(
                    true,
                    IsNotFound: false,
                    IsForbidden: false,
                    Course: course,
                    EmployeeId: employeeId,
                    CompanyId: activeCompanyId.Value,
                    HasManagementAccess: false,
                    Enrollment: existingEnrollment,
                    IsUpcoming: isUpcoming,
                    IsExpired: isExpired,
                    AvailableFrom: versionEntity?.AvailableFrom,
                    AvailableUntil: versionEntity?.AvailableUntil
                );
            }
        }

        // 2. The management branch applies only when the user has no enrolment
        var manageAccess = await navigation.GetModuleAccessAsync(user, "courses-training", ct);
        var hasManagementAccess = manageAccess is not null && (manageAccess.CanCreate || manageAccess.CanEdit);
        var isPlatformManager = course.CompanyId == null && await IsAuthorizedPlatformManagerAsync(user, ct);

        if (isPlatformManager || hasManagementAccess)
        {
            if (!isPlatformManager && course.CompanyId == null && !await IsCourseAvailableToCompanyAsync(course, activeCompanyId.Value, ct))
            {
                return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, Loc.T("Shared course not available to your company."));
            }

            var targetVersion = course.LatestPublishedVersion ?? course.LatestVersion ?? course.Versions.OrderBy(v => v.VersionNo).FirstOrDefault();
            await LoadVersionContentAsync(course, targetVersion?.Id, ct);

            return new CourseAccessResult(
                true,
                IsNotFound: false,
                IsForbidden: false,
                Course: course,
                EmployeeId: employeeId > 0 ? employeeId : null,
                CompanyId: activeCompanyId.Value,
                HasManagementAccess: true,
                AvailableFrom: targetVersion?.AvailableFrom,
                AvailableUntil: targetVersion?.AvailableUntil
            );
        }

        if (employeeId <= 0)
        {
            return new CourseAccessResult(false, IsNotFound: false, IsForbidden: true, Loc.T("Employee record is required to access course materials."));
        }

        var employee = await db.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && e.CompanyId == activeCompanyId.Value && e.DeletedAt == null && e.IsActive, ct);

        if (employee is null)
        {
            return new CourseAccessResult(false, IsNotFound: false, IsForbidden: true, Loc.T("Active employee record in current company not found."));
        }

        // 3. For learners without an existing enrolment: Must be Published and within Start/End dates
        var publishedVersion = course.Versions
            .Where(v => v.Status == "Published" && v.DeletedAt == null)
            .OrderByDescending(v => v.VersionNo)
            .FirstOrDefault();

        if (course.Versions.Any(v => v.DeletedAt == null))
        {
            if (publishedVersion is null || !string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase))
            {
                return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, Loc.T("Course is not published."));
            }
        }
        else
        {
            // Legacy course without versions table entries
            if (!string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase))
            {
                return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, Loc.T("Course is not published."));
            }
        }

        var pubAvailState = publishedVersion is not null
            ? CourseVersionService.ResolveAvailabilityState(publishedVersion, today)
            : CourseAvailabilityState.Active;
        if (pubAvailState == CourseAvailabilityState.Scheduled)
        {
            return new CourseAccessResult(
                false,
                IsNotFound: false,
                IsForbidden: true,
                Loc.T("This course opens on {0}.", publishedVersion!.AvailableFrom!.Value.ToString("dd MMM yyyy")),
                IsUpcoming: true,
                AvailableFrom: publishedVersion.AvailableFrom,
                AvailableUntil: publishedVersion.AvailableUntil
            );
        }
        if (pubAvailState == CourseAvailabilityState.Expired)
        {
            return new CourseAccessResult(
                false,
                IsNotFound: false,
                IsForbidden: true,
                Loc.T("This course closed on {0}.", publishedVersion!.AvailableUntil!.Value.ToString("dd MMM yyyy")),
                IsExpired: true,
                AvailableFrom: publishedVersion.AvailableFrom,
                AvailableUntil: publishedVersion.AvailableUntil
            );
        }

        // Must be eligible according to audience rules
        var isEligible = await IsEligibleLearnerAsync(course, activeCompanyId.Value, employee.DepartmentId, employee.Id, ct);
        if (!isEligible)
        {
            var blockedMessage = hadSupersededEnrollment && publishedVersion is not null
                ? Loc.T("This course version has been replaced by Version {0}. Contact HR if you need to be assigned to the new version.", publishedVersion.VersionNo)
                : Loc.T("This course is restricted to specific departments or staff members.");
            return new CourseAccessResult(false, IsNotFound: false, IsForbidden: true, blockedMessage);
        }

        if (hadSupersededEnrollment && course.CompanyId == null && string.Equals(course.EnrolmentMode, "ASSIGNED_ONLY", StringComparison.OrdinalIgnoreCase))
        {
            var blockedMessage = publishedVersion is not null
                ? Loc.T("This course version has been replaced by Version {0}. Contact HR if you need to be assigned to the new version.", publishedVersion.VersionNo)
                : Loc.T("This course is restricted to specific departments or staff members.");
            return new CourseAccessResult(false, IsNotFound: false, IsForbidden: true, blockedMessage);
        }

        await LoadVersionContentAsync(course, publishedVersion?.Id, ct);

        return new CourseAccessResult(
            true,
            IsNotFound: false,
            IsForbidden: false,
            Course: course,
            EmployeeId: employeeId,
            CompanyId: activeCompanyId.Value,
            HasManagementAccess: false,
            AvailableFrom: publishedVersion?.AvailableFrom,
            AvailableUntil: publishedVersion?.AvailableUntil
        );
    }

    private async Task LoadVersionContentAsync(Course course, long? targetVersionId, CancellationToken ct)
    {
        if (!targetVersionId.HasValue)
        {
            var v1 = course.Versions.FirstOrDefault(v => v.VersionNo == 1 && v.DeletedAt == null);
            if (v1 != null)
            {
                targetVersionId = v1.Id;
            }
        }

        var resolvedVersion = targetVersionId.HasValue
            ? course.Versions.FirstOrDefault(v => v.Id == targetVersionId.Value && v.DeletedAt == null)
            : null;
        var includeUnversionedLegacy = !targetVersionId.HasValue || (resolvedVersion?.VersionNo == 1);

        List<CourseModule> versionModules;
        if (targetVersionId.HasValue)
        {
            versionModules = await db.CourseModules
                .AsNoTracking()
                .Include(m => m.Blocks.Where(b => b.DeletedAt == null).OrderBy(b => b.SortOrder))
                .Where(m => (m.CourseVersionId == targetVersionId.Value || (includeUnversionedLegacy && m.CourseId == course.Id && m.CourseVersionId == null)) && m.DeletedAt == null)
                .OrderBy(m => m.SortOrder)
                .ToListAsync(ct);
        }
        else
        {
            versionModules = await db.CourseModules
                .AsNoTracking()
                .Include(m => m.Blocks.Where(b => b.DeletedAt == null).OrderBy(b => b.SortOrder))
                .Where(m => m.CourseId == course.Id && m.CourseVersionId == null && m.DeletedAt == null)
                .OrderBy(m => m.SortOrder)
                .ToListAsync(ct);
        }

        CourseQuiz? versionQuiz = null;
        if (targetVersionId.HasValue)
        {
            versionQuiz = await db.CourseQuizzes
                .AsNoTracking()
                .Include(q => q.Questions.Where(x => x.DeletedAt == null).OrderBy(x => x.SortOrder))
                    .ThenInclude(q => q.Options.Where(o => o.DeletedAt == null).OrderBy(o => o.OptionIndex))
                .FirstOrDefaultAsync(q => q.CourseVersionId == targetVersionId.Value && q.DeletedAt == null, ct);
        }
        if (versionQuiz is null && includeUnversionedLegacy)
        {
            versionQuiz = await db.CourseQuizzes
                .AsNoTracking()
                .Include(q => q.Questions.Where(x => x.DeletedAt == null).OrderBy(x => x.SortOrder))
                    .ThenInclude(q => q.Options.Where(o => o.DeletedAt == null).OrderBy(o => o.OptionIndex))
                .FirstOrDefaultAsync(q => q.CourseId == course.Id && q.CourseVersionId == null && q.DeletedAt == null, ct);
        }

        course.Modules = versionModules;
        course.Quiz = versionQuiz;

        if (targetVersionId.HasValue)
        {
            var v = course.Versions.FirstOrDefault(x => x.Id == targetVersionId.Value);
            if (v != null)
            {
                v.Modules = versionModules;
                v.Quiz = versionQuiz;
                if (v.HasMetadataSnapshot && db.Entry(course).State == EntityState.Detached)
                {
                    v.ApplyMetadataTo(course);
                }
            }
        }
    }

    public async Task<bool> IsCourseAvailableToCompanyAsync(Course course, long companyId, CancellationToken ct = default)
    {
        if (course.DeletedAt != null) return false;
        if (course.CompanyId.HasValue) return course.CompanyId.Value == companyId;

        // Shared course
        if (string.Equals(course.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase)) return true;

        return await db.CourseAudienceCompanies
            .AnyAsync(ac => ac.CourseId == course.Id && ac.CompanyId == companyId && ac.DeletedAt == null, ct);
    }

    public async Task<bool> IsEligibleLearnerAsync(Course course, long companyId, long departmentId, long employeeId, CancellationToken ct = default)
    {
        if (course.DeletedAt != null) return false;

        // Shared course
        if (course.CompanyId == null)
        {
            var scope = course.AudienceScope ?? "ALL";
            if (string.Equals(scope, "ALL", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // For ASSIGNED_ONLY the audience decides which COMPANIES may assign; departments are ignored
            if (string.Equals(course.EnrolmentMode, "ASSIGNED_ONLY", StringComparison.OrdinalIgnoreCase))
            {
                return await db.CourseAudienceCompanies.AnyAsync(ac =>
                    ac.CourseId == course.Id && ac.CompanyId == companyId && ac.DeletedAt == null, ct);
            }

            // For SELECTED with SELF or REQUIRED:
            var companyMatch = await db.CourseAudienceCompanies.AnyAsync(ac =>
                ac.CourseId == course.Id && ac.CompanyId == companyId && ac.AllDepartments && ac.DeletedAt == null, ct);
            if (companyMatch) return true;

            return await db.CourseAudienceDepartments.AnyAsync(ad =>
                ad.CourseId == course.Id && ad.CompanyId == companyId && ad.DepartmentId == departmentId && ad.DeletedAt == null, ct);
        }

        // Company course
        if (course.CompanyId.Value != companyId) return false;

        var targetAudience = course.TargetAudienceType ?? "ALL";
        if (string.Equals(targetAudience, "ASSIGNED_ONLY", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(targetAudience, "ALL", StringComparison.OrdinalIgnoreCase)) return true;

        if (string.Equals(targetAudience, "DEPARTMENT", StringComparison.OrdinalIgnoreCase))
        {
            return await db.CourseTargetDepartments.AnyAsync(td =>
                td.CourseId == course.Id && td.DepartmentId == departmentId && td.DeletedAt == null, ct);
        }

        if (string.Equals(targetAudience, "INDIVIDUAL", StringComparison.OrdinalIgnoreCase))
        {
            return await db.CourseTargetEmployees.AnyAsync(te =>
                te.CourseId == course.Id && te.EmployeeId == employeeId && te.DeletedAt == null, ct);
        }

        return false;
    }

    public async Task<bool> CanSelfEnrollAsync(Course course, ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (!string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase)) return false;

        var activeCompanyId = companyContext.CompanyId ?? user.GetCompanyId();
        var employeeIdStr = user.FindFirstValue("employee_id");
        if (!activeCompanyId.HasValue || !long.TryParse(employeeIdStr, out var employeeId) || employeeId <= 0)
        {
            return false;
        }

        var publishedVersion = course.Versions
            .Where(v => v.Status == "Published" && v.DeletedAt == null)
            .OrderByDescending(v => v.VersionNo)
            .FirstOrDefault();

        if (publishedVersion is not null)
        {
            var (today, _) = await GetCompanyTodayAndZoneAsync(db, activeCompanyId.Value, ct);
            var availState = CourseVersionService.ResolveAvailabilityState(publishedVersion, today);
            if (availState is CourseAvailabilityState.Scheduled or CourseAvailabilityState.Expired)
            {
                return false;
            }
        }

        var employee = await db.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && e.CompanyId == activeCompanyId.Value && e.DeletedAt == null && e.IsActive, ct);
        if (employee is null) return false;

        // Check if already actively enrolled in the target published version (v1 enrolments do not block self-enrolling in v2)
        var targetVersionId = publishedVersion?.Id;
        var isV1Target = (publishedVersion?.VersionNo ?? 1) == 1;
        var alreadyEnrolled = await db.CourseEnrollments
            .AnyAsync(e => e.CourseId == course.Id
                && e.EmployeeId == employeeId
                && e.DeletedAt == null
                && !e.RemovedByHr
                && (e.CourseVersionId == targetVersionId || (isV1Target && e.CourseVersionId == null)), ct);
        if (alreadyEnrolled) return false;

        var isEligible = await IsEligibleLearnerAsync(course, activeCompanyId.Value, employee.DepartmentId, employee.Id, ct);
        if (!isEligible) return false;

        // Shared course: Only mode SELF may self-enrol
        if (course.CompanyId == null)
        {
            var mode = course.EnrolmentMode ?? "SELF";
            return string.Equals(mode, "SELF", StringComparison.OrdinalIgnoreCase);
        }

        // Company course: Only audience ALL may self-enrol (ASSIGNED_ONLY, DEPARTMENT and INDIVIDUAL are assigned by HR)
        var targetType = course.TargetAudienceType ?? "ALL";
        return string.Equals(targetType, "ALL", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<CourseEnrollment?> EnrollAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var course = await db.Courses
            .AsSplitQuery()
            .Include(c => c.Versions)
            .Include(c => c.AudienceCompanies)
            .Include(c => c.AudienceDepartments)
            .Include(c => c.TargetDepartments)
            .Include(c => c.TargetEmployees)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null) return null;

        var activeCompanyId = companyContext.CompanyId ?? user.GetCompanyId();
        var employeeIdStr = user.FindFirstValue("employee_id");
        if (!activeCompanyId.HasValue || !long.TryParse(employeeIdStr, out var employeeId) || employeeId <= 0)
        {
            return null;
        }

        var publishedVersion = course.LatestPublishedVersion
            ?? await db.CourseVersions.Where(v => v.CourseId == course.Id && v.Status == "Published" && v.DeletedAt == null)
                .OrderByDescending(v => v.VersionNo).FirstOrDefaultAsync(ct);
        var targetVersionId = publishedVersion?.Id;
        var isV1Target = (publishedVersion?.VersionNo ?? 1) == 1;

        var existingOnVersion = await db.CourseEnrollments
            .Include(e => e.Certificates)
            .Include(e => e.Version)
            .FirstOrDefaultAsync(e => e.CourseId == courseId
                && e.EmployeeId == employeeId
                && e.DeletedAt == null
                && (e.CourseVersionId == targetVersionId || (isV1Target && e.CourseVersionId == null)), ct);

        if (existingOnVersion is not null && !existingOnVersion.RemovedByHr)
        {
            return existingOnVersion;
        }

        var canEnroll = await CanSelfEnrollAsync(course, user, ct);
        if (!canEnroll) return null;

        var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var userId);

        var (_, zone) = await GetCompanyTodayAndZoneAsync(db, activeCompanyId.Value, ct);
        var dueDate = course.DueDays.HasValue && course.DueDays.Value > 0
            ? (DateTimeOffset?)DateTimeOffset.UtcNow.AddDays(course.DueDays.Value)
            : null;
        dueDate = CourseVersionService.ClampDueDate(dueDate, publishedVersion?.AvailableUntil, zone);

        var now = DateTimeOffset.UtcNow;
        CourseEnrollment enrollment;
        if (existingOnVersion is not null)
        {
            existingOnVersion.RemovedByHr = false;
            existingOnVersion.RemovalReason = null;
            existingOnVersion.CourseVersionId = targetVersionId;
            existingOnVersion.Status = "In Progress";
            existingOnVersion.EnrolSource = "SELF";
            existingOnVersion.ProgressPercentage = 0;
            existingOnVersion.CompletedItemsCsv = string.Empty;
            existingOnVersion.EnrolledAt = now;
            existingOnVersion.DueDate = dueDate;
            existingOnVersion.UpdatedAt = now;
            enrollment = existingOnVersion;
            await db.SaveChangesAsync(ct);
        }
        else
        {
            enrollment = new CourseEnrollment
            {
                CompanyId = activeCompanyId.Value,
                CourseId = courseId,
                CourseVersionId = targetVersionId,
                EmployeeId = employeeId,
                UserId = userId > 0 ? userId : null,
                Status = "In Progress",
                EnrolSource = "SELF",
                ProgressPercentage = 0,
                CompletedItemsCsv = string.Empty,
                EnrolledAt = now,
                DueDate = dueDate,
                CreatedAt = now
            };

            try
            {
                db.CourseEnrollments.Add(enrollment);
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                db.Entry(enrollment).State = EntityState.Detached;
                var concurrentExisting = await db.CourseEnrollments
                    .Include(e => e.Certificates)
                    .Include(e => e.Version)
                    .FirstOrDefaultAsync(e => e.CourseId == courseId
                        && e.EmployeeId == employeeId
                        && e.CourseVersionId == targetVersionId
                        && e.DeletedAt == null, ct);
                if (concurrentExisting is not null)
                {
                    return concurrentExisting;
                }
                throw;
            }
        }

        audit.Record(
            "CourseEnrollment",
            AuditAction.Create,
            enrollment.Id,
            $"Learner self-enrolled in course '{course.Title}'",
            new
            {
                action = "enroll",
                courseId = course.Id,
                courseTitle = course.Title,
                employeeId = employeeId,
                companyId = activeCompanyId.Value,
                source = "SELF",
                versionId = publishedVersion?.Id,
                versionNo = publishedVersion?.VersionNo
            }
        );
        await db.SaveChangesAsync(ct);

        return enrollment;
    }

    private (HrmsDbContext Context, IDisposable? Scope, bool IsOwner) CreateIsolatedContext()
    {
        if (db.Database.CurrentTransaction is not null)
        {
            return (db, null, false);
        }
        if (scopeFactory != null)
        {
            var scope = scopeFactory.CreateScope();
            return (scope.ServiceProvider.GetRequiredService<HrmsDbContext>(), scope, true);
        }
        if (dbContextFactory != null)
        {
            return (dbContextFactory(), null, true);
        }
        try
        {
            var connStr = db.Database.GetConnectionString();
            if (!string.IsNullOrWhiteSpace(connStr))
            {
                var options = new DbContextOptionsBuilder<HrmsDbContext>()
                    .UseSqlServer(connStr, sql => sql.EnableRetryOnFailure(3))
                    .Options;
                return (new HrmsDbContext(options), null, true);
            }
        }
        catch
        {
            // fallback
        }
        return (db, null, false);
    }

    public Task<int> AutoEnrollEmployeeAsync(long employeeId, CancellationToken ct = default)
        => AutoEnrollEmployeeAsync(employeeId, null, null, null, ct);

    public Task<int> AutoEnrollEmployeeAsync(long employeeId, long? overrideCompanyId, CancellationToken ct = default)
        => AutoEnrollEmployeeAsync(employeeId, overrideCompanyId, null, null, ct);

    public async Task<int> AutoEnrollEmployeeAsync(long employeeId, long? overrideCompanyId, long? overrideDepartmentId, bool? overrideIsActive = null, CancellationToken ct = default)
    {
        // A separate connection cannot read a newly inserted employee until the caller commits.
        // Join employee creation/assignment transactions; retain isolation for standalone calls.
        var inCallerTransaction = db.Database.CurrentTransaction is not null;
        var (context, scope, isOwner) = inCallerTransaction
            ? (db, (IDisposable?)null, false)
            : CreateIsolatedContext();
        try
        {
            var employee = await context.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == employeeId && e.DeletedAt == null, ct);

            if (employee is null) return 0;

            var isActive = overrideIsActive ?? employee.IsActive;
            if (!isActive) return 0;

            var companyId = overrideCompanyId ?? employee.CompanyId;
            var deptId = overrideDepartmentId ?? employee.DepartmentId;

            // 1. Company courses with AutoEnroll = true
            var companyCourses = await context.Courses
                .AsNoTracking()
                .AsSplitQuery()
                .Include(c => c.Versions)
                .Include(c => c.TargetDepartments)
                .Include(c => c.TargetEmployees)
                .Where(c => c.DeletedAt == null && c.CompanyId == companyId && c.Status == "Published" && c.AutoEnroll)
                .Where(c =>
                    c.TargetAudienceType == "ALL" ||
                    (c.TargetAudienceType == "DEPARTMENT" && c.TargetDepartments.Any(td => td.DepartmentId == deptId && td.DeletedAt == null)) ||
                    (c.TargetAudienceType == "INDIVIDUAL" && c.TargetEmployees.Any(te => te.EmployeeId == employee.Id && te.DeletedAt == null))
                )
                .ToListAsync(ct);

            // 2. Shared courses with EnrolmentMode = REQUIRED
            var sharedCourses = await context.Courses
                .AsNoTracking()
                .AsSplitQuery()
                .Include(c => c.Versions)
                .Include(c => c.AudienceCompanies)
                .Include(c => c.AudienceDepartments)
                .Where(c => c.DeletedAt == null && c.CompanyId == null && c.Status == "Published"
                    && c.EnrolmentMode == "REQUIRED")
                .Where(c =>
                    c.AudienceScope == "ALL" ||
                    (c.AudienceScope == "SELECTED" && (
                        c.AudienceCompanies.Any(ac => ac.CompanyId == companyId && ac.AllDepartments && ac.DeletedAt == null) ||
                        c.AudienceDepartments.Any(ad => ad.CompanyId == companyId && ad.DepartmentId == deptId && ad.DeletedAt == null)
                    ))
                )
                .ToListAsync(ct);

            var candidateCourses = companyCourses.Concat(sharedCourses).ToList();
            if (candidateCourses.Count == 0) return 0;

            var candidateCourseIds = candidateCourses.Select(c => c.Id).ToList();
            var existingEnrollmentRows = await context.CourseEnrollments
                .AsNoTracking()
                .Where(e => e.EmployeeId == employeeId && candidateCourseIds.Contains(e.CourseId) && (e.DeletedAt == null || e.RemovedByHr))
                .Select(e => new { e.CourseId, e.CourseVersionId, e.Status, e.RemovedByHr, e.DeletedAt })
                .ToListAsync(ct);

            var existingByCourse = existingEnrollmentRows
                .GroupBy(e => e.CourseId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var userAccount = await context.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.EmployeeId == employeeId && u.DeletedAt == null, ct);

            var (today, companyZone) = await GetCompanyTodayAndZoneAsync(context, companyId, ct);
            var enrolledCount = 0;
            var now = DateTimeOffset.UtcNow;

            foreach (var course in candidateCourses)
            {
                var publishedVersion = course.Versions
                    .Where(v => v.Status == "Published" && v.DeletedAt == null)
                    .OrderByDescending(v => v.VersionNo)
                    .FirstOrDefault();

                var targetVersionId = publishedVersion?.Id;
                var isV1Target = (publishedVersion?.VersionNo ?? 1) == 1;
                if (existingByCourse.TryGetValue(course.Id, out var rowsForCourse))
                {
                    var alreadyOnCurrentOrCompletedPrevious = rowsForCourse.Any(e =>
                        (e.CourseVersionId == targetVersionId || (isV1Target && e.CourseVersionId == null)) ||
                        (e.DeletedAt == null && !e.RemovedByHr && string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase)));
                    if (alreadyOnCurrentOrCompletedPrevious)
                    {
                        continue;
                    }
                }

                if (publishedVersion is not null)
                {
                    var availState = CourseVersionService.ResolveAvailabilityState(publishedVersion, today);
                    if (availState is CourseAvailabilityState.Scheduled or CourseAvailabilityState.Expired)
                    {
                        continue;
                    }
                }

                var dueDate = course.DueDays.HasValue && course.DueDays.Value > 0
                    ? (DateTimeOffset?)now.AddDays(course.DueDays.Value)
                    : null;
                dueDate = CourseVersionService.ClampDueDate(dueDate, publishedVersion?.AvailableUntil, companyZone);

                var isShared = course.CompanyId == null;
                var enrolSource = isShared ? "AUTO_REQUIRED" : (course.IsMandatory ? "AUTO_REQUIRED" : "COMPANY_AUDIENCE");

                var enr = new CourseEnrollment
                {
                    CompanyId = companyId,
                    CourseId = course.Id,
                    CourseVersionId = publishedVersion?.Id,
                    EmployeeId = employeeId,
                    UserId = userAccount?.Id,
                    Status = "In Progress",
                    EnrolSource = enrolSource,
                    ProgressPercentage = 0,
                    CompletedItemsCsv = string.Empty,
                    EnrolledAt = now,
                    DueDate = dueDate,
                    CreatedAt = now
                };

                context.CourseEnrollments.Add(enr);

                audit.Record(
                    context,
                    "CourseEnrollment",
                    AuditAction.Create,
                    course.Id,
                    $"Auto-enrolled employee {employee.FullName} in course '{course.Title}'",
                    new
                    {
                        action = "auto_enroll",
                        courseId = course.Id,
                        courseTitle = course.Title,
                        employeeId = employee.Id,
                        companyId = companyId,
                        source = enrolSource,
                        versionId = publishedVersion?.Id,
                        versionNo = publishedVersion?.VersionNo
                    }
                );

                try
                {
                    await context.SaveChangesAsync(ct);
                    enrolledCount++;

                    if (userAccount is not null)
                    {
                        var notifEvent = new NotificationEvent
                        {
                            OperationId = Guid.NewGuid(),
                            EntityType = "Course",
                            EntityId = course.Id,
                            State = "ASSIGNMENT",
                            CreatedAt = now,
                            Status = "PROCESSED",
                            Attempts = 1,
                            NextAttemptAt = now
                        };
                        context.NotificationEvents.Add(notifEvent);
                        await context.SaveChangesAsync(ct);

                        var notif = new NotificationRecipient
                        {
                            EventId = notifEvent.Id,
                            UserId = userAccount.Id,
                            CompanyId = companyId,
                            DeduplicationKey = publishedVersion is not null
                                ? $"learning-auto-enroll-{course.Id}-v{publishedVersion.Id}-{userAccount.Id}"
                                : $"learning-auto-enroll-{course.Id}-{userAccount.Id}",
                            Category = "LEARNING",
                            Kind = "ASSIGNMENT",
                            Title = "New Training Course Assigned",
                            Summary = $"You have been assigned to complete the training course '{course.Title}'.",
                            ModuleSlug = "my-training",
                            EntityType = "Course",
                            EntityId = course.Id,
                            State = "ASSIGNMENT",
                            RequiresAction = true,
                            InAppVisible = true,
                            CreatedAt = now
                        };

                        try
                        {
                            context.NotificationRecipients.Add(notif);
                            await context.SaveChangesAsync(ct);
                        }
                        catch (Exception exNotif) when (!inCallerTransaction && exNotif is not OperationCanceledException)
                        {
                            context.Entry(notif).State = EntityState.Detached;
                            logger?.LogWarning(exNotif, "Failed to deliver auto-enroll notification for user {UserId} and course {CourseId}", userAccount.Id, course.Id);
                        }
                    }
                }
                catch (DbUpdateException ex) when (!inCallerTransaction)
                {
                    context.Entry(enr).State = EntityState.Detached;
                    foreach (var auditEntry in context.ChangeTracker.Entries<AuditLog>().Where(e => e.State == EntityState.Added))
                    {
                        auditEntry.State = EntityState.Detached;
                    }

                    if (IsDuplicateKeyException(ex))
                    {
                        logger?.LogDebug(ex, "Enrollment already exists for employee {EmployeeId} and course {CourseId}", employeeId, course.Id);
                    }
                    else
                    {
                        logger?.LogError(ex, "Failed to auto-enroll employee {EmployeeId} into course {CourseId}", employeeId, course.Id);
                    }
                }
            }

            return enrolledCount;
        }
        finally
        {
            if (isOwner)
            {
                await context.DisposeAsync();
            }
            scope?.Dispose();
        }
    }

    private async Task NotifyEnrolledBatchAsync(
        HrmsDbContext context, Course course, long? versionId, IReadOnlyList<CourseEnrollment> enrollments,
        DateTimeOffset now, CancellationToken ct)
    {
        var prefix = versionId.HasValue ? $"learning-auto-enroll-{course.Id}-v{versionId}-" : $"learning-auto-enroll-{course.Id}-";
        var byKey = enrollments.Where(e => e.UserId.HasValue).ToDictionary(e => prefix + e.UserId);
        if (byKey.Count == 0) return;
        var keys = byKey.Keys.ToArray();
        var added = new List<NotificationRecipient>();
        try
        {
            var existing = await context.NotificationRecipients.AsNoTracking()
                .Where(row => keys.Contains(row.DeduplicationKey))
                .Select(row => row.DeduplicationKey)
                .ToListAsync(ct);
            foreach (var key in existing)
                byKey.Remove(key);

            foreach (var (key, enrollment) in byKey)
                added.Add(new NotificationRecipient
                {
                    Event = new NotificationEvent
                    {
                        OperationId = Guid.NewGuid(), EntityType = "Course", EntityId = course.Id,
                        State = "ASSIGNMENT", CreatedAt = now, Status = "PROCESSED", Attempts = 1, NextAttemptAt = now
                    },
                    UserId = enrollment.UserId!.Value, CompanyId = enrollment.CompanyId, DeduplicationKey = key,
                    Category = "LEARNING", Kind = "ASSIGNMENT", Title = "New Training Course Assigned",
                    Summary = $"You have been assigned to complete the training course '{course.Title}'.",
                    ModuleSlug = "my-training", EntityType = "Course", EntityId = course.Id, State = "ASSIGNMENT",
                    RequiresAction = true, InAppVisible = true, CreatedAt = now,
                });

            if (added.Count == 0) return;
            context.NotificationRecipients.AddRange(added);
            await context.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            foreach (var row in added)
            {
                var notificationEvent = row.Event;
                context.Entry(row).State = EntityState.Detached;
                if (notificationEvent is not null)
                    context.Entry(notificationEvent).State = EntityState.Detached;
            }
            logger?.LogWarning(ex, "Failed to deliver auto-enroll notifications for course {CourseId}", course.Id);
        }
    }

    public Task<int> AutoEnrollCourseAsync(long courseId, CancellationToken ct = default)
        => AutoEnrollCourseAsync(courseId, null, ct);

    public async Task<int> AutoEnrollCourseAsync(long courseId, HrmsDbContext? targetDb, CancellationToken ct = default)
    {
        var (context, scope, isOwner) = targetDb != null ? (targetDb, (IServiceScope?)null, false) : CreateIsolatedContext();
        try
        {
            var course = await context.Courses
                .AsNoTracking()
                .AsSplitQuery()
                .Include(c => c.Versions)
                .Include(c => c.AudienceCompanies)
                .Include(c => c.AudienceDepartments)
                .Include(c => c.TargetDepartments)
                .Include(c => c.TargetEmployees)
                .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null && c.Status == "Published", ct);

            if (course is null) return 0;

            var isShared = course.CompanyId == null;
            var isAuto = isShared
                ? string.Equals(course.EnrolmentMode, "REQUIRED", StringComparison.OrdinalIgnoreCase)
                : course.AutoEnroll;

            if (!isAuto) return 0;

            // Find all candidate active employees
            IQueryable<Employee> empQuery = context.Employees
                .AsNoTracking()
                .Where(e => e.DeletedAt == null && e.IsActive && e.Company.DeletedAt == null && e.Company.IsActive);

            if (isShared)
            {
                var scopeType = course.AudienceScope ?? "ALL";
                if (!string.Equals(scopeType, "ALL", StringComparison.OrdinalIgnoreCase))
                {
                    var allDeptCompanyIds = course.AudienceCompanies
                        .Where(ac => ac.AllDepartments && ac.DeletedAt == null)
                        .Select(ac => ac.CompanyId)
                        .ToList();

                    empQuery = empQuery.Where(e =>
                        allDeptCompanyIds.Contains(e.CompanyId) ||
                        context.CourseAudienceDepartments.Any(audience =>
                            audience.CourseId == courseId && audience.DeletedAt == null
                            && audience.CompanyId == e.CompanyId && audience.DepartmentId == e.DepartmentId)
                    );
                }
            }
            else
            {
                var companyId = course.CompanyId!.Value;
                empQuery = empQuery.Where(e => e.CompanyId == companyId);

                var targetAudience = course.TargetAudienceType ?? "ALL";
                if (string.Equals(targetAudience, "ASSIGNED_ONLY", StringComparison.OrdinalIgnoreCase))
                {
                    return 0;
                }
                if (string.Equals(targetAudience, "DEPARTMENT", StringComparison.OrdinalIgnoreCase))
                {
                    var deptIds = course.TargetDepartments.Where(d => d.DeletedAt == null).Select(d => d.DepartmentId).ToList();
                    empQuery = empQuery.Where(e => deptIds.Contains(e.DepartmentId));
                }
                else if (string.Equals(targetAudience, "INDIVIDUAL", StringComparison.OrdinalIgnoreCase))
                {
                    var empIds = course.TargetEmployees.Where(te => te.DeletedAt == null).Select(te => te.EmployeeId).ToList();
                    empQuery = empQuery.Where(e => empIds.Contains(e.Id));
                }
            }

            var candidateEmployees = await empQuery.ToListAsync(ct);
            if (candidateEmployees.Count == 0) return 0;

            var publishedVersion = course.Versions
                .Where(v => v.Status == "Published" && v.DeletedAt == null)
                .OrderByDescending(v => v.VersionNo)
                .FirstOrDefault();
            var targetVersionId = publishedVersion?.Id;
            var isV1Target = (publishedVersion?.VersionNo ?? 1) == 1;

            // Skip employees who already have an enrollment on the target published version (active or RemovedByHr)
            // OR who already completed an earlier version. Incomplete older-version learners automatically roll into v2.
            var existingEnrollments = await context.CourseEnrollments
                .AsNoTracking()
                .Where(e => e.CourseId == course.Id && (e.DeletedAt == null || e.RemovedByHr))
                .Select(e => new { e.EmployeeId, e.CourseVersionId, e.Status, e.RemovedByHr, e.DeletedAt })
                .ToListAsync(ct);

            var skipEmpIds = existingEnrollments
                .Where(e =>
                    (e.CourseVersionId == targetVersionId || (isV1Target && e.CourseVersionId == null)) ||
                    (e.DeletedAt == null && !e.RemovedByHr && string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase)))
                .Select(e => e.EmployeeId)
                .ToHashSet();

            var toEnroll = candidateEmployees.Where(e => !skipEmpIds.Contains(e.Id)).ToList();
            if (toEnroll.Count == 0) return 0;

            var candidateEmpIds = toEnroll.Select(e => e.Id).ToList();
            var userMap = await context.Users.AsNoTracking()
                .Where(u => u.EmployeeId.HasValue && candidateEmpIds.Contains(u.EmployeeId.Value)
                    && u.DeletedAt == null && u.IsActive)
                .GroupBy(u => u.EmployeeId!.Value)
                .Select(group => new { EmployeeId = group.Key, UserId = group.Min(u => u.Id) })
                .ToDictionaryAsync(u => u.EmployeeId, u => u.UserId, ct);

            var now = DateTimeOffset.UtcNow;
            var baseDueDate = course.DueDays is > 0
                ? (DateTimeOffset?)now.AddDays(course.DueDays.Value)
                : null;
            var enrolSource = isShared || course.IsMandatory ? "AUTO_REQUIRED" : "COMPANY_AUDIENCE";
            var companyTodayAndZoneCache = new Dictionary<long, (DateOnly Today, TimeZoneInfo Zone)>();
            var enrolledCount = 0;

            foreach (var batch in toEnroll.Chunk(100))
            {
                var eligible = new List<(Employee Employee, long? UserId, DateTimeOffset? DueDate)>();
                foreach (var emp in batch)
                {
                    if (!companyTodayAndZoneCache.TryGetValue(emp.CompanyId, out var tzInfo))
                    {
                        tzInfo = await GetCompanyTodayAndZoneAsync(context, emp.CompanyId, ct);
                        companyTodayAndZoneCache[emp.CompanyId] = tzInfo;
                    }
                    if (publishedVersion is not null && CourseVersionService.ResolveAvailabilityState(publishedVersion, tzInfo.Today)
                        is CourseAvailabilityState.Scheduled or CourseAvailabilityState.Expired)
                        continue;

                    eligible.Add((emp, userMap.TryGetValue(emp.Id, out var userId) ? userId : null,
                        CourseVersionService.ClampDueDate(baseDueDate, publishedVersion?.AvailableUntil, tzInfo.Zone)));
                }

                if (eligible.Count == 0) continue;
                IReadOnlyList<CourseEnrollment> saved;
                try
                {
                    saved = await SaveEnrollmentsAsync(eligible);
                }
                catch (DbUpdateException ex) when (IsDuplicateKeyException(ex))
                {
                    // Another publisher or sync may have enrolled a learner after our read.
                    var recovered = new List<CourseEnrollment>();
                    foreach (var entry in eligible)
                    {
                        try
                        {
                            recovered.AddRange(await SaveEnrollmentsAsync([entry]));
                        }
                        catch (DbUpdateException duplicate) when (IsDuplicateKeyException(duplicate))
                        {
                            logger?.LogDebug(duplicate, "Enrollment already exists for employee {EmployeeId} and course {CourseId}",
                                entry.Employee.Id, course.Id);
                        }
                    }
                    saved = recovered;
                }

                enrolledCount += saved.Count;
                await NotifyEnrolledBatchAsync(context, course, targetVersionId, saved, now, ct);
            }

            async Task<List<CourseEnrollment>> SaveEnrollmentsAsync(
                IReadOnlyList<(Employee Employee, long? UserId, DateTimeOffset? DueDate)> entries)
            {
                var priorAudit = context.ChangeTracker.Entries<AuditLog>()
                    .Where(entry => entry.State == EntityState.Added).Select(entry => entry.Entity).ToHashSet();
                var enrollments = entries.Select(entry => new CourseEnrollment
                {
                    CompanyId = entry.Employee.CompanyId, CourseId = course.Id, CourseVersionId = targetVersionId,
                    EmployeeId = entry.Employee.Id, UserId = entry.UserId, Status = "In Progress",
                    EnrolSource = enrolSource, CompletedItemsCsv = string.Empty,
                    EnrolledAt = now, DueDate = entry.DueDate, CreatedAt = now,
                }).ToList();
                context.CourseEnrollments.AddRange(enrollments);

                foreach (var (emp, _, _) in entries)
                    audit.Record(context, "CourseEnrollment", AuditAction.Create, course.Id,
                        $"Auto-enrolled employee {emp.FullName} in course '{course.Title}'",
                        new { action = "auto_enroll", courseId = course.Id, courseTitle = course.Title,
                            employeeId = emp.Id, companyId = emp.CompanyId, source = enrolSource,
                            versionId = targetVersionId, versionNo = publishedVersion?.VersionNo });

                try
                {
                    await context.SaveChangesAsync(ct);
                    return enrollments;
                }
                catch (DbUpdateException)
                {
                    foreach (var enrollment in enrollments)
                        context.Entry(enrollment).State = EntityState.Detached;
                    foreach (var entry in context.ChangeTracker.Entries<AuditLog>()
                                 .Where(entry => entry.State == EntityState.Added && !priorAudit.Contains(entry.Entity)).ToList())
                        entry.State = EntityState.Detached;
                    throw;
                }
            }

            return enrolledCount;
        }
        finally
        {
            if (isOwner)
            {
                await context.DisposeAsync();
            }
            scope?.Dispose();
        }
    }

    public Task<AssignResult> AssignEmployeesAsync(long courseId, List<long> employeeIds, ClaimsPrincipal actor, CancellationToken ct = default)
        => AssignEmployeesAsync(courseId, employeeIds, actor, null, null, null, ct);

    public async Task<AssignResult> AssignEmployeesAsync(
        long courseId,
        List<long> employeeIds,
        ClaimsPrincipal actor,
        long? targetVersionId,
        int? dueDaysOverride = null,
        DateTimeOffset? explicitDueDate = null,
        CancellationToken ct = default)
    {
        var activeCompanyId = companyContext.CompanyId ?? actor.GetCompanyId();
        if (!activeCompanyId.HasValue)
        {
            return new AssignResult(false, 0, Loc.T("Active company required."), ["Active company required."]);
        }

        var manageAccess = await navigation.GetModuleAccessAsync(actor, "courses-training", ct);
        var assignUsersAccess = await navigation.GetModuleAccessAsync(actor, "learning-assign-users", ct);
        var canAssign = (assignUsersAccess is not null && assignUsersAccess.CanCreate)
            || (manageAccess is not null && (manageAccess.CanCreate || manageAccess.CanEdit));
        if (!canAssign)
        {
            return new AssignResult(false, 0, Loc.T("You do not have permission to assign courses."), ["Unauthorized."]);
        }

        var course = await db.Courses
            .AsSplitQuery()
            .Include(c => c.Versions)
            .Include(c => c.AudienceCompanies)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null && c.Status == "Published", ct);

        if (course is null)
        {
            return new AssignResult(false, 0, Loc.T("Course not found or not published."), ["Course not found or not published."]);
        }

        // Validate course availability for active company
        if (course.CompanyId.HasValue)
        {
            if (course.CompanyId.Value != activeCompanyId.Value)
            {
                return new AssignResult(false, 0, Loc.T("Course does not belong to your company."), ["Cross-company assignment rejected."]);
            }
        }
        else
        {
            // Shared course: Check if active company is in audience
            var isAvailable = string.Equals(course.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase)
                || course.AudienceCompanies.Any(ac => ac.CompanyId == activeCompanyId.Value && ac.DeletedAt == null);

            if (!isAvailable)
            {
                return new AssignResult(false, 0, Loc.T("This shared course is not available to your company."), ["Company outside course audience."]);
            }
        }

        if (employeeIds == null || employeeIds.Count == 0)
        {
            return new AssignResult(false, 0, Loc.T("No employees selected."), ["No employees selected."]);
        }

        // Validate ALL employees belong to active company
        var targetEmployees = await db.Employees
            .Where(e => employeeIds.Contains(e.Id) && e.CompanyId == activeCompanyId.Value && e.DeletedAt == null && e.IsActive)
            .ToListAsync(ct);

        if (targetEmployees.Count != employeeIds.Distinct().Count())
        {
            return new AssignResult(false, 0, Loc.T("All assigned employees must belong to the active company."), ["One or more employees do not belong to the active company."]);
        }

        var publishedVersion = targetVersionId.HasValue
            ? course.Versions.FirstOrDefault(v => v.Id == targetVersionId.Value && v.Status == "Published" && v.DeletedAt == null)
            : course.LatestPublishedVersion
              ?? await db.CourseVersions.Where(v => v.CourseId == course.Id && v.Status == "Published" && v.DeletedAt == null)
                  .OrderByDescending(v => v.VersionNo).FirstOrDefaultAsync(ct);

        if (targetVersionId.HasValue && publishedVersion is null)
        {
            return new AssignResult(false, 0, Loc.T("Selected course version is not published."), ["Target version is not published."]);
        }

        var (today, companyZone) = await GetCompanyTodayAndZoneAsync(db, activeCompanyId.Value, ct);
        if (publishedVersion?.AvailableUntil.HasValue == true && today > publishedVersion.AvailableUntil.Value)
        {
            return new AssignResult(
                false,
                0,
                Loc.T("Cannot assign employees because this course version expired on {0}.", publishedVersion.AvailableUntil.Value.ToString("dd MMM yyyy")),
                ["Version availability window has expired."]
            );
        }

        var targetVersionKey = publishedVersion?.Id;

        // Scope existing check to (CourseId, TargetVersionId) so learners who completed v1 CAN be assigned v2!
        // Also fetch RemovedByHr rows on this version so explicit HR assignment can reactivate them cleanly.
        var existingForVersion = await db.CourseEnrollments
            .Where(e => e.CourseId == course.Id && e.CourseVersionId == targetVersionKey && e.DeletedAt == null)
            .ToListAsync(ct);
        var existingActiveEmpIds = existingForVersion
            .Where(e => !e.RemovedByHr)
            .Select(e => e.EmployeeId)
            .ToHashSet();
        var removedForVersionMap = existingForVersion
            .Where(e => e.RemovedByHr)
            .GroupBy(e => e.EmployeeId)
            .ToDictionary(g => g.Key, g => g.First());

        var toAssign = targetEmployees.Where(e => !existingActiveEmpIds.Contains(e.Id)).ToList();
        if (toAssign.Count == 0)
        {
            return new AssignResult(true, 0, Loc.T("Selected employees are already assigned to this version."), []);
        }

        var toAssignIds = toAssign.Select(e => e.Id).ToList();
        var userMap = await db.Users
            .Where(u => u.EmployeeId.HasValue && toAssignIds.Contains(u.EmployeeId.Value) && u.DeletedAt == null)
            .ToDictionaryAsync(u => u.EmployeeId!.Value, u => u.Id, ct);

        var actorUserIdStr = actor.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(actorUserIdStr, out var actorUserId);

        var now = DateTimeOffset.UtcNow;
        DateTimeOffset? dueDate;
        if (explicitDueDate.HasValue)
        {
            dueDate = explicitDueDate.Value;
        }
        else
        {
            var effectiveDueDays = dueDaysOverride ?? course.DueDays;
            if (effectiveDueDays.HasValue && effectiveDueDays.Value > 0)
            {
                var anchorDate = now;
                if (publishedVersion?.AvailableFrom.HasValue == true && publishedVersion.AvailableFrom.Value > today)
                {
                    var localStart = DateTime.SpecifyKind(publishedVersion.AvailableFrom.Value.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
                    var utcStart = TimeZoneInfo.ConvertTimeToUtc(localStart, companyZone);
                    anchorDate = new DateTimeOffset(utcStart, TimeSpan.Zero);
                }
                dueDate = anchorDate.AddDays(effectiveDueDays.Value);
            }
            else
            {
                dueDate = null;
            }
        }

        dueDate = CourseVersionService.ClampDueDate(dueDate, publishedVersion?.AvailableUntil, companyZone);

        var assignedCount = 0;

        foreach (var emp in toAssign)
        {
            userMap.TryGetValue(emp.Id, out var userId);

            CourseEnrollment enr;
            if (removedForVersionMap.TryGetValue(emp.Id, out var previouslyRemoved))
            {
                previouslyRemoved.RemovedByHr = false;
                previouslyRemoved.RemovalReason = null;
                previouslyRemoved.Status = "In Progress";
                previouslyRemoved.EnrolSource = "ASSIGNED";
                previouslyRemoved.AssignedByUserId = actorUserId > 0 ? actorUserId : null;
                previouslyRemoved.ProgressPercentage = 0;
                previouslyRemoved.CompletedItemsCsv = string.Empty;
                previouslyRemoved.QuizScore = null;
                previouslyRemoved.CompletionDate = null;
                previouslyRemoved.EnrolledAt = now;
                previouslyRemoved.DueDate = dueDate;
                previouslyRemoved.UpdatedAt = now;
                enr = previouslyRemoved;
            }
            else
            {
                enr = new CourseEnrollment
                {
                    CompanyId = activeCompanyId.Value,
                    CourseId = course.Id,
                    CourseVersionId = targetVersionKey,
                    EmployeeId = emp.Id,
                    UserId = userId > 0 ? userId : null,
                    Status = "In Progress",
                    EnrolSource = "ASSIGNED",
                    AssignedByUserId = actorUserId > 0 ? actorUserId : null,
                    ProgressPercentage = 0,
                    CompletedItemsCsv = string.Empty,
                    EnrolledAt = now,
                    DueDate = dueDate,
                    CreatedAt = now
                };
                db.CourseEnrollments.Add(enr);
            }

            audit.Record(
                "CourseEnrollment",
                AuditAction.Create,
                course.Id,
                $"HR assigned employee {emp.FullName} to course '{course.Title}'",
                new
                {
                    action = "assign",
                    courseId = course.Id,
                    courseTitle = course.Title,
                    employeeId = emp.Id,
                    companyId = activeCompanyId.Value,
                    assignedByUserId = actorUserId,
                    source = "ASSIGNED",
                    versionId = publishedVersion?.Id,
                    versionNo = publishedVersion?.VersionNo
                }
            );

            try
            {
                await db.SaveChangesAsync(ct);
                assignedCount++;

                if (userId > 0)
                {
                    var notifEvent = new NotificationEvent
                    {
                        OperationId = Guid.NewGuid(),
                        EntityType = "Course",
                        EntityId = course.Id,
                        State = "ASSIGNMENT",
                        CreatedAt = now,
                        Status = "PROCESSED",
                        Attempts = 1,
                        NextAttemptAt = now
                    };
                    db.NotificationEvents.Add(notifEvent);
                    await db.SaveChangesAsync(ct);

                    var notif = new NotificationRecipient
                    {
                        EventId = notifEvent.Id,
                        UserId = userId,
                        CompanyId = activeCompanyId.Value,
                        DeduplicationKey = $"learning-assigned-{course.Id}-{publishedVersion?.Id ?? 0}-{userId}",
                        Category = "LEARNING",
                        Kind = "ASSIGNMENT",
                        Title = "New Training Course Assigned",
                        Summary = $"You have been assigned to complete the training course '{course.Title}'.",
                        ModuleSlug = "my-training",
                        EntityType = "Course",
                        EntityId = course.Id,
                        State = "ASSIGNMENT",
                        RequiresAction = true,
                        InAppVisible = true,
                        CreatedAt = now
                    };

                    try
                    {
                        db.NotificationRecipients.Add(notif);
                        await db.SaveChangesAsync(ct);
                    }
                    catch (Exception exNotif)
                    {
                        db.Entry(notif).State = EntityState.Detached;
                        logger?.LogWarning(exNotif, "Failed to deliver assignment notification for user {UserId} and course {CourseId}", userId, course.Id);
                    }
                }
            }
            catch (DbUpdateException ex)
            {
                db.Entry(enr).State = EntityState.Detached;
                if (!IsDuplicateKeyException(ex))
                {
                    logger?.LogError(ex, "Failed to assign employee {EmployeeId} to course {CourseId}", emp.Id, course.Id);
                }
            }
        }

        return new AssignResult(true, assignedCount, Loc.T("Successfully assigned {0} employee(s).", assignedCount), []);
    }

    public async Task<bool> IsAuthorizedPlatformManagerAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return false;

        var access = await navigation.GetModuleAccessAsync(user, "shared-course-library", ct);
        if (access is null) return false;

        if (db.Model.FindEntityType(typeof(PlatformUserRole)) is null) return false;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var isPlatformMember = await db.PlatformUserRoles.AsNoTracking().AnyAsync(r =>
            r.UserId == userId &&
            r.User.IsActive && r.User.DeletedAt == null && r.User.LockedAt == null &&
            r.Role.IsActive && r.Role.DeletedAt == null &&
            r.ValidFrom <= today && (r.ValidUntil == null || r.ValidUntil >= today), ct);

        return isPlatformMember;
    }

    private static bool IsDuplicateKeyException(DbUpdateException ex)
    {
        var message = ex.InnerException?.Message ?? ex.Message;
        return message.Contains("IX_course_enrollments", StringComparison.OrdinalIgnoreCase)
            || message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
            || message.Contains("unique constraint", StringComparison.OrdinalIgnoreCase)
            || (ex.InnerException is Microsoft.Data.SqlClient.SqlException sqlEx && (sqlEx.Number == 2601 || sqlEx.Number == 2627));
    }
}
