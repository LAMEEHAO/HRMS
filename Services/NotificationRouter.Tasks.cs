using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class NotificationRouter
{
    private async Task AppraisalTaskAsync(NotificationEvent notification, CancellationToken ct)
    {
        var task = await db.Set<AppraisalTask>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == notification.EntityId, ct);
        if (task?.AssignerId is not long assigner || task.Status == "CANCELLED") return;
        var reminder = notification.State is "soon" or "overdue";
        var reviewer = notification.State == "submit";
        if (reviewer && task.Status != "SUBMITTED") return;
        var action = notification.State is "assigned" or "soon" or "overdue" or "submit" or "return" or "reopen";
        if (action && !reviewer && !AppraisalTaskService.IsOpen(task.Status)) return;
        var target = reviewer ? assigner : task.EmployeeId;
        var module = reviewer ? AppraisalTaskService.TeamSlug : AppraisalTaskService.PersonalSlug;
        var users = await db.Users.Where(x => x.EmployeeId == target && x.IsActive && x.DeletedAt == null && x.LockedAt == null)
            .Select(x => x.Id).ToListAsync(ct);
        var title = notification.State switch
        {
            "assigned" => "Task assigned", "soon" => "Task due within 24 hours", "overdue" => "Task overdue",
            "submit" => "Task ready for review", "approve" => "Task approved",
            "return" or "reopen" => "Task returned for rework", _ => "Task updated"
        };
        foreach (var user in users)
        {
            if (reminder && await db.NotificationPreferences.AnyAsync(x => x.UserId == user
                && x.CompanyId == task.CompanyId && x.Category == "appraisal" && !x.RemindersEnabled, ct)) continue;
            var recipient = new NotificationRecipient { UserId = user, CompanyId = task.CompanyId, EntityType = nameof(AppraisalTask),
                EntityId = task.Id, ModuleSlug = module, State = notification.State, RequiresAction = action };
            if (await access.CanViewAsync(recipient, ct))
                await Add(notification, user, task.CompanyId, "appraisal", title, "Open the task calendar for details.", module,
                    nameof(AppraisalTask), task.Id, notification.State, action, null, false, ct);
        }
    }
}

public static class AppraisalTaskReminders
{
    public static DateTimeOffset Deadline(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone));
    }

    public static async Task QueueAsync(HrmsDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        if (!await AppraisalTaskService.ReadyAsync(db, ct)) return;
        var approximateDay = DateOnly.FromDateTime(now.UtcDateTime);
        var future = approximateDay.AddDays(2);
        var candidates = await (from task in db.Set<AppraisalTask>()
                                join company in db.Companies on task.CompanyId equals company.Id
                                join cycle in db.Set<AppraisalCycle>() on task.CycleId equals cycle.Id
                                where task.AssignerId != null && task.DueDate <= future
                                    && (task.Status == "TODO" || task.Status == "IN_PROGRESS" || task.Status == "RETURNED")
                                    && cycle.CompanyId == company.Id && cycle.DeletedAt == null && cycle.WorkflowState == "OPEN"
                                    && (!task.OverdueSent || !task.DueSoonSent)
                                orderby task.DueDate, task.Id
                                select new { Task = task, company.Timezone }).Take(250).ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            var task = candidate.Task;
            var due = Deadline(task.DueDate, CompanyTimeService.Resolve(candidate.Timezone));
            if (due <= now && !task.OverdueSent)
            {
                AppraisalTaskService.Queue(db, task, "overdue", now);
                task.OverdueSent = task.DueSoonSent = true;
            }
            else if (due > now && due <= now.AddHours(24) && !task.DueSoonSent)
            {
                AppraisalTaskService.Queue(db, task, "soon", now);
                task.DueSoonSent = true;
            }
        }
        if (!db.ChangeTracker.HasChanges()) return;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); }
    }
}

public sealed class AppraisalTaskReminderWorker(IServiceScopeFactory scopes,
    Microsoft.Extensions.Options.IOptions<HrmsLogin.Options.NotificationOptions> options,
    IConfiguration config, ILogger<AppraisalTaskReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled || !config.GetValue<bool>("KpiAppraisal:Enabled")) return;
        using var clock = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await clock.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
                await AppraisalTaskReminders.QueueAsync(db, DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Appraisal task reminders will retry.");
            }
        }
    }
}
