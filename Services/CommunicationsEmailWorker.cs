using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

public sealed class CommunicationsEmailWorker(IServiceScopeFactory scopeFactory,
    IOptions<NotificationOptions> options, ILogger<CommunicationsEmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (!options.Value.EmailDeliveryEnabled) continue;
            try { await ProcessAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Communications delivery polling failed"); }
        }
    }

    private async Task ProcessAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
        if (!await db.Modules.AnyAsync(m => m.ModuleCode == "ANNOUNCEMENTS" && m.IsActive && m.DeletedAt == null, ct)) return;
        var sender = scope.ServiceProvider.GetRequiredService<IHrmsEmailSender>();
        var deliveries = db.Set<CommunicationDelivery>();
        var stale = DateTimeOffset.UtcNow.AddHours(-1);
        // An interrupted SMTP attempt may have reached the recipient. Do not send it again automatically.
        await deliveries.Where(d => d.State == "Sending" && d.AttemptedAt < stale)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.State, "Unconfirmed"), ct);
        var readyAt = DateTimeOffset.UtcNow;
        var batch = await deliveries.AsNoTracking().Where(delivery => delivery.State == "Queued" &&
                db.Set<CommunicationItem>().Any(item => item.Id == delivery.ItemId &&
                    (item.Phase != "Published" || item.StartsAt <= readyAt)))
            .OrderBy(delivery => delivery.Id).Take(40).ToListAsync(ct);

        foreach (var delivery in batch)
        {
            var now = DateTimeOffset.UtcNow;
            var claim = deliveries.Where(d => d.Id == delivery.Id && d.State == "Queued");
            if (await claim.ExecuteUpdateAsync(s => s.SetProperty(d => d.State, "Sending")
                .SetProperty(d => d.AttemptedAt, now), ct) == 0) continue;

            var item = await db.Set<CommunicationItem>().AsNoTracking().SingleOrDefaultAsync(i => i.Id == delivery.ItemId &&
                i.Audience.Any(a => a.CompanyId == delivery.CompanyId), ct);
            var eligible = await (from user in db.Users
                join employee in db.Employees on user.EmployeeId equals employee.Id
                where user.Id == delivery.UserId && user.IsActive && user.DeletedAt == null && user.Email == delivery.Address
                    && employee.CompanyId == delivery.CompanyId && employee.IsActive && employee.DeletedAt == null
                    && db.Companies.Any(c => c.Id == delivery.CompanyId && c.IsActive && c.DeletedAt == null)
                select user.Id).AnyAsync(ct);
            var state = "Skipped";
            if (eligible && item != null && CommunicationsService.Status(item, now) == "Active")
            {
                try
                {
                    await sender.SendAsync(CommunicationsService.Email(item, delivery.Address, delivery.CompanyId, delivery.Link), ct);
                    state = "Sent";
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning("Announcement delivery {DeliveryId} failed ({ErrorType})", delivery.Id, ex.GetType().Name);
                    state = "Failed";
                }
            }
            await deliveries.Where(d => d.Id == delivery.Id && d.State == "Sending")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.State, state), ct);
        }
    }
}
