using System.Security.Claims;
using HrmsLogin.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>Shared by forced password change and Profile settings. Retains this cookie's claims/lifetime; revokes other old-stamp sessions.</summary>
public static class PasswordChangeSession
{
    public static async Task<bool> RefreshAsync(HttpContext context, HrmsDbContext db, long userId, CancellationToken ct)
    {
        var authentication = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authentication.Succeeded || authentication.Principal is null
            || authentication.Principal.FindFirstValue(ClaimTypes.NameIdentifier) != userId.ToString(System.Globalization.CultureInfo.InvariantCulture)) return false;
        var changedAt = await db.Users.AsNoTracking().Where(user => user.Id == userId).Select(user => user.PasswordChangedAt).FirstOrDefaultAsync(ct);
        var identity = new ClaimsIdentity(authentication.Principal.Claims
            .Where(claim => claim.Type != MustChangePasswordMiddleware.ClaimType && claim.Type != SessionStamp.ClaimType)
            .Append(SessionStamp.ClaimFor(changedAt)), CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, authentication.Properties);
        context.User = principal; context.Items[MustChangePasswordMiddleware.ItemKey] = false;
        return true;
    }
}
