using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentEmailDeliveryModel(
    HrmsDbContext db,
    RecruitmentService service,
    RecruitmentSecurity security,
    INavigationPermissionService navigation,
    IDataProtectionProvider dataProtectionProvider) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;

    public sealed record EmailDeliveryRow(
        long Id,
        string TemplateCode,
        long? ApplicationId,
        string RecipientEmail,
        string Subject,
        int Attempts,
        string Status,
        string? LastError,
        DateTimeOffset CreatedAt,
        DateTimeOffset? NextAttemptAt,
        string RowVersion);

    public List<EmailDeliveryRow> Rows { get; private set; } = [];
    public bool CanManageDelivery => Access.CanDo("setup.manage_email_delivery");
    public bool CanOpenGlobalTemplates { get; private set; }
    public bool CanOpenCompanyTemplates { get; private set; }

    [TempData] public string? Message { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.RecruitmentEmailDelivery, ct)
            ?? await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Tools, ct))!;

        return Access != null;
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }

        var companyId = security.Company;
        CanOpenGlobalTemplates = await navigation.GetModuleAccessAsync(User, EmailTemplateAdminService.Slug, ct) != null;
        CanOpenCompanyTemplates = await navigation.GetModuleAccessAsync(User, EmailTemplateAdminService.CompanySlug, ct) != null;
        var items = await db.Set<RecruitmentEmail>()
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.DeletedAt == null)
            .OrderByDescending(x => x.Id)
            .Take(100)
            .ToListAsync(ct);

        var protector = dataProtectionProvider.CreateProtector("Recruitment.Email.v1");
        Rows = items.Select(x =>
        {
            string recipient = "—";
            string subject = x.TemplateCode;
            try
            {
                if (x.Payload != null && x.Payload.Length > 0)
                {
                    var json = protector.Unprotect(x.Payload);
                    var mail = JsonSerializer.Deserialize<RecruitmentMail>(json);
                    if (mail != null)
                    {
                        recipient = mail.To;
                        subject = mail.Subject;
                    }
                }
            }
            catch
            {
                // Fallback if encrypted payload cannot be unprotected
            }

            return new EmailDeliveryRow(
                x.Id,
                x.TemplateCode,
                x.ApplicationId,
                recipient,
                subject,
                x.Attempts,
                x.Status,
                x.LastError,
                x.CreatedAt,
                x.NextAttemptAt,
                Convert.ToBase64String(x.RowVersion)
            );
        }).ToList();

        return Page();
    }

    public async Task<IActionResult> OnPostRetryAsync(string roleDashboard, long id, string rowVersion, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !CanManageDelivery) return Forbid();

        try
        {
            var input = new RecruitmentWorkflowInput
            {
                Id = id,
                RowVersion = rowVersion,
                Action = "RETRY"
            };
            await service.RetryEmailAsync(input, ct, RecruitmentModuleSlugs.RecruitmentEmailDelivery);
            Message = Loc.T("Email delivery queued for immediate re-attempt.");
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }

        return RedirectToPage(new { roleDashboard = Definition.Slug });
    }
}
