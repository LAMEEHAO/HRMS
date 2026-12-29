using System.ComponentModel.DataAnnotations;
using System.Globalization;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
[RequestSizeLimit(42 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 40 * 1024 * 1024)]
public sealed class CommunicationsModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    CommunicationsService communications,
    ICompanyTimeService companyTime,
    IHrmsEmailSender email,
    IOptions<NotificationOptions> notifications,
    IWebHostEnvironment? hostEnvironment = null) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public CommunicationAccess Access { get; private set; } = null!;
    public string Section { get; private set; } = "";
    public bool IsAnnouncements => Section == CommunicationsService.Announcements;
    public bool Manage => Access.CanManage && Area != "employee";
    public bool CanManageTemplates { get; private set; }
    public bool TemplatesPage => IsAnnouncements && Area == "templates" && CanManageTemplates;
    public string Title => IsAnnouncements ? "Announcements" : "Circulars";
    public DateTimeOffset Now { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(Now.DateTime);
    public TimeZoneInfo Zone { get; private set; } = TimeZoneInfo.Utc;
    public IReadOnlyList<CommunicationItem> Catalog { get; private set; } = [];
    public IReadOnlyList<CommunicationItem> Items { get; private set; } = [];
    public IReadOnlySet<Guid> Read { get; private set; } = new HashSet<Guid>();
    public IReadOnlyList<CommunicationDepartment> Departments { get; private set; } = [];
    public IReadOnlyList<CommunicationsService.IndividualRecipient> IndividualRecipients { get; private set; } = [];
    public IReadOnlyList<CommunicationAudienceRecipient> TargetedRecipients { get; private set; } = [];
    public IReadOnlyList<CommunicationAudience> Audience { get; private set; } = [];
    public bool CanAcknowledge { get; private set; }
    public IReadOnlySet<Guid> Acknowledged { get; private set; } = new HashSet<Guid>();
    public IReadOnlyList<AcknowledgementRow> Acknowledgements { get; private set; } = [];
    public bool PublishedForReading(CommunicationItem item) => item.Phase == "Published" && item.StartsAt <= Now;

    public IReadOnlyList<CommunicationCompany> Companies { get; private set; } = [];
    public IReadOnlyList<CommunicationTemplate> Templates { get; private set; } = [];
    public IReadOnlyList<HistoryRow> History { get; private set; } = [];
    public IReadOnlyList<AttachmentRow> Attachments { get; private set; } = [];
    public IReadOnlyDictionary<Guid, IReadOnlyList<AttachmentRow>> ItemAttachments { get; private set; } = new Dictionary<Guid, IReadOnlyList<AttachmentRow>>();
    public IReadOnlyDictionary<Guid, int> AttachmentCounts { get; private set; } = new Dictionary<Guid, int>();
    public IReadOnlyDictionary<string, int> Deliveries { get; private set; } = new Dictionary<string, int>();
    public CommunicationItem? Item { get; private set; }
    public int RecipientCount => ManualRecipients.Count;
    public int AudienceAccountCount { get; private set; }
    public IReadOnlyList<CommunicationsService.Recipient> ManualRecipients { get; private set; } = [];
    public string? AnnouncementCompanyLogo { get; private set; }
    public string? AnnouncementSenderAddress { get; private set; }
    public int EligibleEmailCount { get; private set; }
    public DateTimeOffset? LastAnnouncementEmailAt { get; private set; }
    public bool CanSendAnnouncementMail { get; private set; }
    public bool CanAddToCarousel { get; private set; }
    public bool OpenWizard { get; private set; }
    public bool MailReady => notifications.Value.EmailDeliveryEnabled;
    public bool HasPublicAnnouncementLink => PublicBaseUri is not null || (hostEnvironment?.IsDevelopment() == true && Request?.Host.HasValue == true);
    private Uri? PublicBaseUri => Uri.TryCreate(notifications.Value.PublicBaseUrl, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo) ? uri : null;

    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty(Name = "workspace", SupportsGet = true)] public string? Area { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? Filter { get; set; }
    [BindProperty(SupportsGet = true)] public string? Category { get; set; }
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }
    [BindProperty(SupportsGet = true)] public string? View { get; set; }
    [BindProperty(SupportsGet = true)] public bool Edit { get; set; }
    [BindProperty] public EntryInput Input { get; set; } = new();
    [TempData] public string? Notice { get; set; }
    [TempData] public string? Error { get; set; }

    public sealed class EntryInput
    {
        [Required, StringLength(180)] public string Title { get; set; } = "";
        [StringLength(12000)] public string? Message { get; set; }
        [Required] public string Category { get; set; } = "Info";
        [StringLength(80)] public string? Reference { get; set; }
        public DateOnly? EffectiveDate { get; set; }
        public long[] CompanyIds { get; set; } = [];
        public long[] DepartmentIds { get; set; } = [];
        public long[] RecipientUserIds { get; set; } = [];
        public bool PublishLater { get; set; }
        public DateTime? StartsAt { get; set; }
        public DateTime? EndsAt { get; set; }
        public bool SendEmail { get; set; } = true;
        public IFormFile? MainPdf { get; set; }
        public List<IFormFile> Files { get; set; } = [];
        public Guid[] RemovedFileIds { get; set; } = [];
        public bool MainOnFile { get; set; }
        public int ConfirmedCount { get; set; } = -1;
        public string? Version { get; set; }
    }

    public sealed record AttachmentRow(Guid Id, string Name, bool Main, int Size);
    public sealed record AcknowledgementRow(string Company, string Name, DateTimeOffset? At, long UserId, bool HasEmail);
    public sealed record HistoryRow(string Action, DateTimeOffset At, int? Count, string? Actor);
    public string Status(CommunicationItem item) => CommunicationsService.Status(item, Now);
    public DateTimeOffset DisplayDate(DateTimeOffset date) => TimeZoneInfo.ConvertTime(date, Zone);
    public DateTimeOffset ShownDate(CommunicationItem item) => DisplayDate(item.StartsAt ?? item.CreatedAt);
    public DateOnly LibraryDate(CommunicationItem item) => item.EffectiveDate ?? DateOnly.FromDateTime(ShownDate(item).DateTime);
    public static string Summary(string message) => message.Length <= 180 ? message : message[..180] + "…";
    public static string EmployeeCountLabel(int count) => count == 1 ? "1 employee" : $"{count} employees";
    public string Tone(string value) => value switch
    {
        "Urgent" or "Expired" => "overdue", "Important" or "Scheduled" or "Expiring soon" => "soon",
        "Active" or "Published" or "Published this year" => "complete", "Draft" or "Drafts" => "neutral", _ => "active"
    };
    public string Icon(string value) => value switch
    {
        "Urgent" or "Expired" or "Expiring soon" => "overdue", "Scheduled" => "calendar",
        "Active" or "Published" or "Published this year" => "met", "Draft" or "Drafts" => "draft", _ => "info"
    };
    public string[] Tiles => IsAnnouncements
        ? ["Active", "Scheduled", "Draft", "Expiring soon"]
        : ["Published this year", "Drafts", "New this month"];
    public string[] Chips => IsAnnouncements
        ? (Catalog.Any(item => Status(item) == "Archived")
            ? ["All", "Draft", "Scheduled", "Active", "Expired", "Archived"]
            : ["All", "Draft", "Scheduled", "Active", "Expired"])
        : (Catalog.Any(item => Status(item) == "Archived")
            ? ["All", "Draft", "Published", "Archived"]
            : ["All", "Draft", "Published"]);

    public bool MatchesFilter(CommunicationItem item, string? filter) => filter switch
    {
        null or "" or "All" => true,
        "Past" => Status(item) == "Expired",
        "Expiring soon" => Status(item) == "Active" && item.EndsAt <= Now.AddDays(7),
        "Published this year" => item.Phase == "Published" && item.PublishedAt is { } published && DisplayDate(published).Year == Today.Year,
        "New this month" => item.Phase == "Published" && item.PublishedAt is { } added &&
            DisplayDate(added).Year == Today.Year && DisplayDate(added).Month == Today.Month,
        "Drafts" => item.Phase == "Draft",
        _ => Status(item) == filter
    };

    public Dictionary<string, string> Routes(Guid? id = null, string? area = null, string? filter = null, string? category = null,
        int? year = null, string? view = null, bool clear = false)
    {
        var result = new Dictionary<string, string> { ["roleDashboard"] = Definition.Slug, ["section"] = Section };
        if (id.HasValue) result["id"] = id.Value.ToString();
        if ((area ?? Area) is { Length: > 0 } routeArea) result["workspace"] = routeArea;
        if (clear) return result;
        if ((filter ?? Filter) is { Length: > 0 } routeFilter) result["filter"] = routeFilter;
        if ((category ?? Category) is { Length: > 0 } routeCategory) result["category"] = routeCategory;
        if ((year ?? Year) is { } routeYear) result["year"] = routeYear.ToString(CultureInfo.InvariantCulture);
        if ((view ?? View) is { Length: > 0 } routeView) result["view"] = routeView;
        if (!string.IsNullOrWhiteSpace(Search)) result["search"] = Search;
        return result;
    }

    private async Task<IActionResult?> InitializeAsync(string roleDashboard, string section, bool redirect, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store, private";
        Area ??= Request.Query["area"].FirstOrDefault();
        var access = await communications.AccessAsync(User, section, ct);
        if (access == null) return Forbid();
        Access = access;
        Section = section;
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();
        if (redirect && !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(Routes(Id));
        Zone = await companyTime.GetTimeZoneAsync(ct);
        Now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zone);
        return null;
    }

    public async Task<IActionResult> OnGetAsync(string roleDashboard, string section, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, true, ct) is { } denied) return denied;
        CanManageTemplates = IsAnnouncements && await communications.CanManageTemplatesAsync(Access, ct);
        if (Area == "templates" && !CanManageTemplates) return Forbid();
        if (TemplatesPage)
        {
            Templates = await db.Set<CommunicationTemplate>().AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct);
            return Page();
        }

        var visible = communications.Visible(Access, Section, Now, Manage).AsNoTracking();
        var catalog = await visible.OrderByDescending(i => i.StartsAt ?? i.CreatedAt).ToListAsync(ct);
        Catalog = catalog;
        if (Id.HasValue)
        {
            Item = catalog.SingleOrDefault(item => item.Id == Id.Value);
            if (Item is null) return NotFound();
            if (!Manage) await communications.MarkReadAsync(Item.Id, Access.UserId, false, ct);
            if (Edit && (!Access.Permission.CanEdit || !Manage)) return Forbid();
            OpenWizard = Edit;
            Attachments = await db.Set<CommunicationFile>().Where(f => f.ItemId == Item.Id).OrderByDescending(f => f.Main)
                .Select(f => new AttachmentRow(f.Id, f.Name, f.Main, f.Size)).ToListAsync(ct);
            await LoadDetailAsync(Item, ct);
        }

        if (Manage)
        {
            Companies = await communications.AudienceAsync(Access, ct);
            Departments = await communications.DepartmentsAsync(Companies.Select(company => company.Id).ToArray(), ct);
            if (IsAnnouncements)
            {
                Templates = await db.Set<CommunicationTemplate>().AsNoTracking().Where(t => !t.Disabled).OrderBy(t => t.Name).ToListAsync(ct);
                IndividualRecipients = await communications.IndividualRecipientsAsync(Access.CompanyId, ct);
            }
        }

        if (!Manage && IsAnnouncements) Filter = Filter == "Past" ? "Past" : "Active";
        var term = Search?.Trim();
        Items = catalog.Where(i => MatchesFilter(i, Filter)
            && (string.IsNullOrEmpty(Category) || i.Category == Category)
            && (!Year.HasValue || LibraryDate(i).Year == Year)
            && (string.IsNullOrEmpty(term) || i.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                i.Message.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                i.Reference?.Contains(term, StringComparison.OrdinalIgnoreCase) == true)).ToArray();
        var ids = Items.Select(i => i.Id).ToArray();
        var readLookupIds = !Manage && Id is { } detailId ? ids.Append(detailId).Distinct().ToArray() : ids;
        var readRows = readLookupIds.Length == 0
            ? []
            : await db.Set<CommunicationRead>().AsNoTracking()
                .Where(r => r.UserId == Access.UserId && readLookupIds.Contains(r.ItemId))
                .Select(r => new { r.ItemId, IsAck = r.AcknowledgedAt != null })
                .ToListAsync(ct);
        var idSet = ids.ToHashSet();
        Read = readRows.Where(r => idSet.Contains(r.ItemId)).Select(r => r.ItemId).ToHashSet();
        if (!Manage)
        {
            CanAcknowledge = await communications.ActiveAccounts().AnyAsync(account =>
                account.CompanyId == Access.CompanyId && account.Id == Access.UserId, ct);
            Acknowledged = readRows.Where(r => r.IsAck).Select(r => r.ItemId).ToHashSet();
        }
        if (ids.Length > 0)
        {
            if (IsAnnouncements && !Manage)
            {
                var rows = await db.Set<CommunicationFile>().AsNoTracking()
                    .Where(f => ids.Contains(f.ItemId))
                    .OrderByDescending(f => f.Main).ThenBy(f => f.Name)
                    .Select(f => new { f.ItemId, Row = new AttachmentRow(f.Id, f.Name, f.Main, f.Size) })
                    .ToListAsync(ct);
                var grouped = rows.GroupBy(x => x.ItemId)
                    .ToDictionary(g => g.Key, g => (IReadOnlyList<AttachmentRow>)g.Select(x => x.Row).ToList());
                ItemAttachments = grouped;
                AttachmentCounts = grouped.ToDictionary(kv => kv.Key, kv => kv.Value.Count);
            }
            else
            {
                AttachmentCounts = await db.Set<CommunicationFile>().AsNoTracking()
                    .Where(f => ids.Contains(f.ItemId))
                    .GroupBy(f => f.ItemId)
                    .ToDictionaryAsync(group => group.Key, group => group.Count(), ct);
            }
        }

        var defaultRef = !IsAnnouncements && Item is null && Manage
            ? await communications.NextCircularReferenceAsync(Access.CompanyId, Today.Year, ct)
            : Item?.Reference;

        Input = new()
        {
            Category = Item?.Category ?? (IsAnnouncements ? "Info" : "General"),
            Title = Item?.Title ?? "",
            Message = Item?.Message,
            Reference = defaultRef,
            EffectiveDate = Item?.EffectiveDate ?? Today,
            CompanyIds = Item == null ? [Access.CompanyId] :
                Audience.Where(a => a.Departments.Count == 0).Select(a => a.CompanyId).ToArray(),
            DepartmentIds = Audience.SelectMany(a => a.Departments).Select(d => d.DepartmentId).ToArray(),
            RecipientUserIds = TargetedRecipients.Select(r => r.UserId).ToArray(),
            PublishLater = Item?.StartsAt > Now,
            StartsAt = Item?.StartsAt is { } start ? DisplayDate(start).DateTime : null,
            EndsAt = Item?.EndsAt is { } end ? DisplayDate(end).DateTime : null,
            SendEmail = MailReady && (Item is null || Item.Phase == "Draft"),
            MainOnFile = Attachments.Any(f => f.Main),
            Version = Item is null ? null : Convert.ToBase64String(Item.Version)
        };
        return Page();
    }

    private async Task LoadDetailAsync(CommunicationItem item, CancellationToken ct)
    {
        if (!Manage) return;
        Audience = await LoadAudienceAsync(item.Id, ct);
        if (item.PublishedAt.HasValue && item.StartsAt <= Now)
        {
            Acknowledgements = await (
                from account in communications.AudienceAccounts(item.Id)
                join company in db.Companies on account.CompanyId equals company.Id
                join read in db.Set<CommunicationRead>().Where(r => r.ItemId == item.Id)
                    on account.Id equals read.UserId into reads
                from read in reads.DefaultIfEmpty()
                where account.CompanyId == Access.CompanyId
                orderby account.Name
                select new AcknowledgementRow(company.CompanyName, account.Name, read.AcknowledgedAt, account.Id, account.Email != "")).ToListAsync(ct);
        }
        History = await (from entry in db.Set<CommunicationHistory>()
            join user in db.Users on entry.UserId equals user.Id into actors
            from user in actors.DefaultIfEmpty()
            where entry.ItemId == item.Id
            orderby entry.At descending
            select new HistoryRow(entry.Action, entry.At, entry.Count, user == null ? null : user.DisplayName ?? user.Email))
            .Take(100).ToListAsync(ct);
        if (!IsAnnouncements) return;
        TargetedRecipients = await db.Set<CommunicationAudienceRecipient>().AsNoTracking()
            .Where(r => r.ItemId == item.Id && r.CompanyId == Access.CompanyId).ToListAsync(ct);
        CanAddToCarousel = (await navigation.GetModuleAccessAsync(User, DashboardCarouselService.ModuleSlug, ct))?.CanCreate == true;
        AudienceAccountCount = item.PublishedAt.HasValue && item.StartsAt <= Now ? Acknowledgements.Count :
            await communications.AudienceAccounts(item.Id).CountAsync(a => a.CompanyId == Access.CompanyId, ct);
        CanSendAnnouncementMail = MailReady && Access.Permission.CanApprove && Status(item) == "Active";
        EligibleEmailCount = await communications.AudienceAccounts(item.Id)
            .CountAsync(a => a.CompanyId == Access.CompanyId && a.Email != "", ct);
        ManualRecipients = await communications.Recipients(item.Id).Where(r => r.CompanyId == Access.CompanyId)
            .OrderBy(r => r.Name).ThenBy(r => r.Id).ToListAsync(ct);
        AnnouncementCompanyLogo = ProfileImageService.SafeSource(await db.Companies.Where(c => c.Id == item.CompanyId && c.DeletedAt == null)
            .Select(c => c.LogoUrl).SingleOrDefaultAsync(ct));
        var settings = HttpContext.RequestServices.GetService<ICompanyEmailSettingsService>();
        if (settings != null && await settings.ResolveEffectiveAsync(item.CompanyId, ct: ct) is { } sender)
            AnnouncementSenderAddress = sender.FromEmail;
        var sent = await db.Set<CommunicationDelivery>().Where(d => d.ItemId == item.Id && d.State == "Sent" &&
                d.AttemptedAt != null && d.CompanyId == Access.CompanyId)
            .OrderByDescending(d => d.AttemptedAt).Take(100)
            .Select(d => new HistoryRow("Email sent", d.AttemptedAt!.Value, null, "HRMS")).ToListAsync(ct);
        LastAnnouncementEmailAt = sent.FirstOrDefault()?.At;
        History = History.Concat(sent).OrderByDescending(entry => entry.At).Take(100).ToArray();
        Deliveries = await db.Set<CommunicationDelivery>().Where(d => d.ItemId == item.Id && d.CompanyId == Access.CompanyId)
            .GroupBy(d => d.State).ToDictionaryAsync(group => group.Key, group => group.Count(), ct);
    }

    private async Task<IReadOnlyList<CommunicationAudience>> LoadAudienceAsync(Guid itemId, CancellationToken ct) =>
        await db.Set<CommunicationAudience>().AsNoTracking().Where(a => a.ItemId == itemId && a.CompanyId == Access.CompanyId)
            .Include(a => a.Departments).ToListAsync(ct);

    public async Task<IActionResult> OnPostAcknowledgeAsync(string roleDashboard, string section, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, false, ct) is { } denied) return denied;
        if (Id is not { } id || !await communications.Visible(Access, Section, Now, false).AnyAsync(i => i.Id == id, ct) ||
            !await communications.AudienceAccounts(id).AnyAsync(a => a.CompanyId == Access.CompanyId && a.Id == Access.UserId, ct))
            return NotFound();

        await communications.MarkReadAsync(id, Access.UserId, false, ct);
        await db.Set<CommunicationRead>().Where(r => r.ItemId == id && r.UserId == Access.UserId && r.AcknowledgedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(r => r.AcknowledgedAt, Now), ct);
        if (Request.Headers.Accept == "application/json") return new NoContentResult();
        Area = "employee";
        return Back("Acknowledgement recorded.");
    }

    private void Record(CommunicationItem item, string action, int? count = null) => db.Add(new CommunicationHistory
    {
        ItemId = item.Id, Action = action, UserId = Access.UserId, At = Now, Count = count
    });

    private IActionResult Back(string message, bool error = false, Guid? id = null, bool edit = false, string? detailTab = null, bool toList = false)
    {
        if (error) Error = message;
        else Notice = message;
        var route = Routes(toList ? null : (id ?? Id));
        if (edit) route["edit"] = "true";
        if (detailTab != null) route["detailTab"] = detailTab;
        return RedirectToPage(route);
    }

    public async Task<IActionResult> OnGetPreviewAsync(string roleDashboard, string section, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, true, ct) is { } denied) return denied;
        if (!IsAnnouncements || Id is not { } id) return NotFound();

        var item = await communications.Visible(Access, Section, Now, false).AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == id && (row.EndsAt == null || row.EndsAt > Now), ct);
        if (item is null) return NotFound();

        Area = "employee";
        Item = item;
        Attachments = await db.Set<CommunicationFile>().AsNoTracking().Where(file => file.ItemId == id)
            .OrderByDescending(file => file.Main)
            .Select(file => new AttachmentRow(file.Id, file.Name, file.Main, file.Size)).ToListAsync(ct);
        CanAcknowledge = await communications.ActiveAccounts().AnyAsync(account =>
            account.CompanyId == Access.CompanyId && account.Id == Access.UserId, ct);
        if (CanAcknowledge && await db.Set<CommunicationRead>().AnyAsync(read =>
            read.ItemId == id && read.UserId == Access.UserId && read.AcknowledgedAt != null, ct))
            Acknowledged = new HashSet<Guid> { id };

        ViewData["AnnouncementPreview"] = true;
        return Partial("_AnnouncementPopup", (this, item, false));
    }

    public Task<IActionResult> OnPostReadAsync(string roleDashboard, string section, CancellationToken ct) =>
        OnGetReadAsync(roleDashboard, section, ct);

    public async Task<IActionResult> OnGetReadAsync(string roleDashboard, string section, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, false, ct) is { } denied) return denied;
        if (!IsAnnouncements || Id is not { } id ||
            !await communications.Visible(Access, Section, Now, false).AnyAsync(item => item.Id == id, ct))
            return NotFound();
        await communications.MarkReadAsync(id, Access.UserId, false, ct);
        return new NoContentResult();
    }

    public IActionResult OnPost() => BadRequest();

    public async Task<IActionResult> OnPostSaveAsync(string roleDashboard, string section, string intent, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, false, ct) is { } denied) return denied;
        if (!Manage || (Id.HasValue ? !Access.Permission.CanEdit : !Access.Permission.CanCreate)) return Forbid();
        if (intent is not ("draft" or "publish" or "update")) return BadRequest();

        var item = Id.HasValue ? await Owned(ct, true) : new CommunicationItem { CompanyId = Access.CompanyId, Kind = Section, CreatedAt = Now };
        if (item == null) return NotFound();
        var wasPublished = Id.HasValue && item.Phase == "Published";
        var publish = intent == "publish" || wasPublished;
        if (intent == "publish" && !wasPublished && !Access.Permission.CanApprove) return Forbid();
        if (Id.HasValue && Convert.ToBase64String(item.Version) != Input.Version)
            return Back("This item changed. Reload its latest version before saving.", true, edit: true);

        var options = await communications.AudienceAsync(Access, ct);
        var wholeCompanies = Input.CompanyIds.Where(id => id == Access.CompanyId).Distinct().ToArray();
        var departmentIds = Input.DepartmentIds.Distinct().ToArray();
        var departments = (await communications.DepartmentsAsync([Access.CompanyId], ct))
            .Where(d => departmentIds.Contains(d.Id)).ToArray();
        var individualIds = Input.RecipientUserIds.Distinct().ToArray();
        var individual = individualIds.Length > 0;
        var selectedAccounts = individual
            ? await communications.ActiveAccounts().Where(account =>
                account.CompanyId == Access.CompanyId && individualIds.Contains(account.Id)).ToListAsync(ct)
            : new List<CommunicationsService.Recipient>();
        var audience = individual ? [Access.CompanyId] : wholeCompanies.Concat(departments.Select(d => d.CompanyId)).Distinct().ToArray();

        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(Input.Title) ||
            !(IsAnnouncements ? CommunicationsService.Types : CommunicationsService.Categories).Contains(Input.Category))
            return await InputErrorAsync("Check the title, category and dates.", ct);
        var previousRecipients = item.IndividualRecipients.Select(recipient => recipient.UserId).ToHashSet();
        if (individual && (!IsAnnouncements || Input.CompanyIds.Length > 0 || departmentIds.Length > 0 ||
            (selectedAccounts.Count != individualIds.Length && !(wasPublished && previousRecipients.SetEquals(individualIds)))))
            return await InputErrorAsync("Select only available individual recipients in this company.", ct);
        if (wasPublished && (individual || previousRecipients.Count > 0) && !previousRecipients.SetEquals(individualIds))
            return await InputErrorAsync("Individual recipients cannot change after publication. Duplicate the announcement to select a new audience.", ct);
        if (audience.Length == 0 || audience.Any(id => !options.Any(option => option.Id == id)))
            return await InputErrorAsync(IsAnnouncements ? "Select the entire company, departments, or individual recipients."
                : "Select the entire company or at least one department.", ct);
        if (departments.Length != departmentIds.Length || departments.Any(d => wholeCompanies.Contains(d.CompanyId)))
            return await InputErrorAsync("Select either the whole company or its available departments.", ct);

        var audienceCount = individual ? selectedAccounts.Count :
            options.Where(o => wholeCompanies.Contains(o.Id)).Sum(o => o.Employees) + departments.Sum(d => d.Employees);
        if (publish && !wasPublished && Input.ConfirmedCount >= 0 && Input.ConfirmedCount != audienceCount)
            return await InputErrorAsync("The audience count changed. Review it and confirm publication again.", ct);

        DateTimeOffset? starts = wasPublished && item.StartsAt.HasValue && item.StartsAt <= Now ? item.StartsAt : Now;
        DateTimeOffset? ends = null;
        if (IsAnnouncements)
        {
            if (!wasPublished || item.StartsAt > Now)
                starts = Input.PublishLater ? ConvertLocal(Input.StartsAt) : Now;
            ends = ConvertLocal(Input.EndsAt);
            if (string.IsNullOrWhiteSpace(Input.Message) ||
                (Input.PublishLater && (!wasPublished || item.StartsAt > Now) && (starts == null || starts <= Now)) ||
                (Input.EndsAt.HasValue && (ends == null || ends <= starts)))
                return await InputErrorAsync("Enter a message and a valid publication and expiry schedule.", ct);
        }
        else if (!Input.EffectiveDate.HasValue)
        {
            return await InputErrorAsync("Enter an effective date.", ct);
        }

        string? resolvedReference = null;
        if (!IsAnnouncements)
        {
            resolvedReference = string.IsNullOrWhiteSpace(Input.Reference)
                ? await communications.NextCircularReferenceAsync(Access.CompanyId, Input.EffectiveDate!.Value.Year, ct)
                : Input.Reference.Trim();
        }

        var maxFiles = IsAnnouncements ? 8 : 9;
        var maxBatchBytes = (IsAnnouncements ? 36L : 40L) * 1024 * 1024;
        var uploadedInputs = new List<(IFormFile File, bool PreferMain)>();
        if (Input.MainPdf is { Length: > 0 }) uploadedInputs.Add((Input.MainPdf, true));
        if (Input.Files is { Count: > 0 })
        {
            foreach (var f in Input.Files.Where(f => f is { Length: > 0 }))
                uploadedInputs.Add((f, false));
        }

        var existingFiles = Id.HasValue
            ? await db.Set<CommunicationFile>().AsNoTracking()
                .Where(f => f.ItemId == item.Id)
                .OrderByDescending(f => f.Main)
                .ThenBy(f => f.Name)
                .Select(f => new { f.Id, f.Name, f.Main })
                .ToListAsync(ct)
            : [];
        var removeSet = (Input.RemovedFileIds ?? []).Distinct().ToHashSet();
        var fileIdsToDelete = existingFiles.Where(f => removeSet.Contains(f.Id)).Select(f => f.Id).ToList();
        var remainingFiles = existingFiles.Where(f => !removeSet.Contains(f.Id)).ToList();

        var files = new List<CommunicationFile>();
        try
        {
            if (uploadedInputs.Count > maxFiles || uploadedInputs.Sum(f => f.File.Length) > maxBatchBytes)
                return await InputErrorAsync($"Upload up to {maxFiles} files and keep each upload under {(IsAnnouncements ? 36 : 40)} MB.", ct);
            foreach (var (uploadFile, preferMain) in uploadedInputs)
                files.Add(await ReadFileAsync(item.Id, uploadFile, preferMain, allowLargerPdf: !IsAnnouncements, ct));
        }
        catch (InvalidDataException ex) { return await InputErrorAsync(ex.Message, ct); }

        if (remainingFiles.Count + files.Count > maxFiles)
            return await InputErrorAsync($"Each {(IsAnnouncements ? "announcement" : "circular")} supports up to {maxFiles} files.", ct);

        if (!IsAnnouncements && publish && remainingFiles.Count + files.Count == 0)
            return await InputErrorAsync("Upload at least one file before publishing this circular.", ct);

        foreach (var deleteId in fileIdsToDelete)
            db.Remove(new CommunicationFile { Id = deleteId });

        // Ensure Circulars always have one primary preview file (preferring PDF, then image, then first file).
        if (!IsAnnouncements)
        {
            var explicitMain = files.FirstOrDefault(f => f.Main);
            if (explicitMain is not null)
            {
                foreach (var rf in remainingFiles.Where(f => f.Main))
                {
                    var stub = new CommunicationFile { Id = rf.Id, Main = false };
                    db.Attach(stub).Property(x => x.Main).IsModified = true;
                }
                foreach (var f in files) f.Main = ReferenceEquals(f, explicitMain);
            }
            else if (!remainingFiles.Any(f => f.Main) && !files.Any(f => f.Main) && remainingFiles.Count + files.Count > 0)
            {
                var preferredExisting = remainingFiles.FirstOrDefault(f => CommunicationsService.IsPdfFile(f.Name))
                    ?? remainingFiles.FirstOrDefault(f => CommunicationsService.IsImageFile(f.Name));
                var preferredNew = files.FirstOrDefault(f => CommunicationsService.IsPdfFile(f.Name))
                    ?? files.FirstOrDefault(f => CommunicationsService.IsImageFile(f.Name));

                if (preferredExisting is not null && CommunicationsService.IsPdfFile(preferredExisting.Name))
                {
                    var stub = new CommunicationFile { Id = preferredExisting.Id, Main = true };
                    db.Attach(stub).Property(x => x.Main).IsModified = true;
                }
                else if (preferredNew is not null && CommunicationsService.IsPdfFile(preferredNew.Name))
                {
                    preferredNew.Main = true;
                }
                else if (preferredExisting is not null)
                {
                    var stub = new CommunicationFile { Id = preferredExisting.Id, Main = true };
                    db.Attach(stub).Property(x => x.Main).IsModified = true;
                }
                else if (preferredNew is not null)
                {
                    preferredNew.Main = true;
                }
                else if (remainingFiles.Count > 0)
                {
                    var stub = new CommunicationFile { Id = remainingFiles[0].Id, Main = true };
                    db.Attach(stub).Property(x => x.Main).IsModified = true;
                }
                else
                {
                    files[0].Main = true;
                }
            }
        }

        if (!Id.HasValue) db.Add(item);
        item.UpdatedAt = Now;
        item.Title = Input.Title.Trim();
        item.Message = Input.Message?.Trim() ?? "";
        item.Category = Input.Category;
        item.Reference = resolvedReference;
        item.EffectiveDate = IsAnnouncements ? null : Input.EffectiveDate;
        item.CircularId = null;
        item.StartsAt = IsAnnouncements && !Input.PublishLater && !publish ? null : starts;
        item.EndsAt = ends;

        // Older HRMS builds interpret an empty department list as company-wide.
        // Store individual assignments separately so those builds cannot expose them.
        var groupAudience = individual ? Array.Empty<long>() : audience;
        foreach (var existing in item.Audience.Where(a => !groupAudience.Contains(a.CompanyId)).ToArray()) db.Remove(existing);
        foreach (var company in groupAudience)
        {
            var target = item.Audience.SingleOrDefault(a => a.CompanyId == company);
            if (target == null)
            {
                target = new CommunicationAudience { ItemId = item.Id, CompanyId = company };
                item.Audience.Add(target);
            }

            var selected = departments.Where(d => d.CompanyId == company).Select(d => d.Id).ToHashSet();
            foreach (var existing in target.Departments.Where(d => !selected.Contains(d.DepartmentId)).ToArray())
                db.Remove(existing);
            foreach (var department in selected.Where(id => !target.Departments.Any(d => d.DepartmentId == id)))
                target.Departments.Add(new CommunicationAudienceDepartment { DepartmentId = department });

        }

        foreach (var existing in item.IndividualRecipients.Where(r => !individualIds.Contains(r.UserId)).ToArray())
            db.Remove(existing);
        foreach (var userId in individualIds.Where(id => !previousRecipients.Contains(id)))
            item.IndividualRecipients.Add(new CommunicationAudienceRecipient { CompanyId = Access.CompanyId, UserId = userId });

        db.AddRange(files);
        if (publish && !wasPublished)
        {
            item.Phase = "Published";
            item.PublishedAt = Now;
        }

        var action = wasPublished
            ? "Updated"
            : publish
                ? (starts > Now ? "Scheduled" : "Published")
                : "Draft saved";
        Record(item, action, publish && !wasPublished ? audienceCount : null);

        if (publish && !wasPublished && IsAnnouncements && Input.SendEmail && MailReady)
        {
            var recipients = individual ? selectedAccounts.Where(recipient => recipient.Email != "").ToList() :
                await communications.ActiveAccounts()
                    .Where(recipient => recipient.CompanyId == Access.CompanyId && recipient.Email != "" &&
                        (wholeCompanies.Contains(recipient.CompanyId) || departmentIds.Contains(recipient.DepartmentId)))
                    .ToListAsync(ct);
            await QueueEmailAsync(item, recipients, AnnouncementLink(item.Id), ct);
        }

        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Back("This item changed. Review its latest version before saving.", true, edit: Id.HasValue); }

        if (publish && IsAnnouncements && item.StartsAt <= Now && (item.EndsAt == null || item.EndsAt > Now))
            await communications.NotifyAudienceAsync(item, ct);

        return Back(action, id: item.Id);
    }

    private async Task<IActionResult> InputErrorAsync(string message, CancellationToken ct)
    {
        var input = Input;
        Edit = Id.HasValue;
        var result = await OnGetAsync(Definition.Slug, Section, ct);
        input.MainOnFile = Input.MainOnFile;
        Input = input;
        Error = message;
        OpenWizard = true;
        return result;
    }

    private DateTimeOffset? ConvertLocal(DateTime? local)
    {
        if (local is null) return null;
        var value = DateTime.SpecifyKind(local.Value, DateTimeKind.Unspecified);
        return Zone.IsInvalidTime(value) || Zone.IsAmbiguousTime(value) ? null : new DateTimeOffset(value, Zone.GetUtcOffset(value));
    }

    private static async Task<CommunicationFile> ReadFileAsync(Guid itemId, IFormFile file, bool main, bool allowLargerPdf, CancellationToken ct)
    {
        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        var extension = Path.GetExtension(name).ToLowerInvariant();
        var maxBytes = (allowLargerPdf && extension == ".pdf" ? 20L : 10L) * 1024 * 1024;
        if (file.Length <= 0 || file.Length > maxBytes || name.Length is 0 or > 180 || name.Any(char.IsControl) ||
            !CommunicationsService.AllowedFileExtensions.Contains(extension))
            throw new InvalidDataException(allowLargerPdf && extension == ".pdf"
                ? "Choose a PDF up to 20 MB."
                : "Choose a supported PDF, Office, image (PNG, JPG, WebP, GIF), or text file up to 10 MB.");
        using var stream = new MemoryStream();
        await file.CopyToAsync(stream, ct);
        var content = stream.ToArray();
        if (extension == ".pdf" && !content.AsSpan().StartsWith("%PDF-"u8))
            throw new InvalidDataException("The uploaded PDF is invalid.");
        if (extension == ".png" && !(content.Length >= 8 && content[0] == 0x89 && content[1] == 0x50 && content[2] == 0x4E && content[3] == 0x47))
            throw new InvalidDataException("The uploaded PNG image is invalid.");
        if (extension is ".jpg" or ".jpeg" && !(content.Length >= 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF))
            throw new InvalidDataException("The uploaded JPEG image is invalid.");
        if (extension == ".webp" && !(content.Length >= 12 && content[0] == (byte)'R' && content[1] == (byte)'I' && content[2] == (byte)'F' && content[3] == (byte)'F' &&
            content[8] == (byte)'W' && content[9] == (byte)'E' && content[10] == (byte)'B' && content[11] == (byte)'P'))
            throw new InvalidDataException("The uploaded WebP image is invalid.");
        if (extension == ".gif" && !(content.Length >= 6 && content[0] == (byte)'G' && content[1] == (byte)'I' && content[2] == (byte)'F'))
            throw new InvalidDataException("The uploaded GIF image is invalid.");
        return new CommunicationFile { ItemId = itemId, Name = name, Main = main, Size = content.Length, Content = content };
    }

    private Task<CommunicationItem?> Owned(CancellationToken ct, bool audience = false)
    {
        var query = db.Set<CommunicationItem>().AsQueryable();
        if (audience) query = query.Include(i => i.Audience).ThenInclude(a => a.Departments)
            .Include(i => i.IndividualRecipients);
        return query.SingleOrDefaultAsync(i => i.Id == Id && i.CompanyId == Access.CompanyId && i.Kind == Section, ct);
    }

    public async Task<IActionResult> OnGetFileAsync(string roleDashboard, string section, Guid file, bool inline, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, false, ct) is { } denied) return denied;
        var allowed = communications.Visible(Access, Section, Now, Manage);
        var document = await db.Set<CommunicationFile>().AsNoTracking()
            .SingleOrDefaultAsync(f => f.Id == file && f.ItemId == Id && allowed.Any(i => i.Id == f.ItemId), ct);
        if (document == null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (inline && CommunicationsService.InlineContentType(document.Name) is { } mime)
        {
            if (CommunicationsService.IsPdfFile(document.Name))
                Response.Headers["Content-Security-Policy"] = "frame-ancestors 'self'";
            else if (CommunicationsService.IsTextFile(document.Name))
                Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'self'";
            return new FileContentResult(document.Content, mime) { EnableRangeProcessing = true };
        }
        return new FileContentResult(document.Content, "application/octet-stream") { FileDownloadName = document.Name, EnableRangeProcessing = true };
    }

    public async Task<IActionResult> OnPostDismissAsync(string roleDashboard, string section, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, false, ct) is { } denied) return denied;
        if (!IsAnnouncements || Id == null || !await communications.Visible(Access, Section, Now, false).AnyAsync(i => i.Id == Id, ct))
            return NotFound();
        await communications.MarkReadAsync(Id.Value, Access.UserId, true, ct);
        return RedirectToPage("/Dashboard/Role", new { roleDashboard = Definition.Slug });
    }

    public async Task<IActionResult> OnPostCommandAsync(string roleDashboard, string section, string command, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, false, ct) is { } denied) return denied;
        var item = await Owned(ct, true);
        if (item == null || !Manage) return NotFound();
        switch (command)
        {
            case "delete" when Access.Permission.CanDelete:
                await communications.DeleteItemAsync(item, ct);
                return Back(IsAnnouncements ? "Announcement deleted." : "Circular deleted.", toList: true);
            case "expire" when Access.Permission.CanApprove && IsAnnouncements && Status(item) == "Active":
                item.EndsAt = Now; Record(item, "Expired early"); break;
            case "duplicate" when Access.Permission.CanCreate && IsAnnouncements:
                var copy = new CommunicationItem
                {
                    CompanyId = item.CompanyId, Kind = item.Kind, Title = item.Title, Message = item.Message,
                    Category = item.Category, CreatedAt = Now
                };
                foreach (var target in item.Audience.Where(a => a.CompanyId == Access.CompanyId))
                    copy.Audience.Add(new CommunicationAudience
                    {
                        ItemId = copy.Id, CompanyId = target.CompanyId,
                        Departments = target.Departments.Select(d => new CommunicationAudienceDepartment
                        {
                            DepartmentId = d.DepartmentId
                        }).ToList()
                    });
                foreach (var recipient in item.IndividualRecipients.Where(r => r.CompanyId == Access.CompanyId))
                    copy.IndividualRecipients.Add(new CommunicationAudienceRecipient { CompanyId = recipient.CompanyId, UserId = recipient.UserId });
                var sourceFiles = await db.Set<CommunicationFile>().AsNoTracking()
                    .Where(f => f.ItemId == item.Id).ToListAsync(ct);
                foreach (var srcFile in sourceFiles)
                {
                    db.Add(new CommunicationFile
                    {
                        ItemId = copy.Id, Name = srcFile.Name, Main = srcFile.Main, Size = srcFile.Size, Content = srcFile.Content
                    });
                }
                db.Add(copy); Record(copy, "Draft duplicated"); await db.SaveChangesAsync(ct);
                return Back("Draft duplicated.", id: copy.Id, edit: Access.Permission.CanEdit);
            default: return Forbid();
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Back("The item changed. Review its current status.", true); }
        return Back("Announcement expired.");
    }

    private string AnnouncementLink(Guid itemId)
    {
        var route = Url.Page("/Dashboard/Communications", new
        {
            roleDashboard = Definition.Slug, section = CommunicationsService.Announcements, id = itemId, workspace = "employee"
        });
        if (route == null) return "";
        if (PublicBaseUri is { } root)
            return new Uri(root, route).AbsoluteUri;
        if (hostEnvironment?.IsDevelopment() == true && Request?.Host.HasValue == true)
            return $"{Request.Scheme}://{Request.Host}{route}";
        return "";
    }

    private async Task QueueEmailAsync(CommunicationItem item, IReadOnlyCollection<CommunicationsService.Recipient> recipients, string link, CancellationToken ct)
    {
        if (recipients.Count == 0) return;
        var userIds = recipients.Select(r => r.Id).ToArray();
        // Remove any prior Failed/Skipped rows for these users so retries succeed cleanly against UNIQUE(ItemId, UserId)
        var retryable = await db.Set<CommunicationDelivery>()
            .Where(d => d.ItemId == item.Id && userIds.Contains(d.UserId) && (d.State == "Failed" || d.State == "Skipped"))
            .ToListAsync(ct);
        if (retryable.Count > 0) db.RemoveRange(retryable);

        db.AddRange(recipients.Select(recipient => new CommunicationDelivery
        {
            ItemId = item.Id, UserId = recipient.Id, CompanyId = recipient.CompanyId,
            Address = recipient.Email, Link = link.Length <= 500 ? link : ""
        }));
        Record(item, "Bulk email queued", recipients.Count);
    }

    public async Task<IActionResult> OnPostEmailAsync(string roleDashboard, string section, bool test, int count, long[]? recipientIds, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, false, ct) is { } denied) return denied;
        if (!IsAnnouncements || !Manage || !Access.Permission.CanApprove) return Forbid();
        var item = await Owned(ct, true);
        if (item == null || Status(item) != "Active") return NotFound();
        if (!MailReady) return Back("Email delivery is disabled in the HRMS server settings.", true);
        var link = AnnouncementLink(item.Id);
        if (link.Length > 500) return Back("The configured HRMS link is too long.", true);
        if (test)
        {
            var address = await db.Users.Where(u => u.Id == Access.UserId && u.IsActive && u.DeletedAt == null).Select(u => u.Email).SingleOrDefaultAsync(ct);
            if (string.IsNullOrWhiteSpace(address)) return Back("Your account has no email address.", true);
            try
            {
                var mail = await communications.BuildEmailAsync(item, address, Access.CompanyId, link, test: true, ct: ct);
                await email.SendAsync(mail, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                HttpContext.RequestServices.GetService<ILogger<CommunicationsModel>>()
                    ?.LogWarning("Announcement test email failed for {ItemId} ({ErrorType})", item.Id, ex.GetType().Name);
                return Back("The test email could not be sent. Check company email settings.", true);
            }
            Record(item, "Test email sent", 1); await db.SaveChangesAsync(ct);
            return Back("Test email sent to your account.");
        }

        var recipients = await communications.Recipients(item.Id).Where(r => r.CompanyId == Access.CompanyId).ToListAsync(ct);
        if (recipients.Count == 0 || recipients.Count != count ||
            (recipientIds is { Length: > 0 } && !recipientIds.ToHashSet().SetEquals(recipients.Select(r => r.Id))))
            return Back("The recipient count changed. Confirm the current count before sending.", true);
        await QueueEmailAsync(item, recipients, link, ct);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        { return Back("A send was already queued. Review the updated delivery history.", true); }
        return Back($"Queued {recipients.Count} emails.");
    }

    public async Task<IActionResult> OnPostRemindAsync(string roleDashboard, string section, long? employee, int count, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, false, ct) is { } denied) return denied;
        if (!IsAnnouncements || !Manage || !Access.Permission.CanApprove) return Forbid();
        var item = await Owned(ct, true);
        if (item == null || Status(item) != "Active") return NotFound();
        if (!MailReady) return Back("Email delivery is disabled in the HRMS server settings.", true);

        var pending = await communications.AudienceAccounts(item.Id)
            .Where(a => a.CompanyId == Access.CompanyId && (employee == null || a.Id == employee) && a.Email != "" &&
                !db.Set<CommunicationRead>().Any(r => r.ItemId == item.Id && r.UserId == a.Id && r.AcknowledgedAt != null))
            .ToListAsync(ct);
        if (pending.Count == 0 || pending.Count != count)
            return Back("The pending list changed. Review it before sending reminders.", true, detailTab: "ack");

        var link = AnnouncementLink(item.Id);
        var assets = await communications.PrepareEmailAssetsAsync(item, Access.CompanyId, ct);
        var sent = 0;
        foreach (var recipient in pending)
        {
            try
            {
                var mail = CommunicationsService.BuildEmail(item, recipient.Email, recipient.CompanyId, link, assets, reminder: true);
                await email.SendAsync(mail, ct);
                sent++;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                HttpContext.RequestServices.GetRequiredService<ILogger<CommunicationsModel>>()
                    .LogWarning("Announcement reminder failed for {ItemId} ({ErrorType})", item.Id, ex.GetType().Name);
            }
        }
        if (sent > 0)
        {
            Record(item, "Acknowledgement reminders sent", sent);
            await db.SaveChangesAsync(ct);
        }
        return sent == pending.Count
            ? Back($"Sent {sent} acknowledgement reminder{(sent == 1 ? "" : "s")}.", detailTab: "ack")
            : Back($"Sent {sent} of {pending.Count} reminders. Check company email settings for the failed deliveries.", true, detailTab: "ack");
    }

    public async Task<IActionResult> OnPostTemplateAsync(string roleDashboard, string section, Guid? templateId,
        string action, string name, string title, string message, string category, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, false, ct) is { } denied) return denied;
        if (!IsAnnouncements || !await communications.CanManageTemplatesAsync(Access, ct)) return Forbid();
        Area = "templates";
        var template = templateId.HasValue ? await db.Set<CommunicationTemplate>().FindAsync([templateId.Value], ct) : new CommunicationTemplate();
        if (template == null) return NotFound();
        if (templateId.HasValue && action == "toggle") template.Disabled = !template.Disabled;
        else if (templateId.HasValue && action == "duplicate")
            db.Add(new CommunicationTemplate { Name = (template.Name + " copy")[..Math.Min(template.Name.Length + 5, 100)],
                Title = template.Title, Message = template.Message, Category = template.Category });
        else if (action == "save")
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 100 || title?.Length > 180 || message?.Length > 12000 ||
                !CommunicationsService.Types.Contains(category)) return Back("Check the template fields.", true);
            template.Name = name.Trim(); template.Title = title?.Trim() ?? "";
            template.Message = message?.Trim() ?? ""; template.Category = category;
            if (!templateId.HasValue) db.Add(template);
        }
        else return BadRequest();
        await db.SaveChangesAsync(ct);
        return Back("Template updated.");
    }
}
