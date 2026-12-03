using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages;

[Authorize]
public sealed class ThemeModel(
    ISystemThemeService themeService,
    INavigationPermissionService navigation,
    HrmsDbContext db,
    IHrmsAuditWriter? audit = null) : PageModel
{
    public async Task<IActionResult> OnPostAsync(
        string theme,
        string? customColor,
        string? returnUrl,
        CancellationToken cancellationToken)
    {
        var wantsJson = Request.Headers.Accept.Any(value =>
            value?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true);

        if (!await SystemThemeAccess.CanManageAsync(User, navigation, db, cancellationToken))
        {
            if (wantsJson)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = HrmsLogin.Services.Localization.Loc.T("You do not have permission to change the HRMS colour theme.")
                });
            }
            return Forbid();
        }

        if (!SystemThemes.IsAllowed(theme))
        {
            return BadRequest(new { message = HrmsLogin.Services.Localization.Loc.T("That colour theme is not available.") });
        }

        if (string.Equals(theme, SystemThemes.Custom, StringComparison.OrdinalIgnoreCase) &&
            !SystemThemes.IsValidColor(customColor))
        {
            return BadRequest(new { message = HrmsLogin.Services.Localization.Loc.T("Choose a valid custom colour.") });
        }

        var previous = await themeService.GetThemeStateAsync(cancellationToken);
        var userId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedUserId)
            ? parsedUserId
            : (long?)null;
        await themeService.SetThemeAsync(theme, customColor, userId, cancellationToken);
        var selectedTheme = SystemThemes.Normalize(theme);
        var selectedColor = SystemThemes.NormalizeColor(customColor);

        if (audit is not null)
        {
            var settingId = await db.SystemSettings.AsNoTracking()
                .Where(s => s.CompanyId == null && s.SettingKey == "ui.theme" && s.DeletedAt == null)
                .OrderByDescending(s => s.UpdatedAt ?? s.CreatedAt)
                .ThenByDescending(s => s.Id)
                .Select(s => s.Id)
                .FirstOrDefaultAsync(cancellationToken);

            audit.Record(
                "SystemSetting",
                AuditAction.Update,
                settingId,
                "Updated global HRMS colour theme.",
                new
                {
                    Code = "UI_THEME",
                    OldTheme = previous.Theme,
                    NewTheme = selectedTheme,
                    OldCustomColor = previous.CustomColor,
                    NewCustomColor = selectedColor
                });
            await db.SaveChangesAsync(cancellationToken);
        }

        if (wantsJson)
        {
            return new JsonResult(new { theme = selectedTheme, customColor = selectedColor });
        }

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToPage("/Dashboard/Index");
    }
}
