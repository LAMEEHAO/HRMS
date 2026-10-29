using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>Remove expired staging payloads even if the uploader never returns. History remains.</summary>
public sealed class EmployeeImportRetentionWorker(IServiceScopeFactory scopes, ILogger<EmployeeImportRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
                // Safe during rolling code deployment before the additive migration is applied.
                await db.Database.ExecuteSqlRawAsync("IF OBJECT_ID('dbo.employee_import_batches','U') IS NOT NULL UPDATE dbo.employee_import_batches SET protected_payload=NULL,status=N'Expired' WHERE status=N'Preview' AND expires_at<=@now;",
                    new object[] { new Microsoft.Data.SqlClient.SqlParameter("@now", DateTimeOffset.UtcNow) }, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { logger.LogWarning("Expired employee-import previews could not be cleared; cleanup will retry."); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
