using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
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
}

public sealed record CourseAccessResult(
    bool IsAllowed,
    bool IsNotFound,
    bool IsForbidden,
    string? FailureReason = null,
    Course? Course = null,
    long? EmployeeId = null,
    long? CompanyId = null,
    bool HasManagementAccess = false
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
            .Include(c => c.Modules.OrderBy(m => m.SortOrder))
                .ThenInclude(m => m.Blocks.OrderBy(b => b.SortOrder))
            .Include(c => c.Quiz)
                .ThenInclude(q => q!.Questions.OrderBy(x => x.SortOrder))
                    .ThenInclude(q => q.Options.OrderBy(o => o.OptionIndex))
            .Include(c => c.TargetDepartments)
            .Include(c => c.TargetEmployees)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null)
        {
            return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, "Course not found.");
        }

        return await ValidateCourseAccessAsync(course, user, ct);
    }

    public async Task<CourseAccessResult> ValidateCourseAccessAsync(Course course, ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (course.DeletedAt != null)
        {
            return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, "Course not found.");
        }

        var activeCompanyId = companyContext.CompanyId ?? user.GetCompanyId();
        if (!activeCompanyId.HasValue)
        {
            return new CourseAccessResult(false, IsNotFound: false, IsForbidden: true, "Active company required.");
        }

        // Shared course (CompanyId == null) is accessible to all companies; company-scoped course must match active company
        if (course.CompanyId.HasValue && course.CompanyId.Value != activeCompanyId.Value)
        {
            return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, "Course not found in active company.");
        }

        var manageAccess = await navigation.GetModuleAccessAsync(user, "courses-training", ct);
        var hasManagementAccess = manageAccess is not null;

        var employeeIdStr = user.FindFirstValue("employee_id");
        long.TryParse(employeeIdStr, out var employeeId);

        // Management users may inspect courses regardless of audience/status
        if (hasManagementAccess)
        {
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

        // Standard learner checks: Must be Published
        if (!string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase))
        {
            return new CourseAccessResult(false, IsNotFound: true, IsForbidden: false, "Course is not published.");
        }

        if (employeeId <= 0)
        {
            return new CourseAccessResult(false, IsNotFound: false, IsForbidden: true, "Employee record is required to access course materials.");
        }

        var employee = await db.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && e.CompanyId == activeCompanyId.Value && e.DeletedAt == null && e.IsActive, ct);

        if (employee is null)
        {
            return new CourseAccessResult(false, IsNotFound: false, IsForbidden: true, "Active employee record in current company not found.");
        }

        // Audience scoping
        var audienceType = course.TargetAudienceType ?? "ALL";
        var isAudienceAllowed = audienceType switch
        {
            "ALL" => true,
            "DEPARTMENT" => course.TargetDepartments.Any(td => td.DepartmentId == employee.DepartmentId && td.DeletedAt == null),
            "INDIVIDUAL" => course.TargetEmployees.Any(te => te.EmployeeId == employee.Id && te.DeletedAt == null),
            _ => true
        };

        if (!isAudienceAllowed)
        {
            return new CourseAccessResult(false, IsNotFound: false, IsForbidden: true, "This course is restricted to specific departments or staff members.");
        }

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

    public async Task<bool> CanSelfEnrollAsync(Course course, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var access = await ValidateCourseAccessAsync(course, user, ct);
        if (!access.IsAllowed || !access.EmployeeId.HasValue) return false;

        // Self-enrollment is allowed ONLY for published courses with TargetAudienceType ALL visible to active company.
        // Targeted courses (DEPARTMENT, INDIVIDUAL) are entered only through assignment.
        if (!string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(course.TargetAudienceType ?? "ALL", "ALL", StringComparison.OrdinalIgnoreCase)) return false;

        return true;
    }

    public async Task<CourseEnrollment?> EnrollAsync(long courseId, ClaimsPrincipal user, CancellationToken ct = default)
    {
        var course = await db.Courses
            .Include(c => c.TargetDepartments)
            .Include(c => c.TargetEmployees)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null, ct);

        if (course is null) return null;

        var canEnroll = await CanSelfEnrollAsync(course, user, ct);
        if (!canEnroll) return null;

        var activeCompanyId = companyContext.CompanyId ?? user.GetCompanyId();
        var employeeIdStr = user.FindFirstValue("employee_id");
        if (!activeCompanyId.HasValue || !long.TryParse(employeeIdStr, out var employeeId) || employeeId <= 0)
        {
            return null;
        }

        var existing = await db.CourseEnrollments
            .Include(e => e.Certificates)
            .FirstOrDefaultAsync(e => e.CourseId == courseId && e.EmployeeId == employeeId && e.DeletedAt == null, ct);

        if (existing is not null)
        {
            return existing;
        }

        var userIdStr = user.FindFirstValue(ClaimTypes.NameIdentifier);
        long.TryParse(userIdStr, out var userId);

        var dueDate = course.DueDays.HasValue && course.DueDays.Value > 0
            ? (DateTimeOffset?)DateTimeOffset.UtcNow.AddDays(course.DueDays.Value)
            : null;

        var enrollment = new CourseEnrollment
        {
            CompanyId = activeCompanyId.Value,
            CourseId = courseId,
            EmployeeId = employeeId,
            UserId = userId > 0 ? userId : null,
            Status = "In Progress",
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
                companyId = activeCompanyId.Value
            }
        );
        await db.SaveChangesAsync(ct);

        return enrollment;
    }

    private (HrmsDbContext Context, IDisposable? Scope, bool IsOwner) CreateIsolatedContext()
    {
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
            // fallback to db
        }
        return (db, null, false);
    }

    public Task<int> AutoEnrollEmployeeAsync(long employeeId, CancellationToken ct = default)
        => AutoEnrollEmployeeAsync(employeeId, null, null, null, ct);

    public Task<int> AutoEnrollEmployeeAsync(long employeeId, long? overrideCompanyId, CancellationToken ct = default)
        => AutoEnrollEmployeeAsync(employeeId, overrideCompanyId, null, null, ct);

    public async Task<int> AutoEnrollEmployeeAsync(long employeeId, long? overrideCompanyId, long? overrideDepartmentId, bool? overrideIsActive = null, CancellationToken ct = default)
    {
        var (context, scope, isOwner) = CreateIsolatedContext();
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

            var matchingCourses = await context.Courses
                .AsNoTracking()
                .Include(c => c.TargetDepartments)
                .Include(c => c.TargetEmployees)
                .Where(c => c.DeletedAt == null && c.Status == "Published" && c.AutoEnroll
                    && (c.CompanyId == null || c.CompanyId == companyId))
                .Where(c =>
                    c.TargetAudienceType == "ALL" ||
                    (c.TargetAudienceType == "DEPARTMENT" && c.TargetDepartments.Any(td => td.DepartmentId == deptId && td.DeletedAt == null)) ||
                    (c.TargetAudienceType == "INDIVIDUAL" && c.TargetEmployees.Any(te => te.EmployeeId == employee.Id && te.DeletedAt == null))
                )
                .ToListAsync(ct);

            if (matchingCourses.Count == 0) return 0;

            var existingCourseIds = await context.CourseEnrollments
                .AsNoTracking()
                .Where(e => e.EmployeeId == employeeId && e.DeletedAt == null)
                .Select(e => e.CourseId)
                .ToHashSetAsync(ct);

            var userAccount = await context.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.EmployeeId == employeeId && u.DeletedAt == null, ct);

            var enrolledCount = 0;
            var now = DateTimeOffset.UtcNow;

            foreach (var course in matchingCourses.Where(c => !existingCourseIds.Contains(c.Id)))
            {
                var dueDate = course.DueDays.HasValue && course.DueDays.Value > 0
                    ? (DateTimeOffset?)now.AddDays(course.DueDays.Value)
                    : null;

                var enr = new CourseEnrollment
                {
                    CompanyId = companyId,
                    CourseId = course.Id,
                    EmployeeId = employeeId,
                    UserId = userAccount?.Id,
                    Status = "In Progress",
                    ProgressPercentage = 0,
                    CompletedItemsCsv = string.Empty,
                    EnrolledAt = now,
                    DueDate = dueDate,
                    CreatedAt = now
                };

                context.CourseEnrollments.Add(enr);

                try
                {
                    await context.SaveChangesAsync(ct);
                    enrolledCount++;

                    audit.Record(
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
                            companyId = companyId
                        }
                    );

                    if (userAccount is not null)
                    {
                        var notif = new NotificationRecipient
                        {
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
                            logger?.LogWarning(exNotif, "Failed to deliver auto-enroll notification for user {UserId} and course {CourseId}", userAccount.Id, course.Id);
                        }
                    }
                }
                catch (DbUpdateException ex)
                {
                    context.Entry(enr).State = EntityState.Detached;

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

    private static bool IsDuplicateKeyException(DbUpdateException ex)
    {
        var message = ex.InnerException?.Message ?? ex.Message;
        return message.Contains("IX_course_enrollments", StringComparison.OrdinalIgnoreCase)
            || message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
            || message.Contains("unique constraint", StringComparison.OrdinalIgnoreCase)
            || (ex.InnerException is Microsoft.Data.SqlClient.SqlException sqlEx && (sqlEx.Number == 2601 || sqlEx.Number == 2627));
    }
}
