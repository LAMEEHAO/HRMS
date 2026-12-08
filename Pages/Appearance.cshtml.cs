using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages;

[Authorize]
public sealed class AppearanceModel(AppearanceService appearance) : PageModel
{
    public async Task<IActionResult> OnPostAsync(string? appearanceMode, long companyId, CancellationToken ct) =>
        await SaveAsync(appearanceMode, companyId, companyDefault: false, ct);

    public async Task<IActionResult> OnPostCompanyDefaultAsync(string? appearanceMode, long companyId, CancellationToken ct) =>
        await SaveAsync(appearanceMode, companyId, companyDefault: true, ct);

    private async Task<IActionResult> SaveAsync(string? mode, long companyId, bool companyDefault, CancellationToken ct)
    {
        if (User.GetCompanyId() is not { } activeCompanyId || !AppearanceService.TryGetUserId(User, out var userId))
            return Forbid();
        if (companyId != activeCompanyId)
            return new JsonResult(new { message = Loc.T("Your active company changed. Reload this page before saving.") }) { StatusCode = 409 };
        var canChange = companyDefault
            ? await appearance.CanChangeCompanyDefaultAsync(userId, activeCompanyId, ct)
            : await appearance.CanChangeAsync(userId, activeCompanyId, ct);
        if (!canChange)
            return new JsonResult(new { message = Loc.T("You don’t have permission to change appearance in this company.") }) { StatusCode = 403 };
        if (!AppearanceState.IsMode(mode) && (companyDefault || mode != AppearanceState.Company))
            return BadRequest(new { message = Loc.T("Choose an available appearance.") });

        var saved = await appearance.SaveAsync(activeCompanyId, companyDefault ? null : userId, mode!, ct);
        if (saved is null)
            return new JsonResult(new { message = Loc.T("Appearance setup is pending. Ask your administrator to apply database migration 214.") }) { StatusCode = 503 };
        if (saved is false)
            return new JsonResult(new { message = Loc.T("Appearance could not be saved. Try again.") }) { StatusCode = 503 };
        return new JsonResult(await appearance.GetAsync(User, ct));
    }
}
