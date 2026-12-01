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
public sealed class CommunicationsModel(HrmsDbContext db, INavigationPermissionService navigation,
    CommunicationsService communications, ICompanyTimeService companyTime, IHrmsEmailSender email,
    IOptions<NotificationOptions> notifications) : PageModel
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
    public IReadOnlyList<CommunicationAudience> Audience { get; private set; } = [];
    public bool CanAcknowledge { get; private set; }
    public IReadOnlySet<Guid> Acknowledged { get; private set; } = new HashSet<Guid>();
    public IReadOnlyList<AcknowledgementRow> Acknowledgements { get; private set; } = [];
    public bool PublishedForReading(CommunicationItem item) => item.Phase == "Published" && item.StartsAt <= Now;

    public IReadOnlyList<CommunicationCompany> Companies { get; private set; } = [];
    public IReadOnlyList<CommunicationTemplate> Templates { get; private set; } = [];
    public IReadOnlyList<HistoryRow> History { get; private set; } = [];
    public IReadOnlyList<AttachmentRow> Attachments { get; private set; } = [];
    public IReadOnlyDictionary<Guid, int> AttachmentCounts { get; private set; } = new Dictionary<Guid, int>();
    public IReadOnlyDictionary<string, int> Deliveries { get; private set; } = new Dictionary<string, int>();
    public IReadOnlyList<CommunicationItem> LinkableCirculars { get; private set; } = [];
    public CommunicationItem? Item { get; private set; }
    public CommunicationItem? Related { get; private set; }
    public int RecipientCount => ManualRecipients.Count;
    public int AudienceAccountCount { get; private set; }
    public IReadOnlyList<CommunicationsService.Recipient> ManualRecipients { get; private set; } = [];
    public string? AnnouncementCompanyLogo { get; private set; }
    public string? AnnouncementSenderAddress { get; private set; }
    public int EligibleEmailCount { get; private set; }
    public DateTimeOffset? LastAnnouncementEmailAt { get; private set; }
    public bool CanSendAnnouncementMail { get; private set; }
    public bool OpenWizard { get; private set; }
    public bool MailReady => notifications.Value.EmailDeliveryEnabled;
    public bool HasPublicAnnouncementLink => PublicBaseUri is not null;
    private Uri? PublicBaseUri => Uri.TryCreate(notifications.Value.PublicBaseUrl, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo) ? uri : null;

    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty(Name = "workspace", SupportsGet = true)] public string? Area { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? Filter { get; set; }
    [BindProperty(SupportsGet = true)] public string? Category { get; set; }
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }
    [BindProperty(SupportsGet = true)] public string? View { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? Circular { get; set; }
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
        public Guid? CircularId { get; set; }
        public long[] CompanyIds { get; set; } = [];
        public long[] DepartmentIds { get; set; } = [];
        public bool PublishLater { get; set; }
        public DateTime? StartsAt { get; set; }
        public DateTime? EndsAt { get; set; }
        public IFormFile? MainPdf { get; set; }
        public List<IFormFile> Files { get; set; } = [];
        public bool CreateAnnouncement { get; set; }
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
    public string Tone(string value) => value switch
    {
        "Urgent" or "Expired" => "overdue", "Important" or "Scheduled" or "Expiring soon" => "soon",
        "Active" or "Published" or "Published this year" => "complete", "Archived" or "Draft" or "Drafts" => "neutral", _ => "active"
    };
    public string Icon(string value) => value switch
    {
        "Urgent" or "Expired" or "Expiring soon" => "overdue", "Scheduled" => "calendar",
        "Active" or "Published" or "Published this year" => "met", "Draft" or "Drafts" => "draft", "Archived" => "archived", _ => "info"
    };
    public string[] Tiles => IsAnnouncements
        ? ["Active", "Scheduled", "Draft", "Expiring soon"]
        : ["Published this year", "Drafts", "Archived", "New this month"];
    public string[] Chips => IsAnnouncements
        ? ["All", "Draft", "Scheduled", "Active", "Expired"]
        : ["All", "Draft", "Published", "Archived"];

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
            Templates = await db.Set<CommunicationTemplate>().OrderBy(t => t.Name).ToListAsync(ct);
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
            if (Edit && (Item.Phase != "Draft" || !Access.Permission.CanEdit || !Manage)) return Forbid();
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
                Templates = await db.Set<CommunicationTemplate>().Where(t => !t.Disabled).OrderBy(t => t.Name).ToListAsync(ct);
                var circularAccess = await communications.AccessAsync(User, CommunicationsService.Circulars, ct);
                if (circularAccess != null)
                    LinkableCirculars = await communications.Visible(circularAccess, CommunicationsService.Circulars, Now, circularAccess.CanManage)
                        .Where(i => i.CompanyId == Access.CompanyId && i.Phase == "Published" && i.StartsAt <= Now)
                        .OrderByDescending(i => i.CreatedAt).ToListAsync(ct);
            }
        }

        if (!Manage && IsAnnouncements) Filter = Filter == "Past" ? "Past" : "Active";
        var term = Search?.Trim();
        Items = catalog.Where(i => MatchesFilter(i, Filter)
            && (string.IsNullOrEmpty(Category) || i.Category == Category)
            && (!Year.HasValue || LibraryDate(i).Year == Year)
            && (string.IsNullOrEmpty(term) || i.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                i.Reference?.Contains(term, StringComparison.OrdinalIgnoreCase) == true)).ToArray();
        var ids = Items.Select(i => i.Id).ToArray();
        if (!Manage && IsAnnouncements && Items.Any(item => item.CircularId.HasValue) &&
            await communications.AccessAsync(User, CommunicationsService.Circulars, ct) is { } circularAccessForReader)
        {
            var linkedIds = Items.Select(item => item.CircularId).Distinct().ToArray();
            LinkableCirculars = await communications.Visible(circularAccessForReader, CommunicationsService.Circulars, Now, false)
                .Where(item => linkedIds.Contains(item.Id)).ToListAsync(ct);
        }
        Read = (await db.Set<CommunicationRead>().Where(r => r.UserId == Access.UserId && ids.Contains(r.ItemId))
            .Select(r => r.ItemId).ToListAsync(ct)).ToHashSet();
        if (!Manage)
        {
            CanAcknowledge = await communications.ActiveAccounts().AnyAsync(account =>
                account.CompanyId == Access.CompanyId && account.Id == Access.UserId, ct);
            var acknowledgmentIds = Id is { } detailId ? ids.Append(detailId).ToArray() : ids;
            Acknowledged = (await db.Set<CommunicationRead>().Where(r => r.UserId == Access.UserId &&
                r.AcknowledgedAt != null && acknowledgmentIds.Contains(r.ItemId)).Select(r => r.ItemId).ToListAsync(ct)).ToHashSet();
        }
        if (!IsAnnouncements)
            AttachmentCounts = await db.Set<CommunicationFile>().Where(f => !f.Main && ids.Contains(f.ItemId))
                .GroupBy(f => f.ItemId).ToDictionaryAsync(group => group.Key, group => group.Count(), ct);

        var linkedCircular = LinkableCirculars.SingleOrDefault(i => i.Id == Circular)?.Id;
        var editorAudience = Audience;
        if (Manage && Item == null && linkedCircular is { } circularId)
            editorAudience = await LoadAudienceAsync(circularId, ct);

        Input = new()
        {
            Category = Item?.Category ?? (IsAnnouncements ? "Info" : "General"), Title = Item?.Title ?? "",
            Message = Item?.Message, Reference = Item?.Reference, EffectiveDate = Item?.EffectiveDate ?? Today,
            CompanyIds = Item == null && linkedCircular == null ? [Access.CompanyId] :
                editorAudience.Where(a => a.Departments.Count == 0).Select(a => a.CompanyId).ToArray(),
            DepartmentIds = editorAudience.SelectMany(a => a.Departments).Select(d => d.DepartmentId).ToArray(),
            CircularId = Item?.CircularId ?? linkedCircular,
            PublishLater = Item?.StartsAt > Now, StartsAt = Item?.StartsAt is { } start ? DisplayDate(start).DateTime : null,
            EndsAt = Item?.EndsAt is { } end ? DisplayDate(end).DateTime : null,
            MainOnFile = Attachments.Any(f => f.Main), Version = Item is null ? null : Convert.ToBase64String(Item.Version)
        };
        OpenWizard |= Circular.HasValue && Input.CircularId.HasValue && Manage && Access.Permission.CanCreate;
        return Page();
    }

    private async Task LoadDetailAsync(CommunicationItem item, CancellationToken ct)
    {
        var counterpart = await communications.AccessAsync(User,
            IsAnnouncements ? CommunicationsService.Circulars : CommunicationsService.Announcements, ct);
        if (counterpart != null)
        {
            var related = communications.Visible(counterpart, IsAnnouncements ? CommunicationsService.Circulars : CommunicationsService.Announcements, Now, false);
            Related = IsAnnouncements
                ? await related.FirstOrDefaultAsync(i => i.Id == item.CircularId, ct)
                : await related.Where(i => i.CircularId == item.Id).OrderByDescending(i => i.StartsAt).FirstOrDefaultAsync(ct);
        }
        if (!Manage) return;
        Audience = await LoadAudienceAsync(item.Id, ct);
        var allowed = (await communications.AudienceAsync(Access, ct)).Select(company => company.Id).ToArray();
        if (item.PublishedAt.HasValue && item.StartsAt <= Now)
        {
            Acknowledgements = await (
                from account in communications.AudienceAccounts(item.Id)
                join company in db.Companies on account.CompanyId equals company.Id
                join read in db.Set<CommunicationRead>().Where(r => r.ItemId == item.Id)
                    on account.Id equals read.UserId into reads
                from read in reads.DefaultIfEmpty()
                where allowed.Contains(account.CompanyId)
                orderby company.CompanyName, account.Name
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
        AudienceAccountCount = item.PublishedAt.HasValue && item.StartsAt <= Now ? Acknowledgements.Count :
            await communications.AudienceAccounts(item.Id).CountAsync(a => allowed.Contains(a.CompanyId), ct);
        CanSendAnnouncementMail = MailReady && Access.Permission.CanApprove && Status(item) == "Active" &&
            Audience.All(a => allowed.Contains(a.CompanyId));
        EligibleEmailCount = await communications.AudienceAccounts(item.Id)
            .CountAsync(a => allowed.Contains(a.CompanyId) && a.Email != "", ct);
        ManualRecipients = await communications.Recipients(item.Id).Where(r => allowed.Contains(r.CompanyId))
            .OrderBy(r => r.Name).ThenBy(r => r.Id).ToListAsync(ct);
        AnnouncementCompanyLogo = ProfileImageService.SafeSource(await db.Companies.Where(c => c.Id == item.CompanyId && c.DeletedAt == null)
            .Select(c => c.LogoUrl).SingleOrDefaultAsync(ct));
        var settings = HttpContext.RequestServices.GetService<ICompanyEmailSettingsService>();
        if (settings != null && await settings.ResolveEffectiveAsync(item.CompanyId, ct: ct) is { } sender)
            AnnouncementSenderAddress = sender.FromEmail;
        var sent = await db.Set<CommunicationDelivery>().Where(d => d.ItemId == item.Id && d.State == "Sent" &&
                d.AttemptedAt != null && allowed.Contains(d.CompanyId))
            .OrderByDescending(d => d.AttemptedAt).Take(100)
            .Select(d => new HistoryRow("Email sent", d.AttemptedAt!.Value, null, "HRMS")).ToListAsync(ct);
        LastAnnouncementEmailAt = sent.FirstOrDefault()?.At;
        History = History.Concat(sent).OrderByDescending(entry => entry.At).Take(100).ToArray();
        Deliveries = await db.Set<CommunicationDelivery>().Where(d => d.ItemId == item.Id)
            .Where(d => allowed.Contains(d.CompanyId)).GroupBy(d => d.State).ToDictionaryAsync(group => group.Key, group => group.Count(), ct);
    }

    private async Task<IReadOnlyList<CommunicationAudience>> LoadAudienceAsync(Guid itemId, CancellationToken ct) =>
        await db.Set<CommunicationAudience>().AsNoTracking().Where(a => a.ItemId == itemId)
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
        Area = "employee";
        return Back("Acknowledgement recorded.");
    }

    private void Record(CommunicationItem item, string action, int? count = null) => db.Add(new CommunicationHistory
    {
        ItemId = item.Id, Action = action, UserId = Access.UserId, At = Now, Count = count
    });

    private IActionResult Back(string message, bool error = false, Guid? id = null, bool edit = false, string? detailTab = null)
    {
        if (error) Error = message;
        else Notice = message;
        var route = Routes(id ?? Id);
        if (edit) route["edit"] = "true";
        if (detailTab != null) route["detailTab"] = detailTab;
        return RedirectToPage(route);
    }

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
        if (intent is not ("draft" or "publish")) return BadRequest();
        bool publish = intent == "publish";
        if (publish && !Access.Permission.CanApprove) return Forbid();
        var item = Id.HasValue ? await Owned(ct, true) : new CommunicationItem { CompanyId = Access.CompanyId, Kind = Section, CreatedAt = Now };
        if (item == null || item.Phase != "Draft") return NotFound();
        if (Id.HasValue && Convert.ToBase64String(item.Version) != Input.Version)
            return Back("This draft changed. Reload its latest version before saving.", true, edit: true);

        var options = await communications.AudienceAsync(Access, ct);
        var wholeCompanies = Input.CompanyIds.Distinct().ToArray();
        var departmentIds = Input.DepartmentIds.Distinct().ToArray();
        var departments = (await communications.DepartmentsAsync(options.Select(o => o.Id).ToArray(), ct))
            .Where(d => departmentIds.Contains(d.Id)).ToArray();
        var audience = wholeCompanies.Concat(departments.Select(d => d.CompanyId)).Distinct().ToArray();
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(Input.Title) ||
            !(IsAnnouncements ? CommunicationsService.Types : CommunicationsService.Categories).Contains(Input.Category))
            return await InputErrorAsync("Check the title, category and dates.", ct);
        if (audience.Length == 0 || audience.Any(id => !options.Any(option => option.Id == id)))
            return await InputErrorAsync("Select an available company audience.", ct);
        if (departments.Length != departmentIds.Length || departments.Any(d => wholeCompanies.Contains(d.CompanyId)))
            return await InputErrorAsync("Select either the whole company or its available departments.", ct);
        var audienceCount = options.Where(o => wholeCompanies.Contains(o.Id)).Sum(o => o.Employees) + departments.Sum(d => d.Employees);
        if (publish && Input.ConfirmedCount != audienceCount)
            return await InputErrorAsync("The audience count changed. Review it and confirm publication again.", ct);

        DateTimeOffset? starts = Now;
        DateTimeOffset? ends = null;
        if (IsAnnouncements)
        {
            starts = Input.PublishLater ? ConvertLocal(Input.StartsAt) : Now;
            ends = ConvertLocal(Input.EndsAt);
            if (string.IsNullOrWhiteSpace(Input.Message) || (Input.PublishLater && (starts == null || starts <= Now)) ||
                (Input.EndsAt.HasValue && (ends == null || ends <= starts)))
                return await InputErrorAsync("Enter a message and a valid publication and expiry schedule.", ct);
            if (Input.CircularId is { } linked)
            {
                var circularAccess = await communications.AccessAsync(User, CommunicationsService.Circulars, ct);
                if (circularAccess == null || !await communications.Visible(circularAccess, CommunicationsService.Circulars, Now, circularAccess.CanManage)
                    .AnyAsync(i => i.Id == linked && i.CompanyId == Access.CompanyId && i.Phase == "Published" && i.StartsAt <= Now, ct))
                    return await InputErrorAsync("Choose an available published circular.", ct);

                var circularAudience = await LoadAudienceAsync(linked, ct);
                var coversAnnouncement = audience.All(companyId => circularAudience.Any(target => target.CompanyId == companyId &&
                    (target.Departments.Count == 0 || (!wholeCompanies.Contains(companyId) &&
                        departments.Where(d => d.CompanyId == companyId)
                            .All(d => target.Departments.Any(covered => covered.DepartmentId == d.Id))))));
                if (!coversAnnouncement)
                    return await InputErrorAsync("The linked circular must be published for the entire announcement audience.", ct);
            }
        }
        else if (string.IsNullOrWhiteSpace(Input.Reference) || !Input.EffectiveDate.HasValue)
            return await InputErrorAsync("Enter a circular reference and effective date.", ct);

        var files = new List<CommunicationFile>();
        if (!IsAnnouncements)
        {
            try
            {
                if (Input.Files.Count > 8 || Input.Files.Sum(f => f.Length) + (Input.MainPdf?.Length ?? 0) > 36 * 1024 * 1024)
                    return await InputErrorAsync("Upload up to eight attachments and keep the upload under 36 MB.", ct);
                if (Input.MainPdf != null) files.Add(await ReadFileAsync(item.Id, Input.MainPdf, true, ct));
                foreach (var file in Input.Files) files.Add(await ReadFileAsync(item.Id, file, false, ct));
            }
            catch (InvalidDataException ex) { return await InputErrorAsync(ex.Message, ct); }
            if (publish && !files.Any(f => f.Main) && !await db.Set<CommunicationFile>().AnyAsync(f => f.ItemId == item.Id && f.Main, ct))
                return await InputErrorAsync("Upload the main PDF before publishing.", ct);
            var previousCount = await db.Set<CommunicationFile>().CountAsync(f => f.ItemId == item.Id && !f.Main, ct);
            if (previousCount + files.Count(f => !f.Main) > 8)
                return await InputErrorAsync("Each circular supports up to eight attachments.", ct);
            if (files.Any(f => f.Main))
                db.RemoveRange(await db.Set<CommunicationFile>().Where(f => f.ItemId == item.Id && f.Main).ToListAsync(ct));
        }

        if (!Id.HasValue) db.Add(item);
        item.UpdatedAt = Now;
        item.Title = Input.Title.Trim();
        item.Message = IsAnnouncements ? Input.Message!.Trim() : "";
        item.Category = Input.Category;
        item.Reference = IsAnnouncements ? null : Input.Reference?.Trim();
        item.EffectiveDate = IsAnnouncements ? null : Input.EffectiveDate;
        item.CircularId = IsAnnouncements ? Input.CircularId : null;
        item.StartsAt = IsAnnouncements && !Input.PublishLater && !publish ? null : starts;
        item.EndsAt = ends;
        foreach (var existing in item.Audience.Where(a => !audience.Contains(a.CompanyId)).ToArray()) db.Remove(existing);
        foreach (var company in audience)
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
        db.AddRange(files);
        if (publish)
        {
            item.Phase = "Published";
            item.PublishedAt = Now;
        }
        var action = publish ? (starts > Now ? "Scheduled" : "Published") : "Draft saved";
        Record(item, action, publish ? Input.ConfirmedCount : null);
        if (publish && IsAnnouncements)
        {
            var recipients = await communications.ActiveAccounts()
                .Where(recipient => recipient.Email != "" &&
                    (wholeCompanies.Contains(recipient.CompanyId) || db.Departments.Any(d =>
                        departmentIds.Contains(d.Id) && d.CompanyId == recipient.CompanyId && d.Id == recipient.DepartmentId))).ToListAsync(ct);
            QueueEmail(item, recipients, AnnouncementLink(item.Id));
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Back("This draft changed. Review its latest version before saving.", true, edit: Id.HasValue); }
        if (publish && !IsAnnouncements && Input.CreateAnnouncement)
        {
            var announcementAccess = await communications.AccessAsync(User, CommunicationsService.Announcements, ct);
            if (announcementAccess?.Permission.CanCreate == true)
            {
                Notice = "Circular published. Review the linked announcement before publishing it.";
                return RedirectToPage(new { roleDashboard = Definition.Slug, section = CommunicationsService.Announcements, circular = item.Id, workspace = "manage" });
            }
        }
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

    private static async Task<CommunicationFile> ReadFileAsync(Guid itemId, IFormFile file, bool main, CancellationToken ct)
    {
        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (file.Length <= 0 || file.Length > (main ? 20 : 10) * 1024 * 1024 || name.Length is 0 or > 180 || name.Any(char.IsControl) ||
            (main ? extension != ".pdf" : extension is not (".pdf" or ".docx" or ".xlsx" or ".pptx" or ".png" or ".jpg" or ".jpeg" or ".txt")))
            throw new InvalidDataException(main ? "Choose a PDF up to 20 MB." : "Choose a supported PDF, Office, image or text attachment up to 10 MB.");
        using var stream = new MemoryStream();
        await file.CopyToAsync(stream, ct);
        var content = stream.ToArray();
        if (extension == ".pdf" && !content.AsSpan().StartsWith("%PDF-"u8))
            throw new InvalidDataException("The uploaded PDF is invalid.");
        return new CommunicationFile { ItemId = itemId, Name = name, Main = main, Size = content.Length, Content = content };
    }

    private Task<CommunicationItem?> Owned(CancellationToken ct, bool audience = false)
    {
        var query = db.Set<CommunicationItem>().AsQueryable();
        if (audience) query = query.Include(i => i.Audience).ThenInclude(a => a.Departments);
        return query.SingleOrDefaultAsync(i => i.Id == Id && i.CompanyId == Access.CompanyId && i.Kind == Section, ct);
    }

    public async Task<IActionResult> OnGetFileAsync(string roleDashboard, string section, Guid file, bool inline, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, section, false, ct) is { } denied) return denied;
        if (IsAnnouncements) return NotFound();
        var allowed = communications.Visible(Access, Section, Now, Manage);
        var document = await db.Set<CommunicationFile>().AsNoTracking()
            .SingleOrDefaultAsync(f => f.Id == file && f.ItemId == Id && allowed.Any(i => i.Id == f.ItemId), ct);
        if (document == null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (inline && document.Main)
        {
            Response.Headers["Content-Security-Policy"] = "frame-ancestors 'self'";
            return new FileContentResult(document.Content, "application/pdf") { EnableRangeProcessing = true };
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
            case "archive" when Access.Permission.CanDelete && item.Phase != "Archived":
                item.Phase = "Archived"; Record(item, "Archived"); break;
            case "expire" when Access.Permission.CanApprove && IsAnnouncements && Status(item) == "Active":
                item.EndsAt = Now; Record(item, "Expired early"); break;
            case "duplicate" when Access.Permission.CanCreate && IsAnnouncements:
                var copy = new CommunicationItem
                {
                    CompanyId = item.CompanyId, Kind = item.Kind, Title = item.Title, Message = item.Message,
                    Category = item.Category, CreatedAt = Now, CircularId = item.CircularId
                };
                var allowed = await communications.AudienceAsync(Access, ct);
                foreach (var target in item.Audience.Where(a => allowed.Any(c => c.Id == a.CompanyId)))
                    copy.Audience.Add(new CommunicationAudience
                    {
                        ItemId = copy.Id, CompanyId = target.CompanyId,
                        Departments = target.Departments.Select(d => new CommunicationAudienceDepartment
                        {
                            DepartmentId = d.DepartmentId
                        }).ToList()
                    });
                db.Add(copy); Record(copy, "Duplicated"); await db.SaveChangesAsync(ct);
                return Back("Draft duplicated.", id: copy.Id, edit: Access.Permission.CanEdit);
            default: return Forbid();
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Back("The item changed. Review its current status.", true); }
        return Back(command == "archive" ? "Archived." : "Announcement expired.");
    }

    private string AnnouncementLink(Guid itemId)
    {
        var route = Url.Page("/Dashboard/Communications", new
        {
            roleDashboard = Definition.Slug, section = CommunicationsService.Announcements, id = itemId, workspace = "employee"
        });
        return PublicBaseUri is { } root && route != null ? new Uri(root, route).AbsoluteUri : "";
    }

    private void QueueEmail(CommunicationItem item, IReadOnlyCollection<CommunicationsService.Recipient> recipients, string link)
    {
        if (recipients.Count == 0) return;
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
        var allowed = await communications.AudienceAsync(Access, ct);
        if (item.Audience.Any(a => !allowed.Any(c => c.Id == a.CompanyId)))
            return Back("You no longer manage the full announcement audience.", true);
        var link = AnnouncementLink(item.Id);
        if (link.Length > 500) return Back("The configured HRMS link is too long.", true);
        if (test)
        {
            var address = await db.Users.Where(u => u.Id == Access.UserId && u.IsActive && u.DeletedAt == null).Select(u => u.Email).SingleOrDefaultAsync(ct);
            if (string.IsNullOrWhiteSpace(address)) return Back("Your account has no email address.", true);
            try { await email.SendAsync(CommunicationsService.Email(item, address, Access.CompanyId, link, test: true), ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { return Back("The test email could not be sent. Check company email settings.", true); }
            Record(item, "Test email sent", 1); await db.SaveChangesAsync(ct);
            return Back("Test email sent to your account.");
        }

        var recipients = await communications.Recipients(item.Id).ToListAsync(ct);
        if (recipients.Count == 0 || recipients.Count != count ||
            (recipientIds is { Length: > 0 } && !recipientIds.ToHashSet().SetEquals(recipients.Select(r => r.Id))))
            return Back("The recipient count changed. Confirm the current count before sending.", true);
        QueueEmail(item, recipients, link);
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
        var allowed = (await communications.AudienceAsync(Access, ct)).Select(company => company.Id).ToArray();
        if (item.Audience.Any(a => !allowed.Contains(a.CompanyId)))
            return Back("You no longer manage the full announcement audience.", true);

        var pending = await communications.AudienceAccounts(item.Id)
            .Where(a => (employee == null || a.Id == employee) && a.Email != "" &&
                !db.Set<CommunicationRead>().Any(r => r.ItemId == item.Id && r.UserId == a.Id && r.AcknowledgedAt != null))
            .ToListAsync(ct);
        if (pending.Count == 0 || pending.Count != count)
            return Back("The pending list changed. Review it before sending reminders.", true, detailTab: "ack");

        var link = AnnouncementLink(item.Id);
        var sent = 0;
        foreach (var recipient in pending)
        {
            var message = CommunicationsService.Email(item, recipient.Email, recipient.CompanyId, link);
            try
            {
                await email.SendAsync(message with
                {
                    Subject = $"Reminder to acknowledge: {item.Title}",
                    Text = $"Please open this announcement in HRMS and select Acknowledge reading.\n\n{message.Text}"
                }, ct);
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
