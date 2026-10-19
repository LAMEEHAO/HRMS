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
    public const string SessionTimeoutItemKey = "session_timeout_minutes";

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
            .Select(user => new { user.PasswordChangedAt, user.IsActive, user.DeletedAt, user.LockedAt })
            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

        var current = found is null ? null : ValueFor(found.PasswordChangedAt);
        var issued = principal.FindFirstValue(ClaimType) ?? ValueFor(null);
        if (current is null || found?.IsActive != true || found.DeletedAt != null || found.LockedAt != null
            || !string.Equals(current, issued, StringComparison.Ordinal))
        {
            await RejectAsync(context);
            return;
        }

        var currentUtc = DateTimeOffset.UtcNow;
        var revocations = context.HttpContext.RequestServices.GetService<EmergencyLoginRevocationChecker>();
        var started = EmergencyAccessService.LoginBirth(principal.FindFirstValue(EmergencyAccessService.LoginStartedClaim))
            ?? context.Properties.IssuedUtc;
        if (revocations != null && await revocations.IsRevokedAsync(userId, started, context.HttpContext.RequestAborted))
        { await RejectAsync(context); return; }
        var companyId = principal.GetCompanyId();

        var timeoutSettingJson = await db.SystemSettings.AsNoTracking()
            .Where(s => s.SettingKey == "parameter.session_timeout" && s.DeletedAt == null && s.IsActive
                && (s.CompanyId == companyId || s.CompanyId == null))
            .OrderByDescending(s => s.CompanyId)
            .Select(s => s.ValueJson)
            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

        int timeoutMinutes = 480;
        if (!string.IsNullOrWhiteSpace(timeoutSettingJson))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(timeoutSettingJson);
                if (doc.RootElement.TryGetProperty("value", out var valProp)
                    && int.TryParse(valProp.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedDbTimeout)
                    && parsedDbTimeout >= 5)
                {
                    timeoutMinutes = parsedDbTimeout;
                }
            }
            catch (System.Text.Json.JsonException) { }
        }
        else if (context.Properties.Items.TryGetValue(SessionTimeoutItemKey, out var timeoutStr)
            && int.TryParse(timeoutStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedTimeout)
            && parsedTimeout >= 5)
        {
            timeoutMinutes = parsedTimeout;
        }
        else if (context.Properties.ExpiresUtc.HasValue && context.Properties.IssuedUtc.HasValue
                 && context.Properties.ExpiresUtc.Value > context.Properties.IssuedUtc.Value)
        {
            timeoutMinutes = (int)Math.Max(5, Math.Round((context.Properties.ExpiresUtc.Value - context.Properties.IssuedUtc.Value).TotalMinutes));
        }

        var issuedUtc = context.Properties.IssuedUtc ?? currentUtc;
        var lifetime = TimeSpan.FromMinutes(timeoutMinutes);

        if (currentUtc - issuedUtc >= lifetime
            || (context.Properties.ExpiresUtc.HasValue && context.Properties.ExpiresUtc.Value <= currentUtc))
        {
            await RejectAsync(context);
            return;
        }

        if (context.Properties.AllowRefresh != false)
        {
            var elapsed = currentUtc - issuedUtc;
            if (elapsed >= lifetime / 2)
            {
                context.Properties.IssuedUtc = currentUtc;
                context.Properties.ExpiresUtc = currentUtc.Add(lifetime);
                context.Properties.Items[SessionTimeoutItemKey] = timeoutMinutes.ToString(CultureInfo.InvariantCulture);
                context.ShouldRenew = true;
            }
        }
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }
}
