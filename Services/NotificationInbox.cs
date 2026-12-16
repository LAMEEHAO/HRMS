using System.Runtime.CompilerServices;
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
        "communications",
        "recruitment",
        "leave",
        "payroll",
        "assets",
        "appraisal",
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
        var company = await db.Companies.Where(x => x.Id == owner.Company)
            .Select(x => x.CompanyName).SingleAsync(ct);
        var countUnreadWithPage = string.IsNullOrEmpty(category) && string.IsNullOrEmpty(kind)
            && read != "read" && !actions;
        size = Math.Clamp(size, 1, 50);
        page = Math.Clamp(page, 1, int.MaxValue / size);
        var skip = (page - 1) * size;
        var selected = new List<NotificationRecipient>(size);
        var tail = new Queue<NotificationRecipient>(size);
        var total = 0;
        var unread = 0;

        await foreach (var row in VisibleRowsAsync(query, owner, preferences, ct))
        {
            // SQL collations may match different casing from the inbox's category and type filters.
            if ((!string.IsNullOrEmpty(category) && row.Category != category)
                || (!string.IsNullOrEmpty(kind) && row.Kind != kind)
                || (actions && !await access.IsOpenAsync(row, ct)))
                continue;

            if (total >= skip && selected.Count < size)
                selected.Add(row);
            if (tail.Count == size)
                tail.Dequeue();
            tail.Enqueue(row);
            total++;
            if (countUnreadWithPage && row.ReadAt == null)
                unread++;
        }

        if (!countUnreadWithPage)
            unread = await CountAsync(principal, ct);

        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)size));
        if (page > pages)
        {
            page = pages;
            selected = tail.TakeLast(total - (page - 1) * size).ToList();
        }

        var items = new List<Item>(size);
        foreach (var row in selected)
        {
            var open = actions || await access.IsOpenAsync(row, ct);
            items.Add(new Item(row.Id, row.Title, row.Summary, row.Category, row.Kind,
                company, row.CreatedAt, row.ReadAt != null, open, row.RequiresAction && !open,
                "/Dashboard/" + Uri.EscapeDataString(role) + "/notifications?handler=Open&id=" + row.Id));
        }

        return new Inbox(unread, total, page, pages, items);
    }

    private async IAsyncEnumerable<NotificationRecipient> VisibleRowsAsync(
        IQueryable<NotificationRecipient> query, (long User, long Company) owner,
        IReadOnlyDictionary<string, NotificationPreference> preferences,
        [EnumeratorCancellation] CancellationToken ct)
    {
        const int batchSize = 128;
        NotificationRecipient? cursor = null;
        try
        {
            while (true)
            {
                var batchQuery = query;
                if (cursor is { } after)
                    batchQuery = batchQuery.Where(row => row.CreatedAt < after.CreatedAt
                        || (row.CreatedAt == after.CreatedAt && row.Id < after.Id));
                var rows = await batchQuery.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id)
                    .Take(batchSize).ToListAsync(ct);
                if (rows.Count == 0) break;

                var candidates = rows.Where(row => row.RequiresAction ||
                    preferences.GetValueOrDefault(row.Category)?.InAppEnabled != false).ToList();
                await access.PrimeInboxEntitiesAsync(owner.User, owner.Company, candidates, ct);
                foreach (var row in candidates)
                    if (await access.CanViewAsync(row, ct))
                        yield return row;

                if (rows.Count < batchSize) break;
                cursor = rows[^1];
            }
        }
        finally
        {
            access.ClearInboxEntities();
        }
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
        var query = db.NotificationRecipients.AsNoTracking()
            .Where(x => x.UserId == owner.User && x.CompanyId == owner.Company && x.ReadAt == null);
        var count = 0;
        await foreach (var row in VisibleRowsAsync(query, owner, preferences, ct))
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
