using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// Ends every other session of an account when its password changes. Sign-in stores the
/// account's PasswordChangedAt (as UTC ticks) in the cookie; on each request the cookie's value
/// is compared with the database. A password reset or change moves PasswordChangedAt, so
/// cookies issued before it are rejected. A cookie without the claim counts as "never changed",
/// so sessions issued before this feature are kept only for accounts that never changed a password.
/// </summary>
public static class SessionStamp
{
    public const string ClaimType = "pwd_stamp";

    public static string ValueFor(DateTimeOffset? passwordChangedAt) =>
        (passwordChangedAt?.UtcTicks ?? 0).ToString(CultureInfo.InvariantCulture);

    public static Claim ClaimFor(DateTimeOffset? passwordChangedAt) => new(ClaimType, ValueFor(passwordChangedAt));

    /// <summary>Wired to <c>CookieAuthenticationEvents.OnValidatePrincipal</c>.</summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        if (principal is null || !long.TryParse(
                principal.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.Integer, CultureInfo.InvariantCulture, out var userId))
        {
            await RejectAsync(context);
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<HrmsDbContext>();
        var found = await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new { user.PasswordChangedAt })
            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

        var current = found is null ? null : ValueFor(found.PasswordChangedAt);
        var issued = principal.FindFirstValue(ClaimType) ?? ValueFor(null);
        if (current is null || !string.Equals(current, issued, StringComparison.Ordinal))
        {
            await RejectAsync(context);
        }
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }
}
