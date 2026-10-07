using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages;

/// <summary>
/// The signed-in user's own password change. Reached automatically (and exclusively,
/// see <see cref="MustChangePasswordMiddleware"/>) while the account must replace the
/// Global default new-user password. Not under /Dashboard, so it needs no company context.
/// </summary>
[Authorize]
[AutoValidateAntiforgeryToken]
public sealed class ChangePasswordModel(
    PasswordChangeService passwords,
    IRoleDashboardResolver dashboardResolver,
    HrmsDbContext db) : PageModel
{
    [BindProperty, Required(ErrorMessage = "Enter your current password."), DataType(DataType.Password)]
    public string CurrentPassword { get; set; } = string.Empty;

    [BindProperty, Required(ErrorMessage = "Enter a new password."), DataType(DataType.Password)]
    [RegularExpression(PasswordPolicy.Pattern, ErrorMessage = PasswordPolicy.Message)]
    public string NewPassword { get; set; } = string.Empty;

    [BindProperty, Required(ErrorMessage = "Confirm your new password."), DataType(DataType.Password)]
    [Compare(nameof(NewPassword), ErrorMessage = PasswordChangeService.MismatchMessage)]
    public string ConfirmPassword { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public bool IsForced { get; private set; }
    public bool IsLocked { get; private set; }
    public string? ErrorMessage { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        IsForced = await MustChangePasswordMiddleware.RequiresChangeAsync(HttpContext, db);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        IsForced = await MustChangePasswordMiddleware.RequiresChangeAsync(HttpContext, db);
        if (!ModelState.IsValid) return Page();
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.Integer, CultureInfo.InvariantCulture, out var userId))
            return Challenge();

        var result = await passwords.ChangeAsync(userId, CurrentPassword, NewPassword, ConfirmPassword, cancellationToken);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Error;
            if (result.AccountLocked)
            {
                // The session ends with the lock, exactly as a locked sign-in would.
                IsLocked = true;
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
            return Page();
        }

        // Re-issue the cookie without the must-change flag and with the new password stamp,
        // so this session survives the change while every other session of the account ends.
        // Every other claim (role, employee and company context) and the cookie lifetime are kept.
        var authentication = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (authentication.Succeeded && authentication.Principal is not null)
        {
            var changedAt = await db.Users.AsNoTracking().Where(user => user.Id == userId)
                .Select(user => user.PasswordChangedAt).FirstOrDefaultAsync(cancellationToken);
            var identity = new ClaimsIdentity(
                authentication.Principal.Claims
                    .Where(claim => claim.Type != MustChangePasswordMiddleware.ClaimType && claim.Type != SessionStamp.ClaimType)
                    .Append(SessionStamp.ClaimFor(changedAt)),
                CookieAuthenticationDefaults.AuthenticationScheme);
            var principal = new ClaimsPrincipal(identity);
            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, authentication.Properties);
            HttpContext.User = principal;
        }
        HttpContext.Items[MustChangePasswordMiddleware.ItemKey] = false;

        // Same destination Login uses: the requested local page, otherwise the role dashboard.
        var target = !string.IsNullOrWhiteSpace(ReturnUrl) && Url.IsLocalUrl(ReturnUrl)
                     && !ReturnUrl.StartsWith(MustChangePasswordMiddleware.ChangePasswordPath, StringComparison.OrdinalIgnoreCase)
            ? ReturnUrl
            : dashboardResolver.Resolve(User.FindFirstValue(ClaimTypes.Role) ?? string.Empty);
        return LocalRedirect(target);
    }
}
