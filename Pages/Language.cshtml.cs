using System.Security.Claims;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages;

/// <summary>Language switcher target: remembers the choice in a cookie and, when signed in, on the user.</summary>
[AllowAnonymous]
public sealed class LanguageModel(UserLanguagePreferenceService preferences) : PageModel
{
    public IActionResult OnGet(string? returnUrl) => LocalRedirect(SafeReturnUrl(returnUrl));

    public async Task<IActionResult> OnPostAsync(string culture, string? returnUrl, CancellationToken cancellationToken)
    {
        var normalized = AppCultures.Normalize(culture);
        if (normalized is null) return BadRequest();

        RequestLanguageMiddleware.WriteCookie(Response, normalized, Request.IsHttps);
        if (User.Identity?.IsAuthenticated == true && long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            await preferences.SetAsync(userId, normalized, cancellationToken);

        if (Request.Headers.Accept.Any(v => v?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true))
            return new JsonResult(new { culture = normalized });

        return LocalRedirect(SafeReturnUrl(returnUrl));
    }

    private string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/";
}
