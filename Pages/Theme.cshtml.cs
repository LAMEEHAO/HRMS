using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages;

[Authorize(Roles = "SYSTEM_DEVELOPER")]
public sealed class ThemeModel(ISystemThemeService themeService) : PageModel
{
    public async Task<IActionResult> OnPostAsync(
        string theme,
        string? customColor,
        string? returnUrl,
        CancellationToken cancellationToken)
    {
        if (!SystemThemes.IsAllowed(theme))
        {
            return BadRequest(new { message = HrmsLogin.Services.Localization.Loc.T("That colour theme is not available.") });
        }

        if (string.Equals(theme, SystemThemes.Custom, StringComparison.OrdinalIgnoreCase) &&
            !SystemThemes.IsValidColor(customColor))
        {
            return BadRequest(new { message = HrmsLogin.Services.Localization.Loc.T("Choose a valid custom colour.") });
        }

        var userId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedUserId)
            ? parsedUserId
            : (long?)null;
        await themeService.SetThemeAsync(theme, customColor, userId, cancellationToken);
        var selectedTheme = SystemThemes.Normalize(theme);
        var selectedColor = SystemThemes.NormalizeColor(customColor);

        if (Request.Headers.Accept.Any(value =>
                value?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true))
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
