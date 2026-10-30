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
    public async Task<int> ReconcileAsync(CancellationToken ct = default)
    {
        // Find all active employees who may be eligible for published auto-enrol courses
        var activeEmployees = await db.Employees
            .AsNoTracking()
            .Where(e => e.IsActive && e.DeletedAt == null)
            .Select(e => new { e.Id, e.CompanyId })
            .ToListAsync(ct);

        var totalEnrolled = 0;
        foreach (var emp in activeEmployees)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                var count = await courseAccess.AutoEnrollEmployeeAsync(emp.Id, emp.CompanyId, ct);
                totalEnrolled += count;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to reconcile auto-enrollments for employee {EmployeeId}", emp.Id);
            }
        }

        return totalEnrolled;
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
                log.LogWarning(ex, "Course auto-enrollment reconcile worker encountered an error; will retry tomorrow.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromHours(24), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
