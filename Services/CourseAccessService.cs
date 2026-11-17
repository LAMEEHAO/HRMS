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
    Task<CourseAccessResult> ValidateCourseAccessAsync(Course course, ClaimsPrincipal user, CancellationToken ct = default);
    Task<bool> CanSelfEnrollAsync(Course course, ClaimsPrincipal user, CancellationToken ct = default);
    Task<CourseEnrollment?> EnrollAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default);
    Task<int> AutoEnrollEmployeeAsync(long employeeId, CancellationToken ct = default);
    Task<int> AutoEnrollEmployeeAsync(long employeeId, long? overrideCompanyId, CancellationToken ct = default);
    Task<int> AutoEnrollEmployeeAsync(long employeeId, long? overrideCompanyId, long? overrideDepartmentId, bool? overrideIsActive = null, CancellationToken ct = default);
    Task<int> AutoEnrollCourseAsync(long courseId, CancellationToken ct = default);
    Task<int> AutoEnrollCourseAsync(long courseId, HrmsDbContext? targetDb, CancellationToken ct = default);
    Task<AssignResult> AssignEmployeesAsync(long courseId, List<long> employeeIds, ClaimsPrincipal actor, CancellationToken ct = default);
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
    CourseEnrollment? Enrollment = null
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
    Func<HrmsDbContext>? dbContextFactory = null) : ICourseAccessService
{
    public async Task<CourseAccessResult> ValidateCourseAccessAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var course = await db.Courses
            .AsNoTracking()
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

        return await ValidateCourseAccessAsync(course, user, ct);
    }

    public async Task<CourseAccessResult> ValidateCourseAccessAsync(Course course, ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (course.DeletedAt != null)
        {
            return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, Loc.T("Course not found."));
        }

        var activeCompanyId = companyContext.CompanyId ?? user.GetCompanyId();
        if (!activeCompanyId.HasValue)
        {
            return new CourseAccessResult(false, IsNotFound: false, IsForbidden: true, Loc.T("Active company required."));
        }

        // Shared course (CompanyId == null) is available if in audience; company course must belong to active company
        if (course.CompanyId.HasValue && course.CompanyId.Value != activeCompanyId.Value)
        {
            return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, Loc.T("Course not found in active company."));
        }

        var employeeIdStr = user.FindFirstValue("employee_id");
        long.TryParse(employeeIdStr, out var employeeId);

        // 1. Existing enrolment check FIRST:
        // A user's own enrolment is checked first and pins the version they started, even when
        // the user has management (courses-training create/edit) rights.
        if (employeeId > 0)
        {
            var existingEnrollment = await db.CourseEnrollments
                .Include(e => e.Certificates)
                .Include(e => e.Version)
                .FirstOrDefaultAsync(e => e.CourseId == course.Id && e.EmployeeId == employeeId && e.DeletedAt == null && !e.RemovedByHr, ct);

            if (existingEnrollment is not null)
            {
                long? targetVersionId = existingEnrollment.CourseVersionId;
                if (!targetVersionId.HasValue)
                {
                    var v1 = course.Versions.FirstOrDefault(v => v.VersionNo == 1 && v.DeletedAt == null);
                    targetVersionId = v1?.Id;
                }

                await LoadVersionContentAsync(course, targetVersionId, ct);

                return new CourseAccessResult(
                    true,
                    IsNotFound: false,
                    IsForbidden: false,
                    Course: course,
                    EmployeeId: employeeId,
                    CompanyId: activeCompanyId.Value,
                    HasManagementAccess: false,
                    Enrollment: existingEnrollment
                );
            }
        }

        // 2. The management branch applies only when the user has no enrolment
        var manageAccess = await navigation.GetModuleAccessAsync(user, "courses-training", ct);
        var hasManagementAccess = manageAccess is not null && (manageAccess.CanCreate || manageAccess.CanEdit);

        if (hasManagementAccess)
        {
            if (course.CompanyId == null && !await IsCourseAvailableToCompanyAsync(course, activeCompanyId.Value, ct))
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
                HasManagementAccess: true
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

        // 3. For learners without an existing enrolment: Must be Published
        // "a Draft or PendingApproval version is never visible to learners."
        var publishedVersion = course.Versions
            .Where(v => v.Status == "Published" && v.DeletedAt == null)
            .OrderByDescending(v => v.VersionNo)
            .FirstOrDefault();

        if (course.Versions.Any())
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

        // 3. Must be eligible according to audience rules
        var isEligible = await IsEligibleLearnerAsync(course, activeCompanyId.Value, employee.DepartmentId, employee.Id, ct);
        if (!isEligible)
        {
            return new CourseAccessResult(false, IsNotFound: false, IsForbidden: true, Loc.T("This course is restricted to specific departments or staff members."));
        }

        await LoadVersionContentAsync(course, publishedVersion?.Id, ct);

        return new CourseAccessResult(
            true,
            IsNotFound: false,
            IsForbidden: false,
            Course: course,
            EmployeeId: employeeId,
            CompanyId: activeCompanyId.Value,
            HasManagementAccess: false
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

        List<CourseModule> versionModules;
        if (targetVersionId.HasValue)
        {
            versionModules = await db.CourseModules
                .AsNoTracking()
                .Include(m => m.Blocks.OrderBy(b => b.SortOrder))
                .Where(m => m.CourseVersionId == targetVersionId.Value && m.DeletedAt == null)
                .OrderBy(m => m.SortOrder)
                .ToListAsync(ct);
        }
        else
        {
            versionModules = await db.CourseModules
                .AsNoTracking()
                .Include(m => m.Blocks.OrderBy(b => b.SortOrder))
                .Where(m => m.CourseId == course.Id && m.CourseVersionId == null && m.DeletedAt == null)
                .OrderBy(m => m.SortOrder)
                .ToListAsync(ct);
        }

        CourseQuiz? versionQuiz = null;
        if (targetVersionId.HasValue)
        {
            versionQuiz = await db.CourseQuizzes
                .AsNoTracking()
                .Include(q => q.Questions.OrderBy(x => x.SortOrder))
                    .ThenInclude(q => q.Options.OrderBy(o => o.OptionIndex))
                .FirstOrDefaultAsync(q => q.CourseVersionId == targetVersionId.Value && q.DeletedAt == null, ct);
        }
        if (versionQuiz is null)
        {
            versionQuiz = await db.CourseQuizzes
                .AsNoTracking()
                .Include(q => q.Questions.OrderBy(x => x.SortOrder))
                    .ThenInclude(q => q.Options.OrderBy(o => o.OptionIndex))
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

        return true;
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

        var employee = await db.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && e.CompanyId == activeCompanyId.Value && e.DeletedAt == null && e.IsActive, ct);
        if (employee is null) return false;

        // Check if already enrolled
        var alreadyEnrolled = await db.CourseEnrollments
            .AnyAsync(e => e.CourseId == course.Id && e.EmployeeId == employeeId && e.DeletedAt == null && !e.RemovedByHr, ct);
        if (alreadyEnrolled) return false;

        var isEligible = await IsEligibleLearnerAsync(course, activeCompanyId.Value, employee.DepartmentId, employee.Id, ct);
        if (!isEligible) return false;

        // Shared course: Only mode SELF may self-enrol
        if (course.CompanyId == null)
        {
            var mode = course.EnrolmentMode ?? "SELF";
            return string.Equals(mode, "SELF", StringComparison.OrdinalIgnoreCase);
        }

        // Company course: Only audience ALL may self-enrol (DEPARTMENT and INDIVIDUAL are assigned by HR)
        var targetType = course.TargetAudienceType ?? "ALL";
        return string.Equals(targetType, "ALL", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<CourseEnrollment?> EnrollAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var course = await db.Courses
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

        var existing = await db.CourseEnrollments
            .Include(e => e.Certificates)
            .Include(e => e.Version)
            .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId && e.DeletedAt == null && !e.RemovedByHr, ct);

        if (existing is not null)
        {
            return existing;
        }

        var canEnroll = await CanSelfEnrollAsync(course, user, ct);
        if (!canEnroll) return null;

        var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var userId);

        var dueDate = course.DueDays.HasValue && course.DueDays.Value > 0
            ? (DateTimeOffset?)DateTimeOffset.UtcNow.AddDays(course.DueDays.Value)
            : null;

        var publishedVersion = course.LatestPublishedVersion
            ?? await db.CourseVersions.Where(v => v.CourseId == course.Id && v.Status == "Published" && v.DeletedAt == null)
                .OrderByDescending(v => v.VersionNo).FirstOrDefaultAsync(ct);

        var enrollment = new CourseEnrollment
        {
            CompanyId = activeCompanyId.Value,
            CourseId = courseId,
            CourseVersionId = publishedVersion?.Id,
            EmployeeId = employeeId,
            UserId = userId > 0 ? userId : null,
            Status = "In Progress",
            EnrolSource = "SELF",
            ProgressPercentage = 0,
            CompletedItemsCsv = string.Empty,
            EnrolledAt = DateTimeOffset.UtcNow,
            DueDate = dueDate,
            CreatedAt = DateTimeOffset.UtcNow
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
                .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId && e.DeletedAt == null, ct);
            if (concurrentExisting is not null)
            {
                return concurrentExisting;
            }
            throw;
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

            var existingCourseIds = await context.CourseEnrollments
                .AsNoTracking()
                .Where(e => e.EmployeeId == employeeId && (e.DeletedAt == null || e.RemovedByHr))
                .Select(e => e.CourseId)
                .ToHashSetAsync(ct);

            var userAccount = await context.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.EmployeeId == employeeId && u.DeletedAt == null, ct);

            var enrolledCount = 0;
            var now = DateTimeOffset.UtcNow;

            foreach (var course in candidateCourses.Where(c => !existingCourseIds.Contains(c.Id)))
            {
                var dueDate = course.DueDays.HasValue && course.DueDays.Value > 0
                    ? (DateTimeOffset?)now.AddDays(course.DueDays.Value)
                    : null;

                var publishedVersion = course.Versions
                    .Where(v => v.Status == "Published" && v.DeletedAt == null)
                    .OrderByDescending(v => v.VersionNo)
                    .FirstOrDefault();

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
                            DeduplicationKey = $"learning-auto-enroll-{course.Id}-{userAccount.Id}",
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

    public Task<int> AutoEnrollCourseAsync(long courseId, CancellationToken ct = default)
        => AutoEnrollCourseAsync(courseId, null, ct);

    public async Task<int> AutoEnrollCourseAsync(long courseId, HrmsDbContext? targetDb, CancellationToken ct = default)
    {
        var (context, scope, isOwner) = targetDb != null ? (targetDb, (IServiceScope?)null, false) : CreateIsolatedContext();
        try
        {
            var course = await context.Courses
                .AsNoTracking()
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
                .Include(e => e.Company)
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

                    var specificDeptPairs = course.AudienceDepartments
                        .Where(ad => ad.DeletedAt == null)
                        .Select(ad => new { ad.CompanyId, ad.DepartmentId })
                        .ToList();

                    var specificDeptIds = specificDeptPairs.Select(p => p.DepartmentId).ToList();

                    empQuery = empQuery.Where(e =>
                        allDeptCompanyIds.Contains(e.CompanyId) ||
                        specificDeptIds.Contains(e.DepartmentId)
                    );
                }
            }
            else
            {
                var companyId = course.CompanyId!.Value;
                empQuery = empQuery.Where(e => e.CompanyId == companyId);

                var targetAudience = course.TargetAudienceType ?? "ALL";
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

            var existingEmpIds = await context.CourseEnrollments
                .AsNoTracking()
                .Where(e => e.CourseId == course.Id && (e.DeletedAt == null || e.RemovedByHr))
                .Select(e => e.EmployeeId)
                .ToHashSetAsync(ct);

            var toEnroll = candidateEmployees.Where(e => !existingEmpIds.Contains(e.Id)).ToList();
            if (toEnroll.Count == 0) return 0;

            var candidateEmpIds = toEnroll.Select(e => e.Id).ToList();
            var userMap = await context.Users
                .AsNoTracking()
                .Where(u => u.EmployeeId.HasValue && candidateEmpIds.Contains(u.EmployeeId.Value) && u.DeletedAt == null)
                .ToDictionaryAsync(u => u.EmployeeId!.Value, u => u.Id, ct);

            var publishedVersion = course.Versions
                .Where(v => v.Status == "Published" && v.DeletedAt == null)
                .OrderByDescending(v => v.VersionNo)
                .FirstOrDefault();

            var now = DateTimeOffset.UtcNow;
            var dueDate = course.DueDays.HasValue && course.DueDays.Value > 0
                ? (DateTimeOffset?)now.AddDays(course.DueDays.Value)
                : null;

            var enrolSource = isShared ? "AUTO_REQUIRED" : (course.IsMandatory ? "AUTO_REQUIRED" : "COMPANY_AUDIENCE");
            var enrolledCount = 0;

            foreach (var emp in toEnroll)
            {
                userMap.TryGetValue(emp.Id, out var userId);

                var enr = new CourseEnrollment
                {
                    CompanyId = emp.CompanyId,
                    CourseId = course.Id,
                    CourseVersionId = publishedVersion?.Id,
                    EmployeeId = emp.Id,
                    UserId = userId > 0 ? userId : null,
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
                    $"Auto-enrolled employee {emp.FullName} in course '{course.Title}'",
                    new
                    {
                        action = "auto_enroll",
                        courseId = course.Id,
                        courseTitle = course.Title,
                        employeeId = emp.Id,
                        companyId = emp.CompanyId,
                        source = enrolSource,
                        versionId = publishedVersion?.Id,
                        versionNo = publishedVersion?.VersionNo
                    }
                );

                try
                {
                    await context.SaveChangesAsync(ct);
                    enrolledCount++;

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
                        context.NotificationEvents.Add(notifEvent);
                        await context.SaveChangesAsync(ct);

                        var notif = new NotificationRecipient
                        {
                            EventId = notifEvent.Id,
                            UserId = userId,
                            CompanyId = emp.CompanyId,
                            DeduplicationKey = $"learning-auto-enroll-{course.Id}-{userId}",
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
                        catch (Exception exNotif)
                        {
                            context.Entry(notif).State = EntityState.Detached;
                            logger?.LogWarning(exNotif, "Failed to deliver auto-enroll notification for user {UserId} and course {CourseId}", userId, course.Id);
                        }
                    }
                }
                catch (DbUpdateException ex)
                {
                    context.Entry(enr).State = EntityState.Detached;
                    foreach (var auditEntry in context.ChangeTracker.Entries<AuditLog>().Where(e => e.State == EntityState.Added))
                    {
                        auditEntry.State = EntityState.Detached;
                    }

                    if (IsDuplicateKeyException(ex))
                    {
                        logger?.LogDebug(ex, "Enrollment already exists for employee {EmployeeId} and course {CourseId}", emp.Id, course.Id);
                    }
                    else
                    {
                        logger?.LogError(ex, "Failed to auto-enroll employee {EmployeeId} into course {CourseId}", emp.Id, course.Id);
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

    public async Task<AssignResult> AssignEmployeesAsync(long courseId, List<long> employeeIds, ClaimsPrincipal actor, CancellationToken ct = default)
    {
        var activeCompanyId = companyContext.CompanyId ?? actor.GetCompanyId();
        if (!activeCompanyId.HasValue)
        {
            return new AssignResult(false, 0, Loc.T("Active company required."), ["Active company required."]);
        }

        var manageAccess = await navigation.GetModuleAccessAsync(actor, "courses-training", ct);
        if (manageAccess is null || (!manageAccess.CanCreate && !manageAccess.CanEdit))
        {
            return new AssignResult(false, 0, Loc.T("You do not have permission to assign courses."), ["Unauthorized."]);
        }

        var course = await db.Courses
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

        var existingEmpIds = await db.CourseEnrollments
            .Where(e => e.CourseId == course.Id && (e.DeletedAt == null || e.RemovedByHr))
            .Select(e => e.EmployeeId)
            .ToHashSetAsync(ct);

        var toAssign = targetEmployees.Where(e => !existingEmpIds.Contains(e.Id)).ToList();
        if (toAssign.Count == 0)
        {
            return new AssignResult(true, 0, Loc.T("Selected employees are already enrolled or were previously removed."), []);
        }

        var toAssignIds = toAssign.Select(e => e.Id).ToList();
        var userMap = await db.Users
            .Where(u => u.EmployeeId.HasValue && toAssignIds.Contains(u.EmployeeId.Value) && u.DeletedAt == null)
            .ToDictionaryAsync(u => u.EmployeeId!.Value, u => u.Id, ct);

        var actorUserIdStr = actor.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(actorUserIdStr, out var actorUserId);

        var publishedVersion = course.LatestPublishedVersion
            ?? await db.CourseVersions.Where(v => v.CourseId == course.Id && v.Status == "Published" && v.DeletedAt == null)
                .OrderByDescending(v => v.VersionNo).FirstOrDefaultAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var dueDate = course.DueDays.HasValue && course.DueDays.Value > 0
            ? (DateTimeOffset?)now.AddDays(course.DueDays.Value)
            : null;

        var assignedCount = 0;

        foreach (var emp in toAssign)
        {
            userMap.TryGetValue(emp.Id, out var userId);

            var enr = new CourseEnrollment
            {
                CompanyId = activeCompanyId.Value,
                CourseId = course.Id,
                CourseVersionId = publishedVersion?.Id,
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
                        DeduplicationKey = $"learning-assigned-{course.Id}-{userId}",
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

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var isPlatformMember = await db.PlatformUserRoles.AsNoTracking().AnyAsync(r =>
            r.UserId == userId &&
            r.User.IsActive && r.User.DeletedAt == null && r.User.LockedAt == null &&
            r.Role.IsActive && r.Role.DeletedAt == null &&
            r.ValidFrom <= today && (r.ValidUntil == null || r.ValidUntil >= today), ct);

        if (!isPlatformMember) return false;

        var access = await navigation.GetModuleAccessAsync(user, "shared-course-library", ct);
        return access is not null;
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
