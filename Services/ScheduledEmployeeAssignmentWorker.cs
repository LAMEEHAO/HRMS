using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class ScheduledEmployeeAssignmentWorker(IServiceScopeFactory scopes,
    ILogger<ScheduledEmployeeAssignmentWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
                var time = scope.ServiceProvider.GetRequiredService<ICompanyTimeService>();
                var lifecycle = scope.ServiceProvider.GetRequiredService<EmployeeLifecycleService>();
                // A company's local date can be one calendar day ahead of UTC.
                var latestPossibleDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
                var candidates = await db.ScheduledEmployeeAssignments.AsNoTracking()
                    .Where(s => s.CompletedAt == null && s.EffectiveDate <= latestPossibleDate &&
                        db.Companies.Any(c => c.Id == s.CompanyId && c.IsActive && c.DeletedAt == null))
                    .OrderBy(s => s.EffectiveDate).ThenBy(s => s.Id).ToListAsync(stoppingToken);
                foreach (var entry in candidates)
                {
                    if (entry.EffectiveDate > await time.GetTodayForCompanyAsync(entry.CompanyId, stoppingToken))
                        continue;

                    try
                    {
                        await lifecycle.ApplyScheduledAssignmentAsync(entry, stoppingToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogError(ex, "Scheduled assignment {AssignmentId} will retry.", entry.Id);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Unable to check scheduled employee assignments.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
