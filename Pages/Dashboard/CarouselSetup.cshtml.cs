using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
[RequestSizeLimit(10 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 10 * 1024 * 1024)]
public sealed class CarouselSetupModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    ICompanyTimeService companyTime,
    DashboardCarouselService carousel) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    public bool SchemaReady { get; private set; }
    public DateTimeOffset Now { get; private set; }
    public TimeZoneInfo Zone { get; private set; } = TimeZoneInfo.Utc;
    public IReadOnlyList<CarouselSlideView> Slides { get; private set; } = [];
    public IReadOnlyList<DepartmentOption> Departments { get; private set; } = [];
    public IReadOnlyList<AnnouncementOption> Announcements { get; private set; } = [];
    public CarouselSlideView? EditingSlide { get; private set; }
    public bool OpenEditor { get; private set; }

    [BindProperty(SupportsGet = true)] public Guid? EditId { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? FromAnnouncement { get; set; }
    [BindProperty] public SlideInput Input { get; set; } = new();
    [TempData] public string? Notice { get; set; }
    [TempData] public string? Error { get; set; }

    public sealed record DepartmentOption(long Id, string Name);
    public sealed record AnnouncementOption(
        Guid Id,
        string Title,
        string Subtitle,
        string Category,
        string Tone,
        string LinkUrl,
        bool EntireCompany,
        IReadOnlyList<long> DepartmentIds,
        string? StartsAtLocal,
        string? EndsAtLocal);

    public sealed class SlideInput
    {
        public Guid? Id { get; set; }
        [StringLength(160)] public string? Title { get; set; }
        [StringLength(400)] public string? Subtitle { get; set; }
        [StringLength(40)] public string? BadgeText { get; set; }
        public string Layout { get; set; } = "banner";
        public string Tone { get; set; } = "brand";
        public string Focus { get; set; } = "center";
        [StringLength(60)] public string? ActionLabel { get; set; }
        [StringLength(300)] public string? ActionUrl { get; set; }
        public IFormFile? ImageFile { get; set; }
        public bool RemoveImage { get; set; }
        public double ImagePanX { get; set; }
        public double ImagePanY { get; set; }
        public double ImageZoom { get; set; } = 1.0;
        public int ImageRotation { get; set; }
        public string ImageFitMode { get; set; } = "cover";
        public string ImageOutputSize { get; set; } = "standard";
        public bool ImageCropModified { get; set; }
        public bool EntireCompany { get; set; } = true;
        public long[] DepartmentIds { get; set; } = [];
        public string StartMode { get; set; } = "now";
        public DateTime? StartsAtLocal { get; set; }
        public string DurationPreset { get; set; } = "forever";
        public DateTime? EndsAtLocal { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public DateTimeOffset DisplayDate(DateTimeOffset dt) => TimeZoneInfo.ConvertTime(dt, Zone);
    public string StatusOf(CarouselSlideView slide) => DashboardCarouselService.SlideStatus(slide, Now);

    public async Task<IActionResult> OnGetImageAsync(string roleDashboard, Guid id, CancellationToken ct)
    {
        if (companyContext.CompanyId is not long companyId) return Forbid();
        var slide = await db.DashboardCarouselSlides.AsNoTracking()
            .Where(s => s.Id == id && s.CompanyId == companyId && s.ImageSize > 0)
            .Select(s => new { s.TargetDepartmentIds, s.IsActive, s.StartsAt, s.EndsAt })
            .FirstOrDefaultAsync(ct);
        if (slide is null) return NotFound();

        var manageAccess = await navigation.GetModuleAccessAsync(User, DashboardCarouselService.ModuleSlug, ct);
        var isManager = manageAccess is not null;
        if (!isManager)
        {
            var now = DateTimeOffset.UtcNow;
            if (!slide.IsActive || slide.StartsAt > now || (slide.EndsAt.HasValue && slide.EndsAt.Value <= now))
                return NotFound();
            var targets = DashboardCarouselService.ParseDepartmentIds(slide.TargetDepartmentIds);
            if (targets.Count > 0)
            {
                long? employeeId = long.TryParse(User.FindFirstValue("employee_id"), out var eid) ? eid : null;
                var deptId = employeeId.HasValue
                    ? await db.Employees.AsNoTracking()
                        .Where(e => e.Id == employeeId.Value && e.CompanyId == companyId && e.DeletedAt == null)
                        .Select(e => (long?)e.DepartmentId)
                        .FirstOrDefaultAsync(ct)
                    : null;
                if (!deptId.HasValue || !targets.Contains(deptId.Value)) return NotFound();
            }
        }

        var payload = await carousel.GetImageAsync(id, companyId, ct);
        if (payload is null) return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "no-store, private";
        return File(payload.Content, payload.ContentType);
    }

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, redirect: true, ct) is { } denied) return denied;
        await LoadPageAsync(ct);

        if (EditId.HasValue)
        {
            EditingSlide = Slides.FirstOrDefault(s => s.Id == EditId.Value);
            if (EditingSlide is not null && Access.CanEdit)
            {
                OpenEditor = true;
                var localStart = DisplayDate(EditingSlide.StartsAt);
                var localEnd = EditingSlide.EndsAt.HasValue ? DisplayDate(EditingSlide.EndsAt.Value) : (DateTimeOffset?)null;
                var entire = EditingSlide.TargetDepartmentIds.Count == 0;
                Input = new SlideInput
                {
                    Id = EditingSlide.Id,
                    Title = EditingSlide.Title,
                    Subtitle = EditingSlide.Subtitle,
                    BadgeText = EditingSlide.BadgeText,
                    Layout = EditingSlide.Layout,
                    Tone = EditingSlide.Accent,
                    Focus = EditingSlide.Focus,
                    ActionLabel = EditingSlide.ActionLabel,
                    ActionUrl = EditingSlide.ActionUrl,
                    EntireCompany = entire,
                    DepartmentIds = entire ? Departments.Select(d => d.Id).ToArray() : EditingSlide.TargetDepartmentIds.ToArray(),
                    StartMode = EditingSlide.StartsAt > Now ? "schedule" : "now",
                    StartsAtLocal = localStart.DateTime,
                    DurationPreset = localEnd.HasValue ? "custom" : "forever",
                    EndsAtLocal = localEnd?.DateTime,
                    IsActive = EditingSlide.IsActive
                };
            }
        }
        else if (FromAnnouncement.HasValue && Access.CanCreate)
        {
            var picked = Announcements.FirstOrDefault(a => a.Id == FromAnnouncement.Value);
            if (picked is not null)
            {
                OpenEditor = true;
                DateTime? startLocal = DateTime.TryParse(picked.StartsAtLocal, out var sl) ? sl : null;
                DateTime? endLocal = DateTime.TryParse(picked.EndsAtLocal, out var el) ? el : null;
                Input = new SlideInput
                {
                    Title = picked.Title,
                    Subtitle = picked.Subtitle,
                    BadgeText = picked.Category == "Info" ? "Announcement" : picked.Category,
                    Tone = picked.Tone,
                    ActionLabel = "Read announcement",
                    ActionUrl = picked.LinkUrl,
                    EntireCompany = picked.EntireCompany,
                    DepartmentIds = picked.EntireCompany ? Departments.Select(d => d.Id).ToArray() : picked.DepartmentIds.ToArray(),
                    StartMode = startLocal.HasValue ? "schedule" : "now",
                    StartsAtLocal = startLocal,
                    DurationPreset = endLocal.HasValue ? "custom" : "forever",
                    EndsAtLocal = endLocal,
                    IsActive = true
                };
            }
        }
        else
        {
            Input.EntireCompany = true;
            Input.DepartmentIds = Departments.Select(d => d.Id).ToArray();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(string roleDashboard, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, redirect: false, ct) is { } denied) return denied;
        if (!await carousel.ReadyAsync(ct))
        {
            Error = "Carousel setup database table is not installed yet. Run Database/230_DashboardCarouselAndCommunicationsFixes.sql.";
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }

        var companyId = companyContext.CompanyId!.Value;
        var isEdit = Input.Id.HasValue;
        if (isEdit ? !Access.CanEdit : !Access.CanCreate) return Forbid();

        DashboardCarouselSlide? slide = isEdit
            ? await db.DashboardCarouselSlides.SingleOrDefaultAsync(s => s.Id == Input.Id!.Value && s.CompanyId == companyId, ct)
            : new DashboardCarouselSlide
            {
                CompanyId = companyId,
                CreatedBy = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
                CreatedAt = Now,
                SortOrder = (await db.DashboardCarouselSlides.Where(s => s.CompanyId == companyId).Select(s => (int?)s.SortOrder).MaxAsync(ct) ?? -1) + 1
            };

        if (slide is null) return NotFound();

        if (!ModelState.IsValid)
        {
            var firstError = ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m))
                ?? "Please check the slide fields and try again.";
            return await ValidationErrorAsync(firstError, ct);
        }

        var appearance = DashboardCarouselService.SaveAppearance(Input.Layout, Input.Tone, Input.Focus);
        var useCustomCrop = DashboardCarouselService.ReadAppearance(appearance).Layout == "banner" && Input.ImageCropModified;
        var transform = useCustomCrop ? new CarouselImageTransform(
            Input.ImagePanX,
            Input.ImagePanY,
            Input.ImageZoom,
            Input.ImageRotation,
            Input.ImageFitMode,
            Input.ImageOutputSize) : new CarouselImageTransform(OutputSize: "original");

        CarouselImagePayload? processedImage = null;
        if (!Input.RemoveImage && Input.ImageFile is { Length: > 0 })
        {
            try
            {
                var raw = await DashboardCarouselService.ReadValidatedImageAsync(Input.ImageFile, ct);
                processedImage = DashboardCarouselService.ProcessBannerImage(raw.Content, raw.FileName, transform);
            }
            catch (InvalidDataException ex)
            {
                return await ValidationErrorAsync(ex.Message, ct);
            }
        }
        else if (isEdit && !Input.RemoveImage && useCustomCrop && slide.ImageContent is { Length: > 0 })
        {
            try
            {
                processedImage = DashboardCarouselService.ProcessBannerImage(slide.ImageContent, slide.ImageName ?? "banner.png", transform);
            }
            catch (InvalidDataException ex)
            {
                return await ValidationErrorAsync(ex.Message, ct);
            }
        }

        var willHaveImage = processedImage is not null || (isEdit && slide.ImageSize > 0 && !Input.RemoveImage);
        var cleanTitle = string.IsNullOrWhiteSpace(Input.Title) ? null : Input.Title.Trim();
        var cleanSubtitle = string.IsNullOrWhiteSpace(Input.Subtitle) ? null : Input.Subtitle.Trim();
        var cleanBadge = string.IsNullOrWhiteSpace(Input.BadgeText) ? null : Input.BadgeText.Trim();
        var cleanActionLabel = string.IsNullOrWhiteSpace(Input.ActionLabel) ? null : Input.ActionLabel.Trim();
        var rawActionUrl = string.IsNullOrWhiteSpace(Input.ActionUrl) ? null : Input.ActionUrl.Trim();
        var cleanActionUrl = DashboardCarouselService.SanitizeActionUrl(rawActionUrl);

        if (rawActionUrl is not null && cleanActionUrl is null)
            return await ValidationErrorAsync("Action link must be an internal path (starting with /) or an https:// URL.", ct);
        if (cleanActionLabel is not null && cleanActionUrl is null)
            return await ValidationErrorAsync("Enter a valid link URL for the action button.", ct);
        if (!willHaveImage && string.IsNullOrWhiteSpace(cleanTitle) && string.IsNullOrWhiteSpace(cleanSubtitle))
            return await ValidationErrorAsync("Upload a banner image or enter a headline or caption.", ct);

        var isScheduledStart = string.Equals(Input.StartMode, "schedule", StringComparison.OrdinalIgnoreCase);
        DateTimeOffset startsAt;
        if (isScheduledStart)
        {
            var converted = ConvertLocal(Input.StartsAtLocal);
            if (converted is null)
                return await ValidationErrorAsync("Choose a valid start date and time.", ct);
            startsAt = converted.Value;
        }
        else
        {
            startsAt = isEdit && slide.StartsAt <= Now && (slide.EndsAt is null || slide.EndsAt > Now)
                ? slide.StartsAt
                : Now;
        }

        var durationAnchor = isScheduledStart ? startsAt : Now;
        DateTimeOffset? endsAt;
        switch ((Input.DurationPreset ?? "forever").ToLowerInvariant())
        {
            case "forever":
                endsAt = null;
                break;
            case "1d":
                endsAt = durationAnchor.AddDays(1);
                break;
            case "3d":
                endsAt = durationAnchor.AddDays(3);
                break;
            case "7d":
                endsAt = durationAnchor.AddDays(7);
                break;
            case "30d":
                endsAt = durationAnchor.AddDays(30);
                break;
            case "custom":
                endsAt = ConvertLocal(Input.EndsAtLocal);
                if (endsAt is null || endsAt <= startsAt)
                    return await ValidationErrorAsync("Choose an end date and time after the start time.", ct);
                break;
            default:
                endsAt = null;
                break;
        }

        string? deptCsv = null;
        if (!Input.EntireCompany)
        {
            var allDeptIds = await db.Departments.AsNoTracking()
                .Where(d => d.CompanyId == companyId && d.IsActive && d.DeletedAt == null)
                .Select(d => d.Id)
                .ToListAsync(ct);
            var validIds = allDeptIds.Where(id => Input.DepartmentIds.Contains(id)).ToList();
            if (validIds.Count == 0)
                return await ValidationErrorAsync("Select at least one department or choose Entire company.", ct);
            deptCsv = allDeptIds.Count > 0 && validIds.Count == allDeptIds.Count
                ? null
                : DashboardCarouselService.FormatDepartmentIds(validIds);
            if (deptCsv is { Length: > 500 })
                return await ValidationErrorAsync("Too many individual departments selected. Choose Entire company or fewer departments.", ct);
        }

        slide.Title = cleanTitle;
        slide.Subtitle = cleanSubtitle;
        slide.BadgeText = cleanBadge;
        slide.Tone = appearance;
        slide.ActionLabel = cleanActionLabel;
        slide.ActionUrl = cleanActionUrl;
        slide.TargetDepartmentIds = deptCsv;
        slide.StartsAt = startsAt;
        slide.EndsAt = endsAt;
        slide.IsActive = Input.IsActive;
        slide.UpdatedAt = Now;

        if (processedImage is not null)
        {
            slide.ImageName = processedImage.FileName;
            slide.ImageContentType = processedImage.ContentType;
            slide.ImageSize = processedImage.Content.Length;
            slide.ImageContent = processedImage.Content;
        }
        else if (Input.RemoveImage)
        {
            slide.ImageName = null;
            slide.ImageContentType = null;
            slide.ImageSize = 0;
            slide.ImageContent = null;
        }

        if (!isEdit) db.DashboardCarouselSlides.Add(slide);
        await db.SaveChangesAsync(ct);

        Notice = isEdit ? "Carousel slide updated." : "Carousel slide added.";
        return RedirectToPage(new { roleDashboard = Definition.Slug });
    }

    public async Task<IActionResult> OnPostToggleAsync(string roleDashboard, Guid id, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, redirect: false, ct) is { } denied) return denied;
        if (!Access.CanEdit) return Forbid();
        var companyId = companyContext.CompanyId!.Value;
        var slide = await db.DashboardCarouselSlides.SingleOrDefaultAsync(s => s.Id == id && s.CompanyId == companyId, ct);
        if (slide is null) return NotFound();
        slide.IsActive = !slide.IsActive;
        slide.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        Notice = slide.IsActive ? "Slide enabled." : "Slide disabled.";
        return RedirectToPage(new { roleDashboard = Definition.Slug });
    }

    public async Task<IActionResult> OnPostMoveAsync(string roleDashboard, Guid id, string direction, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, redirect: false, ct) is { } denied) return denied;
        if (!Access.CanEdit) return Forbid();
        var companyId = companyContext.CompanyId!.Value;
        var slideIds = await db.DashboardCarouselSlides.AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .OrderBy(s => s.SortOrder)
            .ThenByDescending(s => s.CreatedAt)
            .Select(s => s.Id)
            .ToListAsync(ct);
        var idx = slideIds.FindIndex(s => s == id);
        if (idx < 0) return NotFound();
        var target = string.Equals(direction, "up", StringComparison.OrdinalIgnoreCase) ? idx - 1 : idx + 1;
        if (target >= 0 && target < slideIds.Count)
        {
            (slideIds[idx], slideIds[target]) = (slideIds[target], slideIds[idx]);
            for (var i = 0; i < slideIds.Count; i++)
            {
                var stub = new DashboardCarouselSlide { Id = slideIds[i], SortOrder = i, UpdatedAt = Now };
                var entry = db.Attach(stub);
                entry.Property(x => x.SortOrder).IsModified = true;
                entry.Property(x => x.UpdatedAt).IsModified = true;
            }
            await db.SaveChangesAsync(ct);
        }
        return RedirectToPage(new { roleDashboard = Definition.Slug });
    }

    public async Task<IActionResult> OnPostReorderAsync(string roleDashboard, Guid[] orderedIds, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, redirect: false, ct) is { } denied) return denied;
        if (!Access.CanEdit) return Forbid();
        if (orderedIds is null || orderedIds.Length == 0) return BadRequest();
        var companyId = companyContext.CompanyId!.Value;
        var slideIds = await db.DashboardCarouselSlides.AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .OrderBy(s => s.SortOrder)
            .ThenByDescending(s => s.CreatedAt)
            .Select(s => s.Id)
            .ToListAsync(ct);
        if (slideIds.Count <= 1) return new OkResult();

        var orderMap = new Dictionary<Guid, int>();
        for (var i = 0; i < orderedIds.Length; i++)
            orderMap.TryAdd(orderedIds[i], i);

        var sorted = slideIds
            .Select((slideId, originalIdx) => (slideId, key: orderMap.TryGetValue(slideId, out var pos) ? pos : orderedIds.Length + originalIdx))
            .OrderBy(x => x.key)
            .Select(x => x.slideId)
            .ToList();

        for (var i = 0; i < sorted.Count; i++)
        {
            var stub = new DashboardCarouselSlide { Id = sorted[i], SortOrder = i, UpdatedAt = Now };
            var entry = db.Attach(stub);
            entry.Property(x => x.SortOrder).IsModified = true;
            entry.Property(x => x.UpdatedAt).IsModified = true;
        }
        await db.SaveChangesAsync(ct);
        return new OkResult();
    }

    public async Task<IActionResult> OnPostDeleteAsync(string roleDashboard, Guid id, CancellationToken ct)
    {
        if (await InitializeAsync(roleDashboard, redirect: false, ct) is { } denied) return denied;
        if (!Access.CanDelete) return Forbid();
        var companyId = companyContext.CompanyId!.Value;
        var slide = await db.DashboardCarouselSlides.SingleOrDefaultAsync(s => s.Id == id && s.CompanyId == companyId, ct);
        if (slide is null) return NotFound();
        db.DashboardCarouselSlides.Remove(slide);
        await db.SaveChangesAsync(ct);
        Notice = "Carousel slide deleted.";
        return RedirectToPage(new { roleDashboard = Definition.Slug });
    }

    private async Task<IActionResult?> InitializeAsync(string roleDashboard, bool redirect, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store, private";
        if (companyContext.CompanyId is null) return Forbid();
        var access = await navigation.GetModuleAccessAsync(User, DashboardCarouselService.ModuleSlug, ct);
        if (access is null) return Forbid();
        Access = access;
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();
        if (redirect && !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        Zone = await companyTime.GetTimeZoneAsync(ct);
        Now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zone);
        return null;
    }

    private async Task LoadPageAsync(CancellationToken ct)
    {
        var companyId = companyContext.CompanyId!.Value;
        SchemaReady = await carousel.ReadyAsync(ct);
        Departments = await db.Departments.AsNoTracking()
            .Where(d => d.CompanyId == companyId && d.IsActive && d.DeletedAt == null)
            .OrderBy(d => d.DepartmentName)
            .Select(d => new DepartmentOption(d.Id, d.DepartmentName))
            .ToListAsync(ct);
        if (SchemaReady)
            Slides = await carousel.GetCompanySlidesAsync(companyId, ct);

        try
        {
            var rawAnnouncements = await db.Set<CommunicationItem>().AsNoTracking()
                .Include(i => i.Audience).ThenInclude(a => a.Departments)
                .Where(i => i.CompanyId == companyId && i.Kind == CommunicationsService.Announcements &&
                    i.Phase == "Published" && (i.EndsAt == null || i.EndsAt > Now) &&
                    !i.IndividualRecipients.Any())
                .OrderByDescending(i => i.Category == "Urgent")
                .ThenByDescending(i => i.StartsAt ?? i.CreatedAt)
                .Take(30)
                .ToListAsync(ct);

            Announcements = rawAnnouncements.Select(item =>
            {
                var aud = item.Audience.FirstOrDefault(a => a.CompanyId == companyId);
                var deptIds = aud?.Departments.Select(d => d.DepartmentId).Distinct().ToArray() ?? [];
                var entire = deptIds.Length == 0;
                var tone = item.Category switch
                {
                    "Urgent" => "urgent",
                    "Important" => "important",
                    _ => "brand"
                };
                var cleanMsg = item.Message.Replace("\r\n", " ").Replace('\n', ' ').Trim();
                var subtitle = cleanMsg.Length <= 320 ? cleanMsg : cleanMsg[..319] + "…";
                var linkUrl = Url.Page("/Dashboard/Communications", new
                {
                    roleDashboard = Definition.Slug,
                    section = CommunicationsService.Announcements,
                    id = item.Id,
                    workspace = "employee"
                }) ?? $"/Dashboard/{Definition.Slug}/communications/announcements/{item.Id}?workspace=employee";
                var startsFuture = item.StartsAt.HasValue && item.StartsAt.Value > Now
                    ? DisplayDate(item.StartsAt.Value).ToString("yyyy-MM-ddTHH:mm")
                    : null;
                var endsLocal = item.EndsAt.HasValue
                    ? DisplayDate(item.EndsAt.Value).ToString("yyyy-MM-ddTHH:mm")
                    : null;
                return new AnnouncementOption(
                    item.Id,
                    item.Title,
                    subtitle,
                    item.Category,
                    tone,
                    linkUrl,
                    entire,
                    deptIds,
                    startsFuture,
                    endsLocal);
            }).ToList();
        }
        catch
        {
            Announcements = [];
        }
    }

    private async Task<IActionResult> ValidationErrorAsync(string message, CancellationToken ct)
    {
        Error = message;
        OpenEditor = true;
        await LoadPageAsync(ct);
        if (Input.Id.HasValue)
            EditingSlide = Slides.FirstOrDefault(s => s.Id == Input.Id.Value);
        return Page();
    }

    private DateTimeOffset? ConvertLocal(DateTime? local)
    {
        if (local is null) return null;
        var value = DateTime.SpecifyKind(local.Value, DateTimeKind.Unspecified);
        return Zone.IsInvalidTime(value) || Zone.IsAmbiguousTime(value)
            ? null
            : new DateTimeOffset(value, Zone.GetUtcOffset(value));
    }
}
