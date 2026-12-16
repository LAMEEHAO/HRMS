using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed class NotificationWorker(
    IServiceScopeFactory scopes,
    IOptions<NotificationOptions> options,
    ILogger<NotificationWorker> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        if (!options.Value.Enabled)
            return;
        long actionCursor = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                actionCursor = await scope
                    .ServiceProvider.GetRequiredService<NotificationProcessor>()
                    .ProcessAsync(stoppingToken, deliverEmail: false, actionCursor: actionCursor);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
                logger.LogWarning(
                    "Notification processing is unavailable; pending events will retry. Check notification schema/configuration."
                );
            }
            await Task.Delay(
                TimeSpan.FromSeconds(Math.Clamp(options.Value.PollSeconds, 1, 60)),
                stoppingToken
            );
        }
    }
}

// Provider timeouts must not block event capture, inbox resolution or real-time push.
public sealed class NotificationEmailWorker(
    IServiceScopeFactory scopes,
    IOptions<NotificationOptions> options,
    ILogger<NotificationEmailWorker> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        if (!options.Value.Enabled)
            return;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope
                    .ServiceProvider.GetRequiredService<NotificationProcessor>()
                    .DeliverEmailsAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
                logger.LogWarning(
                    "Notification email delivery is unavailable; pending deliveries will retry."
                );
            }
            await Task.Delay(
                TimeSpan.FromSeconds(Math.Clamp(options.Value.PollSeconds, 1, 60)),
                ct
            );
        }
    }
}

public sealed class NotificationProcessor(
    HrmsDbContext db,
    NotificationRouter router,
    NotificationAccess access,
    IHubContext<NotificationHub> hub,
    IHrmsEmailSender sender,
    IOptions<NotificationOptions> options,EmailTemplateRenderer? templates=null
)
{
    private const int MaxAttempts = 6;

    private const int ActionBatchSize = 100;

    public async Task<long> ProcessAsync(CancellationToken ct, bool deliverEmail = true, long actionCursor = 0)
    {
        var now = DateTimeOffset.UtcNow;
        await db
            .NotificationEvents.Where(x =>
                x.Status == "PROCESSING" && x.LeaseUntil < now && x.Attempts >= MaxAttempts
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.Status, "FAILED")
                        .SetProperty(x => x.ErrorCode, "LEASE_EXPIRED"),
                ct
            );
        var ids = await db
            .NotificationEvents.Where(x =>
                x.Attempts < MaxAttempts
                && x.NextAttemptAt <= now
                && (x.Status == "PENDING" || (x.Status == "PROCESSING" && x.LeaseUntil < now))
            )
            .OrderBy(x => x.Id)
            .Take(25)
            .Select(x => x.Id)
            .ToListAsync(ct);
        foreach (var id in ids)
        {
            now = DateTimeOffset.UtcNow;
            var lease = Guid.NewGuid();
            var claimed = await db
                .NotificationEvents.Where(x =>
                    x.Id == id
                    && x.Attempts < MaxAttempts
                    && x.NextAttemptAt <= now
                    && (x.Status == "PENDING" || (x.Status == "PROCESSING" && x.LeaseUntil < now))
                )
                .ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(x => x.Status, "PROCESSING")
                            .SetProperty(x => x.LeaseId, lease)
                            .SetProperty(x => x.LeaseUntil, now.AddMinutes(2))
                            .SetProperty(x => x.Attempts, x => x.Attempts + 1),
                    ct
                );
            if (claimed == 0)
                continue;
            try
            {
                await db
                    .Database.CreateExecutionStrategy()
                    .ExecuteAsync(async () =>
                    {
                        db.ChangeTracker.Clear();
                        access.Reset();
                        await using var tx = await db.Database.BeginTransactionAsync(ct);
                        var row = await db.NotificationEvents.SingleAsync(
                            x => x.Id == id && x.LeaseId == lease && x.Status == "PROCESSING",
                            ct
                        );
                        await router.RouteAsync(row, ct);
                        row.LeaseUntil = null;
                        row.LeaseId = null;
                        row.ErrorCode = null;
                        await db.SaveChangesAsync(ct);
                        await tx.CommitAsync(ct);
                    });
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                db.ChangeTracker.Clear();
                await db
                    .NotificationEvents.Where(x => x.Id == id && x.LeaseId == lease)
                    .ExecuteUpdateAsync(
                        s =>
                            s.SetProperty(
                                    x => x.Status,
                                    x => x.Attempts >= MaxAttempts ? "FAILED" : "PENDING"
                                )
                                .SetProperty(x => x.NextAttemptAt, now.AddMinutes(2))
                                .SetProperty(x => x.ErrorCode, "ROUTING_FAILED")
                                .SetProperty(x => x.LeaseId, (Guid?)null)
                                .SetProperty(x => x.LeaseUntil, (DateTimeOffset?)null),
                        ct
                    );
            }
        }
        db.ChangeTracker.Clear();
        var nextCursor = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var next = await ResolveAndRemindAsync(actionCursor, ct);
            await tx.CommitAsync(ct);
            return next;
        });
        await DeliverAsync(ct, deliverEmail ? null : true);
        return nextCursor;
    }

    public Task DeliverEmailsAsync(CancellationToken ct) => DeliverAsync(ct, false);

    private async Task<long> ResolveAndRemindAsync(long afterId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        // Reading does not resolve tasks: only committed workflow/assignment state does.
        access.Reset();
        var rows = await db
            .NotificationRecipients.Where(x => x.RequiresAction && x.ResolvedAt == null && x.Id > afterId)
            .OrderBy(x => x.Id)
            .Take(ActionBatchSize)
            .ToListAsync(ct);
        var preferences = new Dictionary<(long User, long Company, string Category), NotificationPreference?>();
        foreach (var row in rows)
        {
            if (!await access.IsOpenAsync(row, ct))
            {
                row.ResolvedAt = now;
                await hub
                    .Clients.Group(NotificationHub.Group(row.CompanyId, row.UserId))
                    .SendAsync("InboxChanged", ct);
                continue;
            }
            if (
                row.DueAt == null
                || row.DueAt > now
                || row.ReminderCount >= Math.Clamp(options.Value.MaxReminders, 0, 5)
                || (row.LastReminderAt ?? row.CreatedAt)
                    > now.AddHours(-Math.Clamp(options.Value.ReminderHours, 1, 168))
            )
                continue;
            var preferenceKey = (row.UserId, row.CompanyId, row.Category);
            if (!preferences.TryGetValue(preferenceKey, out var preference))
            {
                preferences[preferenceKey] = preference = await db.NotificationPreferences.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.UserId == row.UserId && x.CompanyId == row.CompanyId
                        && x.Category == row.Category, ct);
            }
            if (row.EntityType == nameof(AppraisalTask) || preference?.RemindersEnabled == false || !await access.CanViewAsync(row, ct))
                continue;
            // Compare-and-set reserves this reminder across instances. Tasks remain unread
            // independently of reminders; neither read state nor business state is changed.
            var count = row.ReminderCount;
            var reserved = await db
                .NotificationRecipients.Where(x =>
                    x.Id == row.Id && x.ReminderCount == count && x.ResolvedAt == null
                )
                .ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(x => x.ReminderCount, count + 1)
                            .SetProperty(x => x.LastReminderAt, now),
                    ct
                );
            if (reserved == 0)
                continue;
            await hub
                .Clients.Group(NotificationHub.Group(row.CompanyId, row.UserId))
                .SendAsync("InboxChanged", ct);
            // Reminder email has its own idempotent channel slot; bounded retry via outbox.
            // Existing recruitment decision reminder outbox remains the sole sender
            // for this audience; it now honors the same bounds and preferences.
            if (preference?.EmailEnabled != false && !row.State.StartsWith("decision:"))
            {
                var channel = "REMINDER" + (count + 1);
                if (
                    !await db.NotificationDeliveries.AnyAsync(
                        x => x.RecipientId == row.Id && x.Channel == channel,
                        ct
                    )
                )
                {
                    var templateKey = row.EntityType switch
                    {
                        nameof(Appraisal) => AppraisalEmail.Prefix + "REMINDER",
                        nameof(FeedbackAssignment) => AppraisalEmail.Prefix + "FEEDBACK_REMINDER",
                        _ => EmailTemplateCatalog.NotificationKey(row.Category, true),
                    };
                    var pin=templates==null?null:await templates.PinAsync(templateKey,row.CompanyId,ct,await EmailLanguage.ForUserAsync(db,row.UserId,ct));
                    db.NotificationDeliveries.Add(
                        new NotificationDelivery
                        {
                            RecipientId = row.Id,
                            Channel = channel,
                            EmailTemplateKey=templates == null && !templateKey.StartsWith(AppraisalEmail.Prefix, StringComparison.Ordinal) ? null : templateKey,
                            EmailTemplateVersionId=pin?.VersionId,
                            EmailTemplateDefaultSubject=pin?.DefaultSubject,
                            EmailTemplateDefaultBody=pin?.DefaultBody,
                            NextAttemptAt = now,
                        }
                    );
                }
            }
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        return rows.Count == ActionBatchSize ? rows[^1].Id : 0;
    }

    private async Task DeliverAsync(CancellationToken ct, bool? pushOnly)
    {
        var now = DateTimeOffset.UtcNow;
        await db
            .NotificationDeliveries.Where(x =>
                x.Status == "SENDING" && x.LeaseUntil < now && x.Attempts >= MaxAttempts
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(x => x.Status, "FAILED")
                        .SetProperty(x => x.ErrorCode, "LEASE_EXPIRED"),
                ct
            );
        var ids = await db
            .NotificationDeliveries.Where(x =>
                x.Attempts < MaxAttempts
                && x.NextAttemptAt <= now
                && (
                    pushOnly == null
                    || (pushOnly == true ? x.Channel == "PUSH" : x.Channel != "PUSH")
                )
                && (x.Status == "PENDING" || (x.Status == "SENDING" && x.LeaseUntil < now))
            )
            .OrderBy(x => x.Id)
            .Take(30)
            .Select(x => x.Id)
            .ToListAsync(ct);
        foreach (var id in ids)
        {
            now = DateTimeOffset.UtcNow;
            var lease = Guid.NewGuid();
            var claimed = await db
                .NotificationDeliveries.Where(x =>
                    x.Id == id
                    && x.Attempts < MaxAttempts
                    && x.NextAttemptAt <= now
                    && (x.Status == "PENDING" || (x.Status == "SENDING" && x.LeaseUntil < now))
                )
                .ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(x => x.Status, "SENDING")
                            .SetProperty(x => x.LeaseId, lease)
                            .SetProperty(x => x.LeaseUntil, now.AddMinutes(2))
                            .SetProperty(x => x.Attempts, x => x.Attempts + 1),
                    ct
                );
            if (claimed == 0)
                continue;
            db.ChangeTracker.Clear();
            access.Reset();
            var delivery = await db.NotificationDeliveries.SingleAsync(x => x.Id == id, ct);
            try
            {
                var recipient = await db
                    .NotificationRecipients.AsNoTracking()
                    .SingleAsync(x => x.Id == delivery.RecipientId, ct);
                var preference = await db
                    .NotificationPreferences.AsNoTracking()
                    .SingleOrDefaultAsync(
                        x =>
                            x.UserId == recipient.UserId
                            && x.CompanyId == recipient.CompanyId
                            && x.Category == recipient.Category,
                        ct
                    );
                var email = delivery.Channel != "PUSH";
                if (
                    !await access.CanViewAsync(recipient, ct)
                    || (recipient.RequiresAction && !await access.IsOpenAsync(recipient, ct))
                    || (email && preference?.EmailEnabled == false)
                    || (
                        delivery.Channel.StartsWith("REMINDER")
                        && preference?.RemindersEnabled == false
                    )
                )
                {
                    delivery.Status = "CANCELLED";
                }
                else if (!email)
                {
                    await hub
                        .Clients.Group(NotificationHub.Group(recipient.CompanyId, recipient.UserId))
                        .SendAsync("InboxChanged", ct);
                    delivery.Status = "DELIVERED";
                    delivery.DeliveredAt = now;
                }
                else if (!options.Value.EmailDeliveryEnabled)
                {
                    // Feature disabled, not falsely marked as sent. Can resume later.
                    delivery.Status = "PENDING";
                    delivery.NextAttemptAt = now.AddMinutes(5);
                    delivery.Attempts--;
                    delivery.ErrorCode = "EMAIL_DISABLED";
                }
                else
                {
                    if (
                        !Uri.TryCreate(
                            options.Value.PublicBaseUrl,
                            UriKind.Absolute,
                            out var origin
                        )
                        || origin.Scheme != "https"
                        || origin.IsLoopback
                        || !string.IsNullOrEmpty(origin.UserInfo)
                        || !string.IsNullOrEmpty(origin.Query)
                        || !string.IsNullOrEmpty(origin.Fragment)
                    )
                        throw new NotificationDeliveryException("PUBLIC_URL_REQUIRED");
                    var address = await db
                        .Users.Where(x =>
                            x.Id == recipient.UserId && x.IsActive && x.DeletedAt == null
                        )
                        .Select(x => x.Email)
                        .SingleAsync(ct);
                    // No per-record details in email. The signed-in centre rechecks permissions.
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(20));
                    if (
                        await db
                            .NotificationDeliveries.Where(x =>
                                x.Id == id && x.LeaseId == lease && x.Status == "SENDING"
                            )
                            .ExecuteUpdateAsync(
                                s =>
                                    s.SetProperty(
                                        x => x.LeaseUntil,
                                        DateTimeOffset.UtcNow.AddMinutes(2)
                                    ),
                                ct
                            ) == 0
                    )
                        continue;
                    var culture = await EmailLanguage.ForUserAsync(db, recipient.UserId, ct);
                    var appraisalEmail = delivery.EmailTemplateKey?.StartsWith(AppraisalEmail.Prefix, StringComparison.Ordinal) == true;
                    // Appraisal and feedback routes normalize this segment to the signed-in user's dashboard.
                    var path = appraisalEmail ? NotificationAccess.RecordUrl(recipient, "workspace") : null;
                    var link = origin.ToString().TrimEnd('/') + (path ?? "/Dashboard/notifications");
                    var outgoing = new EmailMessage(
                            address,
                            Loc.For(culture, "HRMS notification"),
                            Loc.ForFormat(
                                culture,
                                delivery.Channel.StartsWith("REMINDER")
                                    ? "You have an HRMS update requiring attention. Sign in to review your notifications: {0}"
                                    : "You have an HRMS update. Sign in to review your notifications: {0}",
                                link
                            ),
                            CompanyId: recipient.CompanyId
                        );
                    var variables = new Dictionary<string, string> { ["ActionLink"] = link };
                    if (appraisalEmail && recipient.DueAt is { } due)
                    {
                        var timezone = await db.Companies.Where(c => c.Id == recipient.CompanyId)
                            .Select(c => c.Timezone).SingleAsync(timeout.Token);
                        var date = TimeZoneInfo.ConvertTime(due, CompanyTimeService.Resolve(timezone));
                        variables["Deadline"] = $"Due {date:dd MMM yyyy}";
                    }
                    else if (appraisalEmail) variables["Deadline"] = string.Empty;
                    if(templates!=null && delivery.EmailTemplateKey is {} templateKey)
                    {
                        var rendered=await templates.RenderPinnedAsync(templateKey,delivery.EmailTemplateVersionId,variables,timeout.Token,recipient.CompanyId,delivery.EmailTemplateDefaultSubject,delivery.EmailTemplateDefaultBody,culture);
                        outgoing=outgoing with{Subject=rendered.Subject,Text=rendered.Text,Html=rendered.Html,InlineImages=rendered.Images};
                    }
                    else if (appraisalEmail)
                    {
                        var definition = EmailTemplateCatalog.Find(delivery.EmailTemplateKey!);
                        outgoing = outgoing with { Subject = definition.Subject, Text = EmailTemplateCatalog.Token.Replace(definition.Body, token => variables[token.Groups[1].Value]) };
                    }
                    await sender.SendAsync(outgoing,timeout.Token);
                    delivery.Status = "DELIVERED";
                    delivery.DeliveredAt = now;
                    delivery.ErrorCode = null;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                delivery.Status = delivery.Attempts >= MaxAttempts ? "FAILED" : "PENDING";
                delivery.NextAttemptAt = now.AddSeconds(
                    Math.Min(1800, 15 * Math.Pow(2, delivery.Attempts))
                );
                delivery.ErrorCode = ex is NotificationDeliveryException d
                    ? d.Code
                    : "DELIVERY_FAILED";
            }
            delivery.LeaseId = null;
            delivery.LeaseUntil = null;
            // Ownership CAS protects finalization if a lease expired during provider work.
            await db
                .NotificationDeliveries.Where(x => x.Id == id && x.LeaseId == lease)
                .ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(x => x.Status, delivery.Status)
                            .SetProperty(x => x.DeliveredAt, delivery.DeliveredAt)
                            .SetProperty(x => x.ErrorCode, delivery.ErrorCode)
                            .SetProperty(x => x.Attempts, delivery.Attempts)
                            .SetProperty(x => x.NextAttemptAt, delivery.NextAttemptAt)
                            .SetProperty(x => x.LeaseId, (Guid?)null)
                            .SetProperty(x => x.LeaseUntil, (DateTimeOffset?)null),
                    ct
                );
        }
        db.ChangeTracker.Clear();
    }

    private sealed class NotificationDeliveryException(string code) : Exception
    {
        public string Code => code;
    }
}
