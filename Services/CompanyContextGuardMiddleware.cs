using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace HrmsLogin.Services;

/// <summary>
/// Keeps the signed company claim aligned with the companies the account may
/// currently use. This also upgrades cookies issued before company context was
/// introduced and prevents a revoked company from remaining active.
/// </summary>
public sealed class CompanyContextGuardMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(
        HttpContext context,
        ICompanyContextService companyContext)
    {
        if (context.User.Identity?.IsAuthenticated != true
            || context.Request.Path.StartsWithSegments("/Login")
            || context.Request.Path.StartsWithSegments("/ForgotPassword")
            || context.Request.Path.StartsWithSegments("/ResetPassword"))
        {
            await next(context);
            return;
        }

        if (!long.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            await SignOutAndRedirectAsync(context);
            return;
        }

        var choices = await companyContext.GetAllowedAsync(userId, context.RequestAborted);
        if (choices.Count == 0)
        {
            await SignOutAndRedirectAsync(context);
            return;
        }

        var activeCompanyId = context.User.GetCompanyId();
        if (activeCompanyId.HasValue && choices.Any(choice => choice.Id == activeCompanyId.Value))
        {
            await next(context);
            return;
        }

        if (choices.Count == 1)
        {
            await ReplaceCompanyClaimsAsync(context, choices[0], canSwitch: false);
            await next(context);
            return;
        }

        // The chooser itself must remain reachable when no valid company is in
        // the cookie. Every other protected request is returned to the chooser.
        // The forced password change and sign-out need no company; sending them to the
        // chooser would loop, because MustChangePasswordMiddleware (which runs first)
        // sends the chooser back to the change page.
        if (context.Request.Path.StartsWithSegments("/ChooseCompany")
            || context.Request.Path.StartsWithSegments(MustChangePasswordMiddleware.ChangePasswordPath)
            || context.Request.Path.StartsWithSegments("/Logout"))
        {
            await next(context);
            return;
        }

        var returnUrl = context.Request.PathBase + context.Request.Path + context.Request.QueryString;
        context.Response.Redirect($"/ChooseCompany?returnUrl={Uri.EscapeDataString(returnUrl)}");
    }

    private static async Task ReplaceCompanyClaimsAsync(
        HttpContext context,
        CompanyChoice company,
        bool canSwitch)
    {
        var authentication = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authentication.Succeeded || authentication.Principal is null)
        {
            await SignOutAndRedirectAsync(context);
            return;
        }

        var retainedClaims = authentication.Principal.Claims.Where(claim => claim.Type is not (
            CompanyClaims.CompanyId or CompanyClaims.CompanyCode or CompanyClaims.CompanyName
            or CompanyClaims.CanSwitch or CompanyClaims.LegacyWorkspaceScope));
        var identity = new ClaimsIdentity(retainedClaims, CookieAuthenticationDefaults.AuthenticationScheme);
        identity.AddClaims(CompanyClaims.Build(company, canSwitch));
        var principal = new ClaimsPrincipal(identity);

        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            authentication.Properties);
        context.User = principal;
    }

    private static async Task SignOutAndRedirectAsync(HttpContext context)
    {
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        context.Response.Redirect("/Login");
    }
}
