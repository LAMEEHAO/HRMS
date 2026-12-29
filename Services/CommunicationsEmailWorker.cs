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
        var communications = scope.ServiceProvider.GetRequiredService<CommunicationsService>();
        var readyAt = DateTimeOffset.UtcNow;

        // Ensure any newly-live scheduled announcements push real-time in-app notifications to their audience.
        var activeAnnouncements = await db.Set<CommunicationItem>().AsNoTracking()
            .Where(item => item.Kind == CommunicationsService.Announcements && item.Phase == "Published" &&
                item.StartsAt <= readyAt && (item.EndsAt == null || item.EndsAt > readyAt) &&
                !db.NotificationRecipients.Any(r =>
                    r.EntityType == nameof(CommunicationItem) &&
                    r.CompanyId == item.CompanyId &&
                    r.State == item.Id.ToString()))
            .OrderByDescending(item => item.StartsAt)
            .Take(20)
            .ToListAsync(ct);
        foreach (var live in activeAnnouncements)
            await communications.NotifyAudienceAsync(live, ct);

        if (!options.Value.EmailDeliveryEnabled) return;

        var sender = scope.ServiceProvider.GetRequiredService<IHrmsEmailSender>();
        var deliveries = db.Set<CommunicationDelivery>();
        var stale = DateTimeOffset.UtcNow.AddHours(-1);
        // An interrupted SMTP attempt may have reached the recipient. Do not send it again automatically.
        await deliveries.Where(d => d.State == "Sending" && d.AttemptedAt < stale)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.State, "Unconfirmed"), ct);
        var batch = await deliveries.AsNoTracking().Where(delivery => delivery.State == "Queued" &&
                db.Set<CommunicationItem>().Any(item => item.Id == delivery.ItemId &&
                    (item.Phase != "Published" || item.StartsAt <= readyAt)))
            .OrderBy(delivery => delivery.Id).Take(40).ToListAsync(ct);

        var itemCache = new Dictionary<(Guid ItemId, long CompanyId), CommunicationItem?>();
        var assetCache = new Dictionary<(Guid ItemId, long CompanyId), CommunicationsService.EmailAssets>();

        foreach (var delivery in batch)
        {
            var now = DateTimeOffset.UtcNow;
            var claim = deliveries.Where(d => d.Id == delivery.Id && d.State == "Queued");
            if (await claim.ExecuteUpdateAsync(s => s.SetProperty(d => d.State, "Sending")
                .SetProperty(d => d.AttemptedAt, now), ct) == 0) continue;

            var cacheKey = (delivery.ItemId, delivery.CompanyId);
            if (!itemCache.TryGetValue(cacheKey, out var item))
            {
                item = await db.Set<CommunicationItem>().AsNoTracking().SingleOrDefaultAsync(i => i.Id == delivery.ItemId &&
                    i.CompanyId == delivery.CompanyId &&
                    (i.Audience.Any(a => a.CompanyId == delivery.CompanyId) ||
                        i.IndividualRecipients.Any(r => r.CompanyId == delivery.CompanyId)), ct);
                itemCache[cacheKey] = item;
            }
            var eligible = await communications.AudienceAccounts(delivery.ItemId).AnyAsync(account =>
                account.Id == delivery.UserId && account.CompanyId == delivery.CompanyId && account.Email == delivery.Address, ct);
            var state = "Skipped";
            if (eligible && item != null && CommunicationsService.Status(item, now) == "Active")
            {
                try
                {
                    if (!assetCache.TryGetValue(cacheKey, out var assets))
                    {
                        assets = await communications.PrepareEmailAssetsAsync(item, delivery.CompanyId, ct);
                        assetCache[cacheKey] = assets;
                    }
                    var email = CommunicationsService.BuildEmail(item, delivery.Address, delivery.CompanyId, delivery.Link, assets);
                    await sender.SendAsync(email, ct);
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
