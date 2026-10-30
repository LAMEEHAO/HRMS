using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HrmsLogin.Services;

public interface ICourseAutoEnrollReconcileService
{
    Task<int> ReconcileAsync(CancellationToken ct = default);
}

public sealed class CourseAutoEnrollReconcileService(
    HrmsDbContext db,
    ICourseAccessService courseAccess,
    ILogger<CourseAutoEnrollReconcileService> logger) : ICourseAutoEnrollReconcileService
{
    private static readonly SemaphoreSlim _reconcileLock = new(1, 1);
    public const int BatchSize = 50;

    public async Task<int> ReconcileAsync(CancellationToken ct = default)
    {
        if (!await _reconcileLock.WaitAsync(0, ct))
        {
            logger.LogInformation("Course auto-enrollment reconciliation is already running; skipping duplicate invocation.");
            return 0;
        }

        try
        {
            // 1. Identify all published auto-enroll courses
            var autoCourses = await db.Courses
                .AsNoTracking()
                .Include(c => c.TargetDepartments)
                .Include(c => c.TargetEmployees)
                .Where(c => c.DeletedAt == null && c.Status == "Published" && c.AutoEnroll)
                .ToListAsync(ct);

            if (autoCourses.Count == 0) return 0;

            // 2. Process companies in batches
            var companyIds = await db.Companies
                .AsNoTracking()
                .Where(c => c.DeletedAt == null && c.IsActive)
                .Select(c => c.Id)
                .ToListAsync(ct);

            var totalEnrolled = 0;

            foreach (var companyId in companyIds)
            {
                if (ct.IsCancellationRequested) break;

                var applicableCourses = autoCourses
                    .Where(c => c.CompanyId == null || c.CompanyId == companyId)
                    .ToList();

                if (applicableCourses.Count == 0) continue;

                var allAudienceCourseIds = applicableCourses
                    .Where(c => string.Equals(c.TargetAudienceType, "ALL", StringComparison.OrdinalIgnoreCase))
                    .Select(c => c.Id)
                    .ToList();

                var deptCourses = applicableCourses
                    .Where(c => string.Equals(c.TargetAudienceType, "DEPARTMENT", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var indCourses = applicableCourses
                    .Where(c => string.Equals(c.TargetAudienceType, "INDIVIDUAL", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                // Query only active employees in this company who are missing a matching enrolment
                var employeesToProcess = await db.Employees
                    .AsNoTracking()
                    .Where(e => e.CompanyId == companyId && e.IsActive && e.DeletedAt == null)
                    .Where(e =>
                        (allAudienceCourseIds.Count > 0 && db.Courses.Any(c => allAudienceCourseIds.Contains(c.Id) && !db.CourseEnrollments.Any(en => en.CourseId == c.Id && en.EmployeeId == e.Id && en.DeletedAt == null)))
                        || (deptCourses.Count > 0 && db.Courses.Any(c => c.TargetAudienceType == "DEPARTMENT" && c.AutoEnroll && c.Status == "Published" && c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId) && c.TargetDepartments.Any(td => td.DepartmentId == e.DepartmentId && td.DeletedAt == null) && !db.CourseEnrollments.Any(en => en.CourseId == c.Id && en.EmployeeId == e.Id && en.DeletedAt == null)))
                        || (indCourses.Count > 0 && db.Courses.Any(c => c.TargetAudienceType == "INDIVIDUAL" && c.AutoEnroll && c.Status == "Published" && c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId) && c.TargetEmployees.Any(te => te.EmployeeId == e.Id && te.DeletedAt == null) && !db.CourseEnrollments.Any(en => en.CourseId == c.Id && en.EmployeeId == e.Id && en.DeletedAt == null)))
                    )
                    .Select(e => e.Id)
                    .Distinct()
                    .ToListAsync(ct);

                if (employeesToProcess.Count == 0) continue;

                // Process employees in batches
                foreach (var batch in employeesToProcess.Chunk(BatchSize))
                {
                    if (ct.IsCancellationRequested) break;

                    foreach (var empId in batch)
                    {
                        try
                        {
                            var count = await courseAccess.AutoEnrollEmployeeAsync(empId, companyId, ct);
                            totalEnrolled += count;
                        }
                        catch (Exception ex)
                        {
                            logger.LogWarning(ex, "Failed to reconcile auto-enrollments for employee {EmployeeId} in company {CompanyId}", empId, companyId);
                        }
                    }
                }
            }

            return totalEnrolled;
        }
        finally
        {
            _reconcileLock.Release();
        }
    }
}

public sealed class CourseAutoEnrollReconciliationWorker(
    IServiceScopeFactory scopes,
    ILogger<CourseAutoEnrollReconciliationWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var reconciler = scope.ServiceProvider.GetRequiredService<ICourseAutoEnrollReconcileService>();
                var enrolled = await reconciler.ReconcileAsync(ct);
                if (enrolled > 0)
                {
                    log.LogInformation("Daily course auto-enroll reconcile completed: {Count} enrollments created.", enrolled);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Course auto-enrollment reconcile worker encountered an error; will retry at next scheduled time.");
            }

            try
            {
                // Run at stable daily time: 02:00 AM UTC
                var now = DateTimeOffset.UtcNow;
                var nextRun = now.Date.AddDays(1).AddHours(2);
                if (now < now.Date.AddHours(2))
                {
                    nextRun = now.Date.AddHours(2);
                }
                var delay = nextRun - now;
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
