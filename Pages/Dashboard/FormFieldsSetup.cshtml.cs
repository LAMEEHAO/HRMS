using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class FormFieldsSetupModel(
    INavigationPermissionService navigation,
    RecruitmentSecurity security,
    IRecruitmentFormConfigService formConfigService) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    public long? CompanyId => security.Company;

    [BindProperty(SupportsGet = true), ValidateNever]
    public string FormTab { get; set; } = "apply";

    [BindProperty, ValidateNever]
    public List<FormFieldDefinition> FormFieldsInput { get; set; } = [];

    public Dictionary<string, FormConfigSchema> AllFormConfigs { get; private set; } = [];
    public FormConfigSchema? ActiveFormConfig { get; private set; }

    [TempData] public string? Message { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.FormFields, ct))!;
        return Access != null;
    }

    private async Task LoadConfigsAsync(CancellationToken ct, bool preserveInput = false)
    {
        var companyId = security.Company;
        AllFormConfigs = await formConfigService.GetAllFormConfigsAsync(companyId, ct);

        if (string.IsNullOrWhiteSpace(FormTab) || !RecruitmentFormConfigService.FormCodes.Contains(FormTab.ToLowerInvariant()))
        {
            FormTab = "apply";
        }

        ActiveFormConfig = AllFormConfigs.GetValueOrDefault(FormTab);
        if (ActiveFormConfig != null && (!preserveInput || FormFieldsInput == null || FormFieldsInput.Count == 0))
        {
            FormFieldsInput = ActiveFormConfig.Fields.Select(f => new FormFieldDefinition
            {
                Key = f.Key,
                DefaultLabel = f.DefaultLabel,
                CustomLabel = f.CustomLabel,
                IsVisible = f.IsVisible,
                IsRequired = f.IsRequired,
                HelpText = f.HelpText,
                LockVisible = f.LockVisible,
                LockRequired = f.LockRequired,
                Section = f.Section,
                LockReason = f.LockReason,
                IsReadOnly = f.IsReadOnly
            }).ToList();
        }
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug, FormTab });
        }

        await LoadConfigsAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(string roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !Access.CanEdit) return Forbid();

        try
        {
            var companyId = security.Company;
            var actorId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : (long?)null;
            await formConfigService.SaveFormConfigAsync(companyId, FormTab, FormFieldsInput, actorId, ct);
            Message = Loc.T("Form field configuration saved successfully.");
            return RedirectToPage(new { roleDashboard = Definition.Slug, FormTab });
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            await LoadConfigsAsync(ct, preserveInput: true);
            return Page();
        }
    }

    public async Task<IActionResult> OnPostResetAsync(string roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !Access.CanEdit) return Forbid();

        try
        {
            var companyId = security.Company;
            var actorId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : (long?)null;
            await formConfigService.ResetFormConfigAsync(companyId, FormTab, actorId, ct);
            Message = Loc.T("Form field configuration reset to default settings.");
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }

        return RedirectToPage(new { roleDashboard = Definition.Slug, FormTab });
    }
}
