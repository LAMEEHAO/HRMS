using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// While the signed-in account must change its password (dbo.users.must_change_password),
/// every request except the change-password page, sign-out and static files is stopped:
/// a normal GET is redirected to /ChangePassword, anything else (POST, AJAX/JSON) gets 403.
/// That covers dashboard URLs typed directly, page handlers and the company chooser.
///
/// The database flag is the gate, read once per request: a flag set by an administrator
/// is honoured even when the cookie has no claim, and a stale must_change_password claim
/// (password already changed in another session) is removed from the cookie.
///
/// Registered right after UseAuthentication and before CompanyContextGuardMiddleware, so
/// company selection (ChooseCompany GET/POST) cannot be used to bypass it. The change page
/// itself needs no company: CompanyContextGuardMiddleware lets /ChangePassword through
/// without forcing the chooser, but still signs out disabled accounts.
/// </summary>
public sealed class MustChangePasswordMiddleware(RequestDelegate next, ILogger<MustChangePasswordMiddleware> logger)
{
    public const string ClaimType = "must_change_password";
    public const string ChangePasswordPath = "/ChangePassword";
    /// <summary>HttpContext.Items key holding the per-request result (bool).</summary>
    public const string ItemKey = "hrms:must-change-password";

    private static readonly PathString[] AlwaysAllowed =
    [
        new(ChangePasswordPath), new("/Logout"), new("/Error"), new("/Language"), new("/i18n"),
        new("/css"), new("/js"), new("/lib"), new("/images"), new("/favicon.ico"), new("/_framework")
    ];

    public async Task InvokeAsync(HttpContext context, HrmsDbContext db)
    {
        if (context.User.Identity?.IsAuthenticated != true
            || context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.RazorPages.PageActionDescriptor>()?.ViewEnginePath is "/Recruitment/Candidate" or "/Recruitment/Apply" or "/Recruitment/VerifyApplication" or "/Recruitment/ApplicationStatus")
        {
            await next(context);
            return;
        }

        var mustChange = await RequiresChangeAsync(context, db);
        if (!mustChange)
        {
            if (context.User.HasClaim(claim => claim.Type == ClaimType)) await RemoveStaleClaimAsync(context);
            await next(context);
            return;
        }

        if (IsAllowed(context.Request.Path))
        {
            await next(context);
            return;
        }

        if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) && !IsScriptRequest(context.Request))
        {
            var returnUrl = context.Request.PathBase + context.Request.Path + context.Request.QueryString;
            context.Response.Redirect($"{context.Request.PathBase}{ChangePasswordPath}?returnUrl={Uri.EscapeDataString(returnUrl)}");
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        if (AcceptsJson(context.Request))
        {
            await context.Response.WriteAsJsonAsync(new
            {
                succeeded = false,
                message = HrmsLogin.Services.Localization.Loc.T("Change your password before continuing."),
                redirectUrl = context.Request.PathBase + ChangePasswordPath
            }, context.RequestAborted);
        }
    }

    /// <summary>
    /// The current account's must_change_password flag, cached for the request. Uses the
    /// cookie claim only when the principal has no numeric user id. When the database
    /// cannot be read it fails closed and returns true.
    /// </summary>
    public static async Task<bool> RequiresChangeAsync(HttpContext context, HrmsDbContext db)
    {
        if (context.Items.TryGetValue(ItemKey, out var cached) && cached is bool known) return known;
        var claimSaysSo = context.User.HasClaim(claim => claim.Type == ClaimType && claim.Value == "true");
        bool result;
        if (!long.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.Integer, CultureInfo.InvariantCulture, out var userId))
        {
            result = claimSaysSo;
        }
        else if (context.Items.TryGetValue(SessionStamp.RequestUserItemKey, out var userObj)
            && userObj is RequestUserSnapshot snapshot
            && snapshot.UserId == userId)
        {
            result = snapshot.MustChangePassword;
        }
        else
        {
            try
            {
                result = await db.Users.AsNoTracking()
                    .Where(user => user.Id == userId)
                    .Select(user => user.MustChangePassword)
                    .FirstOrDefaultAsync(context.RequestAborted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Fail closed: an unreadable flag is treated as "must change", so an
                // administrator-set flag is never skipped because the cookie lacks the claim.
                context.RequestServices.GetService<ILogger<MustChangePasswordMiddleware>>()
                    ?.LogError(ex, "Failed to read the must-change-password flag; treating the account as must-change.");
                result = true;
            }
        }
        context.Items[ItemKey] = result;
        return result;
    }

    /// <summary>True for the paths a must-change account may still reach.</summary>
    public static bool IsAllowed(PathString path) => AlwaysAllowed.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));

    private static bool IsScriptRequest(HttpRequest request) =>
        string.Equals(request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase) || AcceptsJson(request);

    private static bool AcceptsJson(HttpRequest request) =>
        request.Headers.Accept.Any(value => value?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true);

    private async Task RemoveStaleClaimAsync(HttpContext context)
    {
        var authentication = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authentication.Succeeded || authentication.Principal is null) return;
        var identity = new ClaimsIdentity(
            authentication.Principal.Claims.Where(claim => claim.Type != ClaimType),
            CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, authentication.Properties);
        context.User = principal;
        logger.LogInformation("Removed a stale must-change-password claim.");
    }
}
