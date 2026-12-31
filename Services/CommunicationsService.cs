using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record CommunicationAccess(long CompanyId, long UserId, ModuleAccess Permission)
{
    public bool CanManage => Permission.CanCreate || Permission.CanEdit || Permission.CanApprove || Permission.CanDelete;
}
public sealed record CommunicationCompany(long Id, string Name, int Employees);
public sealed record CommunicationDepartment(long Id, long CompanyId, string Name, int Employees);
public sealed record CommunicationBanner(Guid Id, string Title, string Category, bool Unread)
{
    public string Preview { get; init; } = "";
    public string? Author { get; init; }
    public DateTimeOffset? DisplayedAt { get; init; }
    public Guid? ImageId { get; init; }
}
public sealed record DashboardAnnouncements(IReadOnlyList<CommunicationBanner> Urgent, IReadOnlyList<CommunicationBanner> Recent, int UnreadCount, bool CanView)
{
    public static DashboardAnnouncements Empty { get; } = new([], [], 0, false);
}

public sealed class CommunicationsService(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICompanyContextService companies,
    ICompanyTimeService time,
    IHubContext<NotificationHub>? notificationHub = null,
    IWebHostEnvironment? environment = null,
    IDataProtectionProvider? dataProtection = null,
    ILogger<CommunicationsService>? logger = null)
{
    public const string Announcements = "announcements";
    public const string Circulars = "circulars";
    public static readonly string[] Types = ["Info", "Important", "Urgent"];
    public static readonly string[] Categories = ["Policy", "HR", "Finance", "Safety", "General"];

    public async Task<CommunicationAccess?> AccessAsync(ClaimsPrincipal user, string kind, CancellationToken ct)
    {
        if (kind is not (Announcements or Circulars) || user.GetCompanyId() is not { } company ||
            !long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return null;
        var access = await navigation.GetModuleAccessAsync(user, kind, ct);
        return access is not { DataScope: "COMPANY" or "ORGANIZATION" } ? null : new(company, userId, access);
    }

    public IQueryable<CommunicationItem> Visible(CommunicationAccess access, string kind, DateTimeOffset now, bool managing)
    {
        var items = db.Set<CommunicationItem>().Where(item => item.Kind == kind && item.CompanyId == access.CompanyId);
        return managing && access.CanManage ? items : AudienceItems(access.CompanyId, access.UserId)
            .Where(item => item.Kind == kind && item.Phase == "Published" && item.StartsAt <= now);
    }

    public IQueryable<CommunicationItem> AudienceItems(long companyId, long userId) =>
        AudienceItems(db, companyId, userId);

    internal static IQueryable<CommunicationItem> AudienceItems(HrmsDbContext db, long companyId, long userId)
    {
        var account = ActiveAccounts(db).Where(a => a.CompanyId == companyId && a.Id == userId);
        return db.Set<CommunicationItem>().Where(item => item.CompanyId == companyId &&
            (item.Audience.Any(a => a.CompanyId == companyId &&
                (!a.Departments.Any() || account.Any(u => a.Departments.Any(d => d.DepartmentId == u.DepartmentId)))) ||
                (item.IndividualRecipients.Any(r => r.CompanyId == companyId && r.UserId == userId) && account.Any())));
    }

    public static string Status(CommunicationItem item, DateTimeOffset now)
    {
        if (item.Phase != "Published" || item.Kind == Circulars) return item.Phase;
        if (item.StartsAt > now) return "Scheduled";
        return item.EndsAt <= now ? "Expired" : "Active";
    }

    public async Task<bool> CanManageTemplatesAsync(CommunicationAccess access, CancellationToken ct)
    {
        var today = await time.GetTodayAsync(ct);
        if (db.CompanyAuthorizationEnabled)
            return await db.PlatformUserRoles.AnyAsync(r => r.UserId == access.UserId && r.Role.RoleCode == "SUPER_ADMIN"
                && r.Role.IsActive && r.Role.DeletedAt == null && r.ValidFrom <= today &&
                (r.ValidUntil == null || r.ValidUntil >= today), ct);
        return await db.UserRoles.AnyAsync(r => r.UserId == access.UserId && r.Role.RoleCode == "SUPER_ADMIN"
            && r.Role.IsActive && r.Role.DeletedAt == null && r.ValidFrom <= today &&
            (r.ValidUntil == null || r.ValidUntil >= today), ct);
    }

    /// <summary>Single-company audience scope: announcements and circulars stay strictly within the active company.</summary>
    public async Task<IReadOnlyList<CommunicationCompany>> AudienceAsync(CommunicationAccess access, CancellationToken ct)
    {
        _ = companies;
        return await db.Companies.AsNoTracking()
            .Where(company => company.Id == access.CompanyId && company.IsActive && company.DeletedAt == null)
            .OrderBy(company => company.CompanyName)
            .Select(company => new CommunicationCompany(company.Id, company.CompanyName,
                db.Employees.Count(employee => employee.CompanyId == company.Id && employee.IsActive && employee.DeletedAt == null)))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CommunicationDepartment>> DepartmentsAsync(long[] companyIds, CancellationToken ct) =>
        await db.Departments.AsNoTracking()
            .Where(d => companyIds.Contains(d.CompanyId) && d.IsActive && d.DeletedAt == null)
            .OrderBy(d => d.DepartmentName)
            .Select(d => new CommunicationDepartment(d.Id, d.CompanyId, d.DepartmentName,
                db.Employees.Count(e => e.CompanyId == d.CompanyId && e.DepartmentId == d.Id && e.IsActive && e.DeletedAt == null)))
            .ToListAsync(ct);

    public IQueryable<Recipient> ActiveAccounts() => ActiveAccounts(db);

    private static IQueryable<Recipient> ActiveAccounts(HrmsDbContext db) =>
        from employee in db.Employees
        join user in db.Users on employee.Id equals user.EmployeeId
        join company in db.Companies on employee.CompanyId equals company.Id
        where company.IsActive && company.DeletedAt == null && employee.IsActive && employee.DeletedAt == null
            && user.IsActive && user.DeletedAt == null
        select new Recipient { Id = user.Id, CompanyId = employee.CompanyId, DepartmentId = employee.DepartmentId,
            Email = user.Email, Name = employee.FullName ?? "" };

    public IQueryable<Recipient> AudienceAccounts(Guid itemId) =>
        ActiveAccounts().Where(account =>
            db.Set<CommunicationAudience>().Any(audience =>
                audience.ItemId == itemId && audience.CompanyId == account.CompanyId &&
                (!audience.Departments.Any() || audience.Departments.Any(d => d.DepartmentId == account.DepartmentId))) ||
            db.Set<CommunicationAudienceRecipient>().Any(recipient =>
                recipient.ItemId == itemId && recipient.CompanyId == account.CompanyId && recipient.UserId == account.Id));

    /// <summary>Recipients who have not yet been queued, sent, sending, or unconfirmed (allows retrying Failed/Skipped).</summary>
    public IQueryable<Recipient> Recipients(Guid itemId) =>
        AudienceAccounts(itemId).Where(recipient => recipient.Email != "" &&
            !db.Set<CommunicationDelivery>().Any(delivery => delivery.ItemId == itemId && delivery.UserId == recipient.Id &&
                (delivery.State == "Queued" || delivery.State == "Sending" || delivery.State == "Sent" || delivery.State == "Unconfirmed")));

    public async Task<IReadOnlyList<IndividualRecipient>> IndividualRecipientsAsync(long companyId, CancellationToken ct) =>
        await (from account in ActiveAccounts()
               join user in db.Users.AsNoTracking() on account.Id equals user.Id
               where account.CompanyId == companyId
               orderby account.Name, account.Id
               select new IndividualRecipient(account.Id, account.Name, user.DisplayName, account.Email))
            .ToListAsync(ct);

    public sealed record IndividualRecipient(long UserId, string Name, string? DisplayName, string Email)
    {
        public string Label => string.IsNullOrWhiteSpace(Name) ? DisplayName ?? Email : Name;
    }

    public sealed record Recipient
    {
        public long Id { get; init; }
        public long CompanyId { get; init; }
        public long DepartmentId { get; init; }
        public required string Email { get; init; }
        public required string Name { get; init; }
    }

    public static Guid? FeaturedAnnouncementId(string? actionUrl)
    {
        if (string.IsNullOrEmpty(actionUrl) || !actionUrl.StartsWith('/') || actionUrl.StartsWith("//"))
            return null;

        var parts = actionUrl.Split('?', '#')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts is [var dashboard, _, var area, var section, var id]
            && dashboard.Equals("Dashboard", StringComparison.OrdinalIgnoreCase)
            && area.Equals("communications", StringComparison.OrdinalIgnoreCase)
            && section.Equals(Announcements, StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(id, out var announcementId) ? announcementId : null;
    }

    public async Task<DashboardAnnouncements> DashboardAnnouncementsAsync(
        ClaimsPrincipal user, Guid[] featuredIds, CancellationToken ct)
    {
        var access = await AccessAsync(user, Announcements, ct);
        if (access is null) return DashboardAnnouncements.Empty;

        var now = DateTimeOffset.UtcNow;
        var rows = Visible(access, Announcements, now, false)
            .Where(item => (item.EndsAt == null || item.EndsAt > now) && !db.Set<CommunicationRead>()
                .Any(read => read.ItemId == item.Id && read.UserId == access.UserId && read.Dismissed))
            .Select(item => new
            {
                Item = item,
                Unread = !db.Set<CommunicationRead>().Any(read => read.ItemId == item.Id && read.UserId == access.UserId)
            });

        var urgent = await rows.Where(row => row.Unread && row.Item.Category == "Urgent" &&
                !featuredIds.Contains(row.Item.Id))
            .OrderByDescending(row => row.Item.StartsAt).ThenByDescending(row => row.Item.Id)
            .Take(3)
            .Select(row => new CommunicationBanner(row.Item.Id, row.Item.Title, row.Item.Category, row.Unread))
            .ToListAsync(ct);

        var recentRows = await rows.Where(row => !(row.Unread && row.Item.Category == "Urgent") &&
                !featuredIds.Contains(row.Item.Id))
            .OrderByDescending(row => row.Item.StartsAt ?? row.Item.PublishedAt ?? row.Item.CreatedAt)
            .ThenByDescending(row => row.Item.Id)
            .Take(3)
            .Select(row => new
            {
                row.Item.Id, row.Item.Title, row.Item.Message, row.Item.Category, row.Unread,
                DisplayedAt = row.Item.StartsAt ?? row.Item.PublishedAt ?? row.Item.CreatedAt,
                Author = (from history in db.Set<CommunicationHistory>()
                    join account in db.Users on history.UserId equals account.Id
                    where history.ItemId == row.Item.Id && account.DeletedAt == null
                        && (history.Action == "Draft saved" || history.Action == "Published" || history.Action == "Scheduled")
                    orderby history.At, history.Id
                    select account.DisplayName ?? db.Employees
                        .Where(employee => employee.Id == account.EmployeeId && employee.CompanyId == row.Item.CompanyId)
                        .Select(employee => employee.FullName).FirstOrDefault()).FirstOrDefault(),
                ImageId = db.Set<CommunicationFile>()
                    .Where(file => file.ItemId == row.Item.Id && (file.Name.ToLower().EndsWith(".png")
                        || file.Name.ToLower().EndsWith(".jpg") || file.Name.ToLower().EndsWith(".jpeg")
                        || file.Name.ToLower().EndsWith(".webp") || file.Name.ToLower().EndsWith(".gif")))
                    .OrderByDescending(file => file.Main).ThenBy(file => file.Name).ThenBy(file => file.Id)
                    .Select(file => (Guid?)file.Id).FirstOrDefault()
            }).ToListAsync(ct);

        var recent = recentRows.Select(row => new CommunicationBanner(row.Id, row.Title, row.Category, row.Unread)
        {
            Preview = Regex.Replace(Regex.Replace(WebUtility.HtmlDecode(row.Message), @"<[^>]*>", " "), @"\s+", " ").Trim(),
            Author = row.Author,
            DisplayedAt = row.DisplayedAt,
            ImageId = row.ImageId
        }).ToArray();

        var unreadCount = await rows.CountAsync(row => row.Unread, ct);
        return new(urgent, recent, unreadCount, true);
    }

    public async Task<int> UnreadAnnouncementCountAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var access = await AccessAsync(user, Announcements, ct);
        if (access is null) return 0;
        var now = DateTimeOffset.UtcNow;
        return await Visible(access, Announcements, now, false)
            .Where(item => (item.EndsAt == null || item.EndsAt > now) && !db.Set<CommunicationRead>()
                .Any(read => read.ItemId == item.Id && read.UserId == access.UserId))
            .CountAsync(ct);
    }

    public async Task<string> NextCircularReferenceAsync(long companyId, int year, CancellationToken ct)
    {
        var prefix = $"CIR-{year}-";
        var existing = await db.Set<CommunicationItem>().AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.Kind == Circulars && i.Reference != null && i.Reference.StartsWith(prefix))
            .Select(i => i.Reference!)
            .ToListAsync(ct);

        var max = 0;
        foreach (var r in existing)
        {
            var suffix = r[prefix.Length..];
            if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) && num > max)
                max = num;
        }
        return $"{prefix}{(max + 1):D3}";
    }

    public async Task MarkReadAsync(Guid itemId, long userId, bool dismiss, CancellationToken ct)
    {
        var reads = db.Set<CommunicationRead>();
        if (await reads.AnyAsync(r => r.ItemId == itemId && r.UserId == userId, ct))
        {
            if (dismiss) await reads.Where(r => r.ItemId == itemId && r.UserId == userId)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.Dismissed, true), ct);
        }
        else
        {
            var read = new CommunicationRead { ItemId = itemId, UserId = userId, Dismissed = dismiss };
            reads.Add(read);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
            {
                db.Entry(read).State = EntityState.Detached;
                if (dismiss) await reads.Where(r => r.ItemId == itemId && r.UserId == userId)
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.Dismissed, true), ct);
            }
        }

        await MarkNotificationReadAsync(itemId, userId, ct);
    }

    public async Task MarkNotificationReadAsync(Guid itemId, long userId, CancellationToken ct)
    {
        try
        {
            var state = itemId.ToString("D");
            var now = DateTimeOffset.UtcNow;
            var companyIds = await db.NotificationRecipients.AsNoTracking()
                .Where(r => r.EntityType == nameof(CommunicationItem) && r.State == state && r.UserId == userId && r.ReadAt == null)
                .Select(r => r.CompanyId)
                .Distinct()
                .ToListAsync(ct);
            if (companyIds.Count == 0) return;

            await db.NotificationRecipients
                .Where(r => r.EntityType == nameof(CommunicationItem) && r.State == state && r.UserId == userId && r.ReadAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ReadAt, now), ct);

            if (notificationHub is not null)
            {
                foreach (var cid in companyIds)
                    await notificationHub.Clients.Group(NotificationHub.Group(cid, userId)).SendAsync("InboxChanged", ct);
            }
        }
        catch
        {
            // Notification tables may not exist in lightweight unit test DBs.
        }
    }

    public async Task NotifyAudienceAsync(CommunicationItem item, CancellationToken ct)
    {
        if (item.Kind != Announcements || item.Phase != "Published") return;
        var now = DateTimeOffset.UtcNow;
        if (item.StartsAt is not { } startsAt || startsAt > now || item.EndsAt <= now) return;

        try
        {
            var state = item.Id.ToString("D");
            var recipientIds = await AudienceAccounts(item.Id)
                .Where(a => a.CompanyId == item.CompanyId)
                .Select(a => a.Id)
                .Distinct()
                .ToListAsync(ct);
            if (recipientIds.Count == 0) return;

            var existingKeys = (await db.NotificationRecipients.AsNoTracking()
                .Where(r => r.EntityType == nameof(CommunicationItem) && r.State == state && r.CompanyId == item.CompanyId)
                .Select(r => r.DeduplicationKey)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var pendingUsers = recipientIds
                .Where(uid => !existingKeys.Contains($"announcement:{item.Id:N}:{uid}"))
                .ToList();
            if (pendingUsers.Count == 0) return;

            var evt = new NotificationEvent
            {
                OperationId = Guid.NewGuid(),
                EntityType = nameof(CommunicationItem),
                EntityId = 0,
                State = state,
                CreatedAt = now,
                Status = "PROCESSED",
                Attempts = 1,
                NextAttemptAt = now
            };
            db.NotificationEvents.Add(evt);

            var title = item.Category == "Urgent"
                ? Truncate($"[Urgent] {item.Title}", 160)
                : Truncate(item.Title, 160);
            var summary = Truncate(item.Message.Replace("\r\n", " ").Replace('\n', ' ').Trim(), 300);

            foreach (var uid in pendingUsers)
            {
                db.NotificationRecipients.Add(new NotificationRecipient
                {
                    Event = evt,
                    UserId = uid,
                    CompanyId = item.CompanyId,
                    DeduplicationKey = $"announcement:{item.Id:N}:{uid}",
                    Category = "communications",
                    Kind = "UPDATE",
                    Title = title,
                    Summary = summary,
                    ModuleSlug = Announcements,
                    EntityType = nameof(CommunicationItem),
                    EntityId = 0,
                    State = state,
                    RequiresAction = false,
                    InAppVisible = true,
                    CreatedAt = now
                });
            }

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
            {
                db.ChangeTracker.Clear();
            }

            if (notificationHub is not null)
            {
                foreach (var uid in pendingUsers)
                    await notificationHub.Clients.Group(NotificationHub.Group(item.CompanyId, uid)).SendAsync("InboxChanged", ct);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The announcement is already published. The worker can retry routing it.
            logger?.LogError(ex, "Could not route in-app notifications for announcement {AnnouncementId}", item.Id);
        }
    }

    public async Task DeleteItemAsync(CommunicationItem item, CancellationToken ct)
    {
        var itemId = item.Id;
        var state = itemId.ToString("D");

        // Clear any legacy CircularId pointers before deleting
        await db.Set<CommunicationItem>()
            .Where(i => i.CircularId == itemId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.CircularId, (Guid?)null), ct);

        await db.Set<CommunicationDelivery>().Where(d => d.ItemId == itemId).ExecuteDeleteAsync(ct);
        await db.Set<CommunicationHistory>().Where(h => h.ItemId == itemId).ExecuteDeleteAsync(ct);
        await db.Set<CommunicationRead>().Where(r => r.ItemId == itemId).ExecuteDeleteAsync(ct);
        await db.Set<CommunicationFile>().Where(f => f.ItemId == itemId).ExecuteDeleteAsync(ct);
        await db.Set<CommunicationAudienceDepartment>().Where(d => d.ItemId == itemId).ExecuteDeleteAsync(ct);
        await db.Set<CommunicationAudience>().Where(a => a.ItemId == itemId).ExecuteDeleteAsync(ct);

        try
        {
            var affectedUsers = await db.NotificationRecipients.AsNoTracking()
                .Where(r => r.EntityType == nameof(CommunicationItem) && r.State == state)
                .Select(r => new { r.CompanyId, r.UserId })
                .Distinct()
                .ToListAsync(ct);
            if (affectedUsers.Count > 0)
            {
                await db.NotificationRecipients
                    .Where(r => r.EntityType == nameof(CommunicationItem) && r.State == state)
                    .ExecuteDeleteAsync(ct);
                if (notificationHub is not null)
                {
                    foreach (var u in affectedUsers)
                        await notificationHub.Clients.Group(NotificationHub.Group(u.CompanyId, u.UserId)).SendAsync("InboxChanged", ct);
                }
            }
        }
        catch
        {
            // Ignore when notification tables aren't present in test DBs.
        }

        await db.Set<CommunicationItem>().Where(i => i.Id == itemId).ExecuteDeleteAsync(ct);
    }

    public static readonly string[] AllowedFileExtensions =
        [".pdf", ".docx", ".xlsx", ".pptx", ".png", ".jpg", ".jpeg", ".webp", ".gif", ".txt"];

    public static bool IsImageFile(string? name) =>
        Path.GetExtension(name ?? "").ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif";

    public static bool IsPdfFile(string? name) =>
        string.Equals(Path.GetExtension(name ?? ""), ".pdf", StringComparison.OrdinalIgnoreCase);

    public static bool IsTextFile(string? name) =>
        string.Equals(Path.GetExtension(name ?? ""), ".txt", StringComparison.OrdinalIgnoreCase);

    public static bool IsPreviewableFile(string? name) => IsPdfFile(name) || IsImageFile(name) || IsTextFile(name);

    public static string FilePreviewKind(string? name) =>
        IsPdfFile(name) ? "pdf" : IsImageFile(name) ? "image" : IsTextFile(name) ? "text" : "download";

    public static string? InlineContentType(string? name) => Path.GetExtension(name ?? "").ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".txt" => "text/plain; charset=utf-8",
        _ => null
    };

    public sealed record EmailAssets(
        string CompanyName,
        string? LogoSrc,
        IReadOnlyList<EmailInlineImage> InlineImages,
        string[] AttachmentNames,
        IReadOnlyList<(string Cid, string Name)> AttachmentImageCids);

    public async Task<EmailAssets> PrepareEmailAssetsAsync(
        CommunicationItem item,
        long companyId,
        CancellationToken ct = default)
    {
        var company = await db.Companies.AsNoTracking()
            .Where(c => c.Id == companyId && c.DeletedAt == null)
            .Select(c => new { c.CompanyName, c.LogoUrl })
            .FirstOrDefaultAsync(ct);
        var companyName = string.IsNullOrWhiteSpace(company?.CompanyName) ? "HRMS" : company!.CompanyName;

        var inlineImages = new List<EmailInlineImage>();
        string? logoSrc = null;
        var safeLogo = ProfileImageService.SafeSource(company?.LogoUrl);
        if (!string.IsNullOrWhiteSpace(safeLogo))
        {
            if (ProfileImageService.IsManaged(safeLogo) && Guid.TryParse(safeLogo[15..], out var logoId) && dataProtection is not null)
            {
                try
                {
                    var encrypted = await db.Set<ProfileImage>().AsNoTracking()
                        .Where(x => x.Id == logoId && x.CompanyId == companyId && x.Kind == "COMPANY")
                        .Select(x => x.Content)
                        .FirstOrDefaultAsync(ct);
                    if (encrypted is { Length: > 0 })
                    {
                        var bytes = dataProtection.CreateProtector("HRMS.ProfileImages.v1", logoId.ToString("N")).Unprotect(encrypted);
                        var (mime, ext) = DetectLogoMime(bytes);
                        if (mime is not null && bytes.Length <= 2 * 1024 * 1024)
                        {
                            const string cid = "company-logo@hrms";
                            logoSrc = $"cid:{cid}";
                            inlineImages.Add(new EmailInlineImage(cid, $"company-logo{ext}", mime, bytes));
                        }
                    }
                }
                catch
                {
                    // Fallback gracefully to text wordmark if logo cannot be decrypted.
                }
            }
            else if (environment?.WebRootPath is { Length: > 0 } webRoot && safeLogo.StartsWith('/'))
            {
                var relative = safeLogo.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                var fullPath = Path.GetFullPath(Path.Combine(webRoot, relative));
                var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(webRoot)) + Path.DirectorySeparatorChar;
                if (fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath))
                {
                    var info = new FileInfo(fullPath);
                    if (info.Length is > 0 and <= 2 * 1024 * 1024)
                    {
                        var bytes = await File.ReadAllBytesAsync(fullPath, ct);
                        var (mime, ext) = DetectLogoMime(bytes);
                        if (mime is not null && bytes.Length is > 0 and <= 2 * 1024 * 1024)
                        {
                            const string cid = "company-logo@hrms";
                            logoSrc = $"cid:{cid}";
                            inlineImages.Add(new EmailInlineImage(cid, $"company-logo{ext}", mime, bytes));
                        }
                    }
                }
            }
            else if (Uri.TryCreate(safeLogo, UriKind.Absolute, out var logoUri) && logoUri.Scheme == Uri.UriSchemeHttps)
            {
                logoSrc = safeLogo;
            }
        }

        // Load binary attachments for Option A email presentation (inline image previews + attachment list note).
        var files = await db.Set<CommunicationFile>().AsNoTracking()
            .Where(f => f.ItemId == item.Id)
            .OrderByDescending(f => f.Main)
            .ThenBy(f => f.Name)
            .ToListAsync(ct);

        var attachmentImageCids = new List<(string Cid, string Name)>();
        var totalInlineBytes = 0;
        var imgIndex = 0;
        foreach (var file in files)
        {
            if (imgIndex >= 4 || !IsImageFile(file.Name) || file.Content is not { Length: > 0 and <= 2 * 1024 * 1024 })
                continue;
            if (totalInlineBytes + file.Content.Length > 4 * 1024 * 1024)
                continue;
            var (mime, ext) = DetectLogoMime(file.Content);
            if (mime is null) continue;
            var cid = $"announcement-img-{imgIndex}@hrms";
            inlineImages.Add(new EmailInlineImage(cid, $"attachment-{imgIndex}{ext}", mime, file.Content));
            attachmentImageCids.Add((cid, file.Name));
            totalInlineBytes += file.Content.Length;
            imgIndex++;
        }

        var attachmentNames = files.Select(f => f.Name).ToArray();
        return new EmailAssets(companyName, logoSrc, inlineImages, attachmentNames, attachmentImageCids);
    }

    public static EmailMessage BuildEmail(
        CommunicationItem item,
        string address,
        long companyId,
        string? link,
        EmailAssets assets,
        bool test = false,
        bool reminder = false) =>
        Email(item, address, companyId, link ?? "", test, reminder, assets.CompanyName, assets.LogoSrc,
            assets.InlineImages, assets.AttachmentNames, assets.AttachmentImageCids);

    public async Task<EmailMessage> BuildEmailAsync(
        CommunicationItem item,
        string address,
        long companyId,
        string? link,
        bool test = false,
        bool reminder = false,
        CancellationToken ct = default)
    {
        var assets = await PrepareEmailAssetsAsync(item, companyId, ct);
        return BuildEmail(item, address, companyId, link, assets, test, reminder);
    }

    public static EmailMessage Email(
        CommunicationItem item,
        string address,
        long company,
        string link,
        bool test = false,
        bool reminder = false,
        string? companyName = null,
        string? logoCid = null,
        IReadOnlyList<EmailInlineImage>? inlineImages = null,
        IReadOnlyList<string>? attachmentNames = null,
        IReadOnlyList<(string Cid, string Name)>? attachmentImageCids = null)
    {
        var brand = string.IsNullOrWhiteSpace(companyName) ? "HRMS" : companyName!;
        var subject = reminder
            ? $"Reminder to acknowledge: {item.Title}"
            : (test ? "[Test] " : "") + item.Title;

        var intro = reminder
            ? "Please open this announcement in HRMS and select Acknowledge reading.\n\n"
            : "";
        var attachmentNote = attachmentNames is { Count: > 0 }
            ? $"\n\nAttachments ({attachmentNames.Count}): {string.Join(", ", attachmentNames)}\nOpen this announcement in HRMS to view or download attachments."
            : "";
        var text = intro + item.Message + attachmentNote + (string.IsNullOrEmpty(link)
            ? ""
            : $"\n\nRead more in HRMS\n{link}");

        var html = BuildEmailHtml(item, brand, link, logoCid, reminder, attachmentNames, attachmentImageCids);
        return new EmailMessage(
            address,
            subject,
            text,
            Html: html,
            InlineImages: inlineImages is { Count: > 0 } ? inlineImages : null,
            CompanyId: company);
    }

    public static string BuildEmailHtml(
        CommunicationItem item,
        string companyName,
        string? link,
        string? logoCid,
        bool reminder,
        IReadOnlyList<string>? attachmentNames = null,
        IReadOnlyList<(string Cid, string Name)>? attachmentImageCids = null)
    {
        var encBrand = WebUtility.HtmlEncode(companyName);
        var encTitle = WebUtility.HtmlEncode(item.Title);
        var encMessage = WebUtility.HtmlEncode(item.Message)
            .Replace("\r\n", "\n")
            .Replace("\n", "<br />");

        var badgeHtml = item.Category is "Urgent" or "Important"
            ? $"<div style=\"margin:0 0 12px;\"><span style=\"display:inline-block;padding:4px 10px;border-radius:999px;font-size:12px;font-weight:700;background:{(item.Category == "Urgent" ? "#fee2e2;color:#991b1b" : "#fef3c7;color:#92400e")};\">{WebUtility.HtmlEncode(item.Category)}</span></div>"
            : "";

        var reminderHtml = reminder
            ? "<p style=\"margin:0 0 14px;padding:10px 12px;border-radius:8px;background:#eff6ff;color:#1e40af;font-size:13px;\">Please review this announcement in HRMS and select <strong>Acknowledge reading</strong>.</p>"
            : "";

        var resolvedLogoSrc = string.IsNullOrWhiteSpace(logoCid)
            ? null
            : (logoCid.StartsWith("cid:", StringComparison.OrdinalIgnoreCase) ||
               logoCid.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
               logoCid.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                ? logoCid
                : $"cid:{logoCid}";

        var headerBrandHtml = !string.IsNullOrWhiteSpace(resolvedLogoSrc)
            ? $"<img src=\"{WebUtility.HtmlEncode(resolvedLogoSrc)}\" alt=\"{encBrand}\" style=\"max-height:44px;max-width:180px;display:block;border:0;\" />"
            : $"<span style=\"font-size:16px;font-weight:700;color:#1e293b;\">{encBrand}</span>";

        var inlineGalleryHtml = attachmentImageCids is { Count: > 0 }
            ? "<div style=\"margin:18px 0 6px;\">" + string.Concat(attachmentImageCids.Select(img =>
                $"<div style=\"margin:0 0 10px;\"><img src=\"cid:{WebUtility.HtmlEncode(img.Cid)}\" alt=\"{WebUtility.HtmlEncode(img.Name)}\" style=\"max-width:100%;height:auto;border-radius:10px;border:1px solid #e2e8f0;display:block;\" /></div>")) + "</div>"
            : "";

        var attachmentsSummaryHtml = "";
        if (attachmentNames is { Count: > 0 })
        {
            var label = attachmentNames.Count == 1 ? "1 attachment" : $"{attachmentNames.Count} attachments";
            var listItems = string.Concat(attachmentNames.Select(n => $"<li style=\"margin:2px 0;\">{WebUtility.HtmlEncode(n)}</li>"));
            attachmentsSummaryHtml = $"""
                <div style="margin:16px 0 8px;padding:12px 14px;border-radius:10px;background:#f8fafc;border:1px solid #e2e8f0;font-size:13px;color:#334155;">
                  <strong style="display:block;margin:0 0 6px;color:#0f172a;">{label} included</strong>
                  <ul style="margin:0 0 6px;padding-left:18px;">{listItems}</ul>
                  <span style="font-size:12px;color:#64748b;">Open this announcement in HRMS to view or download attachments.</span>
                </div>
                """;
        }

        var buttonHtml = !string.IsNullOrWhiteSpace(link)
            ? $"<div style=\"margin:24px 0 8px;\"><a href=\"{WebUtility.HtmlEncode(link)}\" style=\"display:inline-block;padding:11px 22px;border-radius:10px;background:#2f45c5;color:#ffffff;font-size:14px;font-weight:700;text-decoration:none;\">View announcement</a></div>"
            : "";

        return $"""
            <!DOCTYPE html>
            <html lang="en">
            <body style="margin:0;padding:24px 12px;background:#f4f6fb;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:#0f172a;">
              <table role="presentation" cellpadding="0" cellspacing="0" width="100%" style="max-width:600px;margin:0 auto;background:#ffffff;border:1px solid #e2e8f0;border-radius:14px;overflow:hidden;">
                <tr>
                  <td style="padding:28px 28px 20px;">
                    <div style="margin:0 0 18px;">{headerBrandHtml}</div>
                    {badgeHtml}
                    {reminderHtml}
                    <h1 style="margin:0 0 12px;font-size:22px;line-height:1.3;color:#0f172a;">{encTitle}</h1>
                    <div style="margin:0;font-size:15px;line-height:1.6;color:#334155;">{encMessage}</div>
                    {inlineGalleryHtml}
                    {attachmentsSummaryHtml}
                    {buttonHtml}
                  </td>
                </tr>
                <tr>
                  <td style="padding:16px 28px;border-top:1px solid #e2e8f0;font-size:12px;color:#64748b;background:#f8fafc;">
                    Company announcement from {encBrand} via HRMS.
                  </td>
                </tr>
              </table>
            </body>
            </html>
            """;
    }

    private static (string? Mime, string Ext) DetectLogoMime(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return ("image/png", ".png");
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return ("image/jpeg", ".jpg");
        if (bytes.Length >= 12 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
            bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
            return ("image/webp", ".webp");
        if (bytes.Length >= 6 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F')
            return ("image/gif", ".gif");
        return (null, "");
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value.Length <= maxLength ? value : value[..(maxLength - 1)] + "…";
    }
}
