using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class NotificationInbox(
    HrmsDbContext db,
    NotificationAccess access,
    INavigationPermissionService navigation
)
{
    public static readonly string[] Categories =
    [
        "recruitment",
        "leave",
        "payroll",
        "assets",
        "onboarding",
    ];

    public sealed record Item(
        long Id,
        string Title,
        string Summary,
        string Category,
        string Kind,
        string Company,
        DateTimeOffset CreatedAt,
        bool Read,
        bool ActionRequired,
        bool Resolved,
        string Url
    );

    public sealed record Inbox(
        int UnreadCount,
        int Total,
        int Page,
        int Pages,
        IReadOnlyList<Item> Items
    );

    public static (long User, long Company) Owner(ClaimsPrincipal principal) =>
        principal.Identity?.IsAuthenticated == true
        && long.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var user)
        && principal.GetCompanyId() is long company
            ? (user, company)
            : throw new UnauthorizedAccessException();

    public async Task<Inbox> ListAsync(
        ClaimsPrincipal principal,
        string role,
        string? category,
        string? kind,
        string? read,
        bool actions,
        int page,
        int size,
        CancellationToken ct
    )
    {
        var owner = Owner(principal);
        if (await access.PrincipalAsync(owner.User, owner.Company, ct) == null)
            throw new UnauthorizedAccessException();
        var preferences = await db
            .NotificationPreferences.AsNoTracking()
            .Where(x => x.UserId == owner.User && x.CompanyId == owner.Company)
            .ToDictionaryAsync(x => x.Category, ct);
        var query = db
            .NotificationRecipients.AsNoTracking()
            .Where(x => x.UserId == owner.User && x.CompanyId == owner.Company);
        if (!string.IsNullOrEmpty(category))
            query = query.Where(x => x.Category == category);
        if (!string.IsNullOrEmpty(kind))
            query = query.Where(x => x.Kind == kind);
        if (read == "unread")
            query = query.Where(x => x.ReadAt == null);
        else if (read == "read")
            query = query.Where(x => x.ReadAt != null);
        if (actions)
            query = query.Where(x => x.RequiresAction && x.ResolvedAt == null);
        var rows = await query
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .ToListAsync(ct);
        var company = await db
            .Companies.Where(x => x.Id == owner.Company)
            .Select(x => x.CompanyName)
            .SingleAsync(ct);
        var visible = new List<Item>();
        foreach (var r in rows)
        {
            if (
                !r.RequiresAction
                && preferences.GetValueOrDefault(r.Category)?.InAppEnabled == false
            )
                continue;
            if (!await access.CanViewAsync(r, ct))
                continue;
            var open = await access.IsOpenAsync(r, ct);
            visible.Add(
                new Item(
                    r.Id,
                    r.Title,
                    r.Summary,
                    r.Category,
                    r.Kind,
                    company,
                    r.CreatedAt,
                    r.ReadAt != null,
                    open,
                    r.RequiresAction && !open,
                    "/Dashboard/"
                        + Uri.EscapeDataString(role)
                        + "/notifications?handler=Open&id="
                        + r.Id
                )
            );
        }
        var unread =
            string.IsNullOrEmpty(category)
            && string.IsNullOrEmpty(kind)
            && read != "read"
            && !actions
                ? visible.Count(x => !x.Read)
                : await CountAsync(principal, ct);
        var filtered = visible
            .Where(x =>
                (string.IsNullOrEmpty(category) || x.Category == category)
                && (string.IsNullOrEmpty(kind) || x.Kind == kind)
                && (
                    read == "unread" ? !x.Read
                    : read == "read" ? x.Read
                    : true
                )
                && (!actions || x.ActionRequired)
            )
            .ToList();
        size = Math.Clamp(size, 1, 50);
        var pages = Math.Max(1, (filtered.Count + size - 1) / size);
        page = Math.Clamp(page, 1, pages);
        return new Inbox(
            unread,
            filtered.Count,
            page,
            pages,
            filtered.Skip((page - 1) * size).Take(size).ToList()
        );
    }

    public async Task<int> CountAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        var owner = Owner(principal);
        if (await access.PrincipalAsync(owner.User, owner.Company, ct) == null)
            throw new UnauthorizedAccessException();
        var preferences = await db
            .NotificationPreferences.AsNoTracking()
            .Where(x => x.UserId == owner.User && x.CompanyId == owner.Company)
            .ToDictionaryAsync(x => x.Category, ct);
        var rows = await db
            .NotificationRecipients.AsNoTracking()
            .Where(x => x.UserId == owner.User && x.CompanyId == owner.Company && x.ReadAt == null)
            .ToListAsync(ct);
        var count = 0;
        foreach (var row in rows)
            if (
                (
                    row.RequiresAction
                    || preferences.GetValueOrDefault(row.Category)?.InAppEnabled != false
                ) && await access.CanViewAsync(row, ct)
            )
                count++;
        return count;
    }

    public async Task<bool> SetReadAsync(
        ClaimsPrincipal principal,
        long? id,
        bool read,
        CancellationToken ct
    )
    {
        var owner = Owner(principal);
        var query = db
            .NotificationRecipients.AsNoTracking()
            .Where(x => x.UserId == owner.User && x.CompanyId == owner.Company);
        if (id.HasValue)
            query = query.Where(x => x.Id == id);
        var rows = await query.ToListAsync(ct);
        var ids = new List<long>();
        foreach (var row in rows)
            if (await access.CanViewAsync(row, ct))
                ids.Add(row.Id);
        if (id.HasValue && ids.Count == 0)
            return false;
        foreach (var batch in ids.Chunk(500))
            await db
                .NotificationRecipients.Where(x =>
                    x.UserId == owner.User && x.CompanyId == owner.Company && batch.Contains(x.Id)
                )
                .ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(
                            x => x.ReadAt,
                            read ? DateTimeOffset.UtcNow : (DateTimeOffset?)null
                        ),
                    ct
                );
        return true;
    }

    public async Task<string?> OpenAsync(
        ClaimsPrincipal principal,
        string role,
        long id,
        CancellationToken ct
    )
    {
        var owner = Owner(principal);
        var row = await db
            .NotificationRecipients.AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == id && x.UserId == owner.User && x.CompanyId == owner.Company,
                ct
            );
        return row != null && await access.CanViewAsync(row, ct)
            ? await access.RecordUrlAsync(row, role, ct)
            : null;
    }

    public async Task SavePreferenceAsync(
        ClaimsPrincipal principal,
        string category,
        bool inApp,
        bool email,
        bool reminders,
        CancellationToken ct
    )
    {
        var owner = Owner(principal);
        if (
            !Categories.Contains(category)
            || await access.PrincipalAsync(owner.User, owner.Company, ct) == null
        )
            throw new UnauthorizedAccessException();
        await db
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.Serializable,
                    ct
                );
                var row = await db.NotificationPreferences.SingleOrDefaultAsync(
                    x =>
                        x.UserId == owner.User
                        && x.CompanyId == owner.Company
                        && x.Category == category,
                    ct
                );
                if (row == null)
                {
                    row = new NotificationPreference
                    {
                        UserId = owner.User,
                        CompanyId = owner.Company,
                        Category = category,
                    };
                    db.NotificationPreferences.Add(row);
                }
                row.InAppEnabled = inApp;
                row.EmailEnabled = email;
                row.RemindersEnabled = reminders;
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            });
    }

    public async Task<object> DeliveryStatusAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        var owner = Owner(principal);
        var ownIds = db
            .NotificationRecipients.Where(x =>
                x.UserId == owner.User && x.CompanyId == owner.Company
            )
            .Select(x => x.Id);
        var counts = await db
            .NotificationDeliveries.Where(x =>
                ownIds.Contains(x.RecipientId) && x.Channel != "PUSH"
            )
            .GroupBy(x => new { x.Status, x.ErrorCode })
            .Select(g => new
            {
                g.Key.Status,
                g.Key.ErrorCode,
                Count = g.Count(),
            })
            .ToListAsync(ct);
        var isSystem = await navigation.IsSystemAccountAsync(principal, ct);
        var failures = isSystem
            ? await db.NotificationEvents.CountAsync(x => x.Status == "FAILED", ct)
            : 0;
        var unrouted = isSystem
            ? await db.NotificationEvents.CountAsync(x => x.Status == "NO_RECIPIENT", ct)
            : 0;
        return new
        {
            deliveries = counts,
            routingFailures = failures,
            unroutedEvents = unrouted,
            isSystem,
        };
    }
}
