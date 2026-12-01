using System.Globalization;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
[RequestSizeLimit(12 * 1024 * 1024)]
public sealed class OfferLetterTemplatesModel(
    HrmsDbContext db,
    RecruitmentSecurity security,
    INavigationPermissionService navigation,
    IRecruitmentFileStorage storage,
    IHrmsAuditWriter audit,
    EmployeeLifecycleService lifecycle) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess? Access { get; private set; }
    public string CompanyName { get; private set; } = "Company";
    public bool CanOpenEmailTemplates { get; private set; }
    public bool CanCreateTemplates => Access?.CanCreate == true;
    public bool CanEditTemplates => Access?.CanEdit == true;
    public bool CanDeleteTemplates => Access?.CanDelete == true;

    public List<CompanyOfferLetterTemplate> MasterTemplates { get; private set; } = [];

    [TempData] public string? Message { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = await navigation.GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.OfferLetterTemplates, ct);
        return RecruitmentStageAccess.HasCompanyScope(Access);
    }

    private async Task LoadPageStateAsync(CancellationToken ct)
    {
        var companyId = security.Company;
        var companyInfo = await db.Companies.AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new { c.CompanyName })
            .FirstOrDefaultAsync(ct);
        CompanyName = !string.IsNullOrWhiteSpace(companyInfo?.CompanyName) ? companyInfo.CompanyName : "Company";

        var emailAccess = await navigation.GetModuleAccessAsync(User, EmailTemplateAdminService.CompanySlug, ct);
        CanOpenEmailTemplates = emailAccess != null;

        MasterTemplates = await db.Set<CompanyOfferLetterTemplate>().AsNoTracking()
            .Where(t => t.CompanyId == companyId && t.DeletedAt == null)
            .OrderByDescending(t => t.IsActive)
            .ThenByDescending(t => t.UpdatedAt ?? t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .ToListAsync(ct);
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(new { roleDashboard = Definition.Slug });

        await LoadPageStateAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostUploadAsync(
        string? roleDashboard,
        string title,
        string? employmentTypeLabel,
        string? versionLabel,
        string? description,
        IFormFile? templateFile,
        CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !CanCreateTemplates) return Forbid();

        var trimmedTitle = (title ?? "").Trim();
        if (string.IsNullOrWhiteSpace(trimmedTitle) || trimmedTitle.Length > 200)
        {
            ErrorMessage = Loc.T("Enter a template title (up to 200 characters).");
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }
        if (templateFile == null || templateFile.Length == 0)
        {
            ErrorMessage = Loc.T("Choose a Word (.docx) or PDF (.pdf) master offer letter template file.");
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }

        StoredRecruitmentFile? stored = null;
        try
        {
            stored = await storage.StoreOfferTemplateFileAsync(templateFile, ct);
            var companyId = security.Company;
            var actorId = security.Actor;
            var now = DateTimeOffset.UtcNow;
            var cleanVersion = string.IsNullOrWhiteSpace(versionLabel) ? "v1.0" : versionLabel.Trim();
            if (cleanVersion.Length > 50) cleanVersion = cleanVersion[..50];
            var cleanEmpType = string.IsNullOrWhiteSpace(employmentTypeLabel) ? null : employmentTypeLabel.Trim();
            if (cleanEmpType?.Length > 100) cleanEmpType = cleanEmpType[..100];
            var cleanDesc = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
            if (cleanDesc?.Length > 1000) cleanDesc = cleanDesc[..1000];

            await lifecycle.TransactionAsync(async () =>
            {
                var entity = new CompanyOfferLetterTemplate
                {
                    CompanyId = companyId,
                    Title = trimmedTitle,
                    EmploymentTypeLabel = cleanEmpType,
                    Description = cleanDesc,
                    VersionLabel = cleanVersion,
                    FileObjectKey = stored.Key,
                    FileName = stored.Name,
                    ContentType = stored.ContentType,
                    FileSizeBytes = templateFile.Length,
                    Checksum = stored.Checksum,
                    IsActive = true,
                    CreatedAt = now,
                    CreatedBy = actorId,
                    UpdatedAt = now,
                    UpdatedBy = actorId
                };
                db.Set<CompanyOfferLetterTemplate>().Add(entity);
                await db.SaveChangesAsync(ct);

                audit.Record("Company offer template", AuditAction.Create, entity.Id,
                    $"Uploaded company master offer letter template '{entity.Title}' ({entity.VersionLabel})",
                    new { companyId, entity.Id, entity.Title, entity.VersionLabel, entity.FileName });
                return entity.Id;
            }, ct);

            Message = Loc.T("Master template '{0}' uploaded.", trimmedTitle);
        }
        catch (EmployeeRuleException ex)
        {
            if (stored != null) storage.RemoveUncommitted(stored.Key);
            ErrorMessage = ex.Message;
        }
        catch (DbUpdateException)
        {
            if (stored != null) storage.RemoveUncommitted(stored.Key);
            ErrorMessage = Loc.T("The template could not be saved. Refresh and try again.");
        }

        return RedirectToPage(new { roleDashboard = Definition.Slug });
    }

    public async Task<IActionResult> OnPostReplaceAsync(
        string? roleDashboard,
        long id,
        string? versionLabel,
        string? description,
        IFormFile? templateFile,
        string? title = null,
        string? employmentTypeLabel = null,
        CancellationToken ct = default)
    {
        if (!await AuthorizeAsync(ct) || !CanEditTemplates) return Forbid();

        var hasFile = templateFile != null && templateFile.Length > 0;
        var hasMetadata = title != null || employmentTypeLabel != null || !string.IsNullOrWhiteSpace(versionLabel) || description != null;
        if (!hasFile && !hasMetadata)
        {
            ErrorMessage = Loc.T("Enter updated template details or choose a replacement Word (.docx) or PDF (.pdf) file.");
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }

        if (title != null)
        {
            var trimmedTitle = title.Trim();
            if (string.IsNullOrWhiteSpace(trimmedTitle) || trimmedTitle.Length > 200)
            {
                ErrorMessage = Loc.T("Enter a template title (up to 200 characters).");
                return RedirectToPage(new { roleDashboard = Definition.Slug });
            }
        }

        StoredRecruitmentFile? stored = null;
        try
        {
            if (hasFile)
                stored = await storage.StoreOfferTemplateFileAsync(templateFile!, ct);

            var companyId = security.Company;
            var actorId = security.Actor;
            var now = DateTimeOffset.UtcNow;

            await lifecycle.TransactionAsync(async () =>
            {
                var entity = await db.Set<CompanyOfferLetterTemplate>()
                    .SingleOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId && t.DeletedAt == null, ct)
                    ?? throw new EmployeeRuleException(Loc.T("Master template is unavailable."));

                if (title != null)
                    entity.Title = title.Trim();

                if (employmentTypeLabel != null)
                {
                    var emp = employmentTypeLabel.Trim();
                    entity.EmploymentTypeLabel = string.IsNullOrEmpty(emp) ? null : (emp.Length > 100 ? emp[..100] : emp);
                }

                if (!string.IsNullOrWhiteSpace(versionLabel))
                {
                    var v = versionLabel.Trim();
                    entity.VersionLabel = v.Length > 50 ? v[..50] : v;
                }

                if (description != null)
                {
                    var d = description.Trim();
                    entity.Description = string.IsNullOrEmpty(d) ? null : (d.Length > 1000 ? d[..1000] : d);
                }

                if (stored != null)
                {
                    entity.FileObjectKey = stored.Key;
                    entity.FileName = stored.Name;
                    entity.ContentType = stored.ContentType;
                    entity.FileSizeBytes = templateFile!.Length;
                    entity.Checksum = stored.Checksum;
                }

                entity.UpdatedAt = now;
                entity.UpdatedBy = actorId;
                await db.SaveChangesAsync(ct);

                audit.Record("Company offer template", AuditAction.Update, entity.Id,
                    $"Updated company master offer letter template '{entity.Title}' ({entity.VersionLabel})",
                    new { companyId, entity.Id, entity.Title, entity.VersionLabel, entity.FileName, replacedFile = stored != null });
                return entity.Id;
            }, ct);

            Message = Loc.T("Master template updated.");
        }
        catch (EmployeeRuleException ex)
        {
            if (stored != null) storage.RemoveUncommitted(stored.Key);
            ErrorMessage = ex.Message;
        }
        catch (DbUpdateException)
        {
            if (stored != null) storage.RemoveUncommitted(stored.Key);
            ErrorMessage = Loc.T("The template changed. Refresh and try again.");
        }

        return RedirectToPage(new { roleDashboard = Definition.Slug });
    }

    public async Task<IActionResult> OnPostDeleteAsync(string? roleDashboard, long id, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !CanDeleteTemplates) return Forbid();
        var companyId = security.Company;
        var actorId = security.Actor;
        var now = DateTimeOffset.UtcNow;

        try
        {
            await lifecycle.TransactionAsync(async () =>
            {
                var entity = await db.Set<CompanyOfferLetterTemplate>()
                    .SingleOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId && t.DeletedAt == null, ct)
                    ?? throw new EmployeeRuleException(Loc.T("Master template is unavailable."));

                entity.DeletedAt = now;
                entity.IsActive = false;
                entity.UpdatedAt = now;
                entity.UpdatedBy = actorId;
                await db.SaveChangesAsync(ct);

                audit.Record("Company offer template", AuditAction.Delete, entity.Id,
                    $"Removed company master offer letter template '{entity.Title}'",
                    new { companyId, entity.Id, entity.Title });
                return entity.Id;
            }, ct);
            Message = Loc.T("Master template removed.");
        }
        catch (EmployeeRuleException ex)
        {
            ErrorMessage = ex.Message;
        }

        return RedirectToPage(new { roleDashboard = Definition.Slug });
    }

    public async Task<IActionResult> OnGetPreviewAsync(string? roleDashboard, long id, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();
        var companyId = security.Company;
        var entity = await db.Set<CompanyOfferLetterTemplate>().AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId && t.DeletedAt == null, ct);
        if (entity == null) return NotFound();

        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["X-Frame-Options"] = "SAMEORIGIN";

        try
        {
            var bytes = await storage.ReadVerifiedBytesAsync(entity.FileObjectKey, entity.Checksum, ct);
            var safeName = SanitizeFileName(entity.FileName);
            var isPdf = string.Equals(entity.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase)
                || safeName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

            if (isPdf)
            {
                var headerFileName = safeName.Replace("\"", "", StringComparison.Ordinal)
                    .Replace("\r", "", StringComparison.Ordinal)
                    .Replace("\n", "", StringComparison.Ordinal);
                Response.Headers["Content-Disposition"] = $"inline; filename=\"{headerFileName}\"";
                return File(bytes, "application/pdf");
            }

            Response.Headers["Content-Security-Policy"] = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'";
            var html = DocxHtmlPreviewRenderer.RenderHtml(bytes, safeName);
            return Content(html, "text/html; charset=utf-8");
        }
        catch (FileNotFoundException)
        {
            return NotFound(Loc.T("The template file was not found in storage."));
        }
        catch (EmployeeRuleException ex)
        {
            return StatusCode(503, ex.Message);
        }
    }

    public async Task<IActionResult> OnGetDownloadAsync(string? roleDashboard, long id, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();
        var companyId = security.Company;
        var entity = await db.Set<CompanyOfferLetterTemplate>().AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId && t.DeletedAt == null, ct);
        if (entity == null) return NotFound();

        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        try
        {
            var bytes = await storage.ReadVerifiedBytesAsync(entity.FileObjectKey, entity.Checksum, ct);
            await lifecycle.TransactionAsync(async () =>
            {
                audit.Record("Company offer template", AuditAction.Update, entity.Id,
                    $"Downloaded master offer template '{entity.Title}'",
                    new { companyId, entity.Id, entity.FileName });
                await Task.CompletedTask;
                return true;
            }, ct);
            return File(bytes, entity.ContentType, SanitizeFileName(entity.FileName));
        }
        catch (FileNotFoundException)
        {
            return NotFound(Loc.T("The template file was not found in storage."));
        }
        catch (EmployeeRuleException ex)
        {
            return StatusCode(503, ex.Message);
        }
    }

    private static string SanitizeFileName(string? fileName)
    {
        var safeName = Path.GetFileName((fileName ?? "").Replace('\\', '/'));
        return string.IsNullOrWhiteSpace(safeName) ? "OfferTemplate" : safeName;
    }

    public static string FormatFileSize(long bytes)
    {
        if (bytes >= 1024 * 1024)
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):0.0} MB");

        return $"{Math.Max(1, (bytes + 1023) / 1024)} KB";
    }

    public static string FormatRelativeUpdated(DateTimeOffset timestamp)
    {
        var days = Math.Max(0, (int)Math.Floor((DateTimeOffset.UtcNow - timestamp).TotalDays));
        if (days == 0) return Loc.T("Updated today");
        if (days == 1) return Loc.T("Updated 1 day ago");
        if (days < 7) return Loc.T("Updated {0} days ago", days);
        if (days < 14) return Loc.T("Updated 1 week ago");
        if (days < 30) return Loc.T("Updated {0} weeks ago", days / 7);
        if (days < 60) return Loc.T("Updated 1 month ago");
        return Loc.T("Updated {0} months ago", days / 30);
    }
}
