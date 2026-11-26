using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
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
            // 1. Identify all published auto-enroll courses (company auto-enroll or shared REQUIRED)
            var autoCourses = await db.Courses
                .AsNoTracking()
                .AsSplitQuery()
                .Include(c => c.Versions)
                .Include(c => c.TargetDepartments)
                .Include(c => c.TargetEmployees)
                .Include(c => c.AudienceCompanies)
                .Include(c => c.AudienceDepartments)
                .Where(c => c.DeletedAt == null && c.Status == "Published"
                    && (c.AutoEnroll || (c.CompanyId == null && c.EnrolmentMode == "REQUIRED"))
                    && c.TargetAudienceType != "ASSIGNED_ONLY")
                .ToListAsync(ct);

            if (autoCourses.Count == 0) return 0;

            // 2. Process companies in batches
            var companies = await db.Companies
                .AsNoTracking()
                .Where(c => c.DeletedAt == null && c.IsActive)
                .Select(c => new { c.Id, c.Timezone })
                .ToListAsync(ct);

            var totalEnrolled = 0;

            foreach (var company in companies)
            {
                if (ct.IsCancellationRequested) break;
                var companyId = company.Id;
                var zone = CompanyTimeService.Resolve(company.Timezone);
                var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);

                var applicableCourses = autoCourses
                    .Where(c => c.CompanyId == companyId || (c.CompanyId == null && (
                        string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase) ||
                        c.AudienceCompanies.Any(ac => ac.CompanyId == companyId && ac.DeletedAt == null)
                    )))
                    .Where(c =>
                    {
                        var pubVer = c.Versions
                            .Where(v => v.Status == "Published" && v.DeletedAt == null)
                            .OrderByDescending(v => v.VersionNo)
                            .FirstOrDefault();
                        if (pubVer is null) return true;
                        var state = CourseVersionService.ResolveAvailabilityState(pubVer, today);
                        return state == CourseAvailabilityState.Active;
                    })
                    .ToList();

                if (applicableCourses.Count == 0) continue;

                var appCourseIds = applicableCourses.Select(c => c.Id).ToList();
                var employeesToProcess = await db.Employees
                    .AsNoTracking()
                    .Where(e => e.CompanyId == companyId && e.IsActive && e.DeletedAt == null)
                    .Where(e => db.Courses.Any(c => appCourseIds.Contains(c.Id) && !db.CourseEnrollments.Any(en => en.CourseId == c.Id && en.EmployeeId == e.Id && (en.DeletedAt == null || en.RemovedByHr))))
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
    ILogger<CourseAutoEnrollReconciliationWorker> log,
    IConfiguration? configuration = null) : BackgroundService
{
    public const string DefaultScheduledTimeUtc = "18:00"; // 18:00 UTC == 02:00 Malaysia time (UTC+8)

    public static (TimeOnly ScheduledTime, bool RunOnStartup) ResolveScheduleOptions(
        IConfiguration? configuration,
        HrmsDbContext? db = null)
    {
        var runOnStartup = false;
        var timeStr = DefaultScheduledTimeUtc;

        if (db != null)
        {
            try
            {
                var timeSetting = db.SystemSettings
                    .AsNoTracking()
                    .FirstOrDefault(s => s.SettingKey == "learning.auto_enroll.reconcile_time_utc" && s.IsActive && s.DeletedAt == null);
                if (timeSetting != null && !string.IsNullOrWhiteSpace(timeSetting.ValueJson))
                {
                    var val = ExtractStringSetting(timeSetting.ValueJson);
                    if (!string.IsNullOrWhiteSpace(val)) timeStr = val;
                }

                var startupSetting = db.SystemSettings
                    .AsNoTracking()
                    .FirstOrDefault(s => s.SettingKey == "learning.auto_enroll.run_on_startup" && s.IsActive && s.DeletedAt == null);
                if (startupSetting != null && !string.IsNullOrWhiteSpace(startupSetting.ValueJson))
                {
                    runOnStartup = ExtractBoolSetting(startupSetting.ValueJson);
                }
            }
            catch
            {
                // Fall back to configuration
            }
        }

        if (configuration != null)
        {
            var configTime = configuration["Learning:AutoEnrollReconcile:TimeUtc"]
                ?? configuration["Learning:AutoEnrollReconcileTimeUtc"];
            if (!string.IsNullOrWhiteSpace(configTime))
            {
                timeStr = configTime;
            }

            var configStartup = configuration["Learning:AutoEnrollReconcile:RunOnStartup"]
                ?? configuration["Learning:AutoEnrollReconcileRunOnStartup"];
            if (bool.TryParse(configStartup, out var parsedStartup))
            {
                runOnStartup = parsedStartup;
            }
        }

        if (!TimeOnly.TryParse(timeStr, out var scheduledTime))
        {
            scheduledTime = new TimeOnly(18, 0);
        }

        return (scheduledTime, runOnStartup);
    }

    public static TimeSpan CalculateDelayUntilNextRun(DateTimeOffset now, TimeOnly scheduledTime)
    {
        var todayTarget = new DateTimeOffset(now.Year, now.Month, now.Day, scheduledTime.Hour, scheduledTime.Minute, 0, TimeSpan.Zero);
        var nextRun = now < todayTarget ? todayTarget : todayTarget.AddDays(1);
        return nextRun - now;
    }

    private static string? ExtractStringSetting(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.String)
                return doc.RootElement.GetString();
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("value", out var v)) return v.GetString();
                if (doc.RootElement.TryGetProperty("time", out var t)) return t.GetString();
            }
        }
        catch
        {
            return json.Trim('"', ' ', '\'');
        }
        return json.Trim('"', ' ', '\'');
    }

    private static bool ExtractBoolSetting(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False)
                return doc.RootElement.GetBoolean();
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("value", out var v)) return v.GetBoolean();
                if (doc.RootElement.TryGetProperty("runOnStartup", out var r)) return r.GetBoolean();
            }
        }
        catch
        {
            if (bool.TryParse(json.Trim('"', ' ', '\''), out var b)) return b;
        }
        return false;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();

        TimeOnly scheduledTime;
        bool runOnStartup;
        using (var initialScope = scopes.CreateScope())
        {
            var db = initialScope.ServiceProvider.GetService<HrmsDbContext>();
            (scheduledTime, runOnStartup) = ResolveScheduleOptions(configuration, db);
        }

        if (runOnStartup)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var reconciler = scope.ServiceProvider.GetRequiredService<ICourseAutoEnrollReconcileService>();
                var enrolled = await reconciler.ReconcileAsync(ct);
                if (enrolled > 0)
                {
                    log.LogInformation("Startup course auto-enroll reconcile completed: {Count} enrollments created.", enrolled);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Startup course auto-enroll reconcile encountered an error.");
            }
        }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                using (var checkScope = scopes.CreateScope())
                {
                    var db = checkScope.ServiceProvider.GetService<HrmsDbContext>();
                    (scheduledTime, _) = ResolveScheduleOptions(configuration, db);
                }

                var delay = CalculateDelayUntilNextRun(DateTimeOffset.UtcNow, scheduledTime);
                log.LogInformation("Course auto-enrollment reconcile worker scheduled for {ScheduledTime} UTC (delay {Delay}).", scheduledTime, delay);
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }

            try
            {
                using var scope = scopes.CreateScope();
                var reconciler = scope.ServiceProvider.GetRequiredService<ICourseAutoEnrollReconcileService>();
                var enrolled = await reconciler.ReconcileAsync(ct);
                if (enrolled > 0)
                {
                    log.LogInformation("Scheduled course auto-enroll reconcile completed: {Count} enrollments created.", enrolled);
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
        }
    }
}
