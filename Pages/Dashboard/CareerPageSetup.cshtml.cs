using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class CareerPageSetupModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    IHrmsAuditWriter audit,
    ICompanyTimeService clock,
    Microsoft.AspNetCore.OutputCaching.IOutputCacheStore? cacheStore = null) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess? Access { get; private set; }
    public string CompanyName { get; private set; } = "";
    public string PublicCareerUrl { get; private set; } = "";

    [BindProperty]
    public CareerPageSettingsInput Input { get; set; } = new();

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed class CareerPageSettingsInput
    {
        public long? Id { get; set; }
        public string? RowVersion { get; set; }

        [Required(ErrorMessage = "Company slug is required.")]
        [RegularExpression(@"^[a-z0-9]+(?:-[a-z0-9]+)*$", ErrorMessage = "Slug must contain only lowercase letters, digits, and hyphens.")]
        [StringLength(100, ErrorMessage = "Slug cannot exceed 100 characters.")]
        [Display(Name = "Public Career Portal Slug")]
        public string PublicSlug { get; set; } = "";

        [Display(Name = "Enable Public Career Page")]
        public bool IsEnabled { get; set; } = true;

        [StringLength(200, ErrorMessage = "Headline cannot exceed 200 characters.")]
        [Display(Name = "Intro Headline")]
        public string? IntroHeadline { get; set; }

        [StringLength(2000, ErrorMessage = "Intro text cannot exceed 2000 characters.")]
        [Display(Name = "Intro Text / About Company")]
        public string? IntroText { get; set; }

        [RegularExpression(@"^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6})$", ErrorMessage = "Accent colour must be a valid hex code (e.g. #0f766e).")]
        [StringLength(10, ErrorMessage = "Hex colour cannot exceed 10 characters.")]
        [Display(Name = "Accent Colour (Hex)")]
        public string? AccentColour { get; set; }

        [EmailAddress(ErrorMessage = "Enter a valid contact email.")]
        [StringLength(200, ErrorMessage = "Email cannot exceed 200 characters.")]
        [Display(Name = "Public Contact Email")]
        public string? ContactEmail { get; set; }

        [Url(ErrorMessage = "Enter a valid URL.")]
        [StringLength(500, ErrorMessage = "URL cannot exceed 500 characters.")]
        [Display(Name = "Custom Privacy Notice URL")]
        public string? PrivacyNoticeUrl { get; set; }
    }

    public bool CanEdit { get; private set; }

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.CareerPageSetup, ct);
        CanEdit = Access?.CanEdit == true;
        return Access != null;
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        var companyId = User.GetCompanyId();
        if (companyId is null) return Forbid();

        var company = await db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId && c.DeletedAt == null, ct);
        if (company == null) return NotFound();
        CompanyName = company.CompanyName;

        var settings = await db.Set<CompanyCareerSettings>()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.CompanyId == companyId.Value && s.DeletedAt == null, ct);

        if (settings != null)
        {
            Input = new CareerPageSettingsInput
            {
                Id = settings.Id,
                RowVersion = Convert.ToBase64String(settings.RowVersion),
                PublicSlug = settings.PublicSlug,
                IsEnabled = settings.IsEnabled,
                IntroHeadline = settings.IntroHeadline,
                IntroText = settings.IntroText,
                AccentColour = settings.AccentColour,
                ContactEmail = settings.ContactEmail,
                PrivacyNoticeUrl = settings.PrivacyNoticeUrl
            };
        }
        else
        {
            Input = new CareerPageSettingsInput
            {
                PublicSlug = CareerSlugHelper.ToSlug(company.CompanyCode) ?? CareerSlugHelper.ToSlug(company.CompanyName) ?? "careers",
                IsEnabled = true,
                IntroHeadline = null,
                IntroText = null,
                AccentColour = CareerPortalService.DefaultAccentColour
            };
        }

        PublicCareerUrl = $"/careers/{Input.PublicSlug}";
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !CanEdit) return Forbid();

        var companyId = User.GetCompanyId();
        if (companyId is null) return Forbid();

        var company = await db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId && c.DeletedAt == null, ct);
        if (company == null) return NotFound();
        CompanyName = company.CompanyName;

        // Normalization
        Input.PublicSlug = CareerSlugHelper.ToSlug(Input.PublicSlug) ?? string.Empty;
        Input.IntroHeadline = string.IsNullOrWhiteSpace(Input.IntroHeadline) ? null : Input.IntroHeadline.Trim();
        Input.IntroText = string.IsNullOrWhiteSpace(Input.IntroText) ? null : Input.IntroText.Trim();
        Input.ContactEmail = string.IsNullOrWhiteSpace(Input.ContactEmail) ? null : Input.ContactEmail.Trim();
        Input.PrivacyNoticeUrl = string.IsNullOrWhiteSpace(Input.PrivacyNoticeUrl) ? null : Input.PrivacyNoticeUrl.Trim();
        if (!string.IsNullOrWhiteSpace(Input.AccentColour))
        {
            Input.AccentColour = Input.AccentColour.Trim();
            if (!Input.AccentColour.StartsWith('#')) Input.AccentColour = "#" + Input.AccentColour;
        }

        if (string.IsNullOrWhiteSpace(Input.PublicSlug))
        {
            ModelState.AddModelError("Input.PublicSlug", Loc.T("A valid URL slug is required."));
        }
        else if (!CareerSlugHelper.IsValidSlug(Input.PublicSlug))
        {
            ModelState.AddModelError("Input.PublicSlug", Loc.T("Slug must contain only lowercase ASCII letters, digits, and hyphens."));
        }

        if (!string.IsNullOrWhiteSpace(Input.AccentColour) && !CareerSlugHelper.IsValidHexColour(Input.AccentColour))
        {
            ModelState.AddModelError("Input.AccentColour", Loc.T("Accent colour must be a valid hex code (e.g. #0f766e)."));
        }

        // Uniqueness check across other companies
        var slugConflict = await db.Set<CompanyCareerSettings>()
            .AnyAsync(s => s.CompanyId != companyId.Value && s.PublicSlug == Input.PublicSlug && s.DeletedAt == null, ct);
        if (slugConflict)
        {
            ModelState.AddModelError("Input.PublicSlug", Loc.T("This slug is already used by another company."));
        }

        if (!ModelState.IsValid)
        {
            PublicCareerUrl = $"/careers/{Input.PublicSlug}";
            return Page();
        }

        var actorId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : (long?)null;
        var now = DateTimeOffset.UtcNow;

        var settings = await db.Set<CompanyCareerSettings>()
            .FirstOrDefaultAsync(s => s.CompanyId == companyId.Value && s.DeletedAt == null, ct);

        if (settings == null)
        {
            settings = new CompanyCareerSettings
            {
                CompanyId = companyId.Value,
                PublicSlug = Input.PublicSlug,
                IsEnabled = Input.IsEnabled,
                IntroHeadline = Input.IntroHeadline,
                IntroText = Input.IntroText,
                AccentColour = Input.AccentColour,
                ContactEmail = Input.ContactEmail,
                PrivacyNoticeUrl = Input.PrivacyNoticeUrl,
                CreatedAt = now,
                CreatedBy = actorId
            };
            db.Add(settings);
            audit.Record("CompanyCareerSettings", AuditAction.Create, settings.Id,
                $"Initialized career page settings for {CompanyName} with slug '{Input.PublicSlug}'.",
                new { Input.PublicSlug, Input.IsEnabled });
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(Input.RowVersion))
            {
                var rowVersionBytes = Convert.FromBase64String(Input.RowVersion);
                db.Entry(settings).Property(s => s.RowVersion).OriginalValue = rowVersionBytes;
            }

            settings.PublicSlug = Input.PublicSlug;
            settings.IsEnabled = Input.IsEnabled;
            settings.IntroHeadline = Input.IntroHeadline;
            settings.IntroText = Input.IntroText;
            settings.AccentColour = Input.AccentColour;
            settings.ContactEmail = Input.ContactEmail;
            settings.PrivacyNoticeUrl = Input.PrivacyNoticeUrl;
            settings.UpdatedAt = now;
            settings.UpdatedBy = actorId;

            audit.Record("CompanyCareerSettings", AuditAction.Update, settings.Id,
                $"Updated career page settings for {CompanyName}.",
                new { Input.PublicSlug, Input.IsEnabled, Input.AccentColour });
        }

        try
        {
            await db.SaveChangesAsync(ct);
            if (cacheStore != null)
            {
                await cacheStore.EvictByTagAsync("careers-cache", ct);
            }
            Message = Loc.T("Career page settings saved successfully.");
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = Loc.T("These settings were modified by another user. Please refresh and review your changes.");
            PublicCareerUrl = $"/careers/{Input.PublicSlug}";
            return Page();
        }
        catch (DbUpdateException ex)
        {
            ErrorMessage = Loc.T("Could not save career settings. Ensure the slug is unique.");
            PublicCareerUrl = $"/careers/{Input.PublicSlug}";
            return Page();
        }
    }
}
