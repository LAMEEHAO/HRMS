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
    public async Task InvokeAsync(HttpContext context, ICompanyContextService companyContext,
        HrmsLogin.Data.HrmsDbContext db, ICompanyTimeService companyTime)
    {
        if (context.User.Identity?.IsAuthenticated != true
            || context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.RazorPages.PageActionDescriptor>()?.ViewEnginePath is "/Recruitment/Candidate" or "/Recruitment/Apply" or "/Recruitment/VerifyApplication" or "/Recruitment/ApplicationStatus" or "/Careers/Index" or "/Careers/Detail"
            || context.Request.Path.StartsWithSegments("/careers", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.StartsWithSegments("/sitemap.xml", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.StartsWithSegments("/robots.txt", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.StartsWithSegments("/Login")
            || context.Request.Path.StartsWithSegments("/ForgotPassword")
            || context.Request.Path.StartsWithSegments("/ResetPassword")
            || context.Request.Path.StartsWithSegments("/Language")
        )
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
        var activeCompany = activeCompanyId.HasValue
            ? choices.FirstOrDefault(choice => choice.Id == activeCompanyId.Value)
            : null;
        if (activeCompany is not null)
        {
            if (db.CompanyAuthorizationEnabled && context.User.Identity is ClaimsIdentity currentIdentity)
                await CompanyRoleClaims.RefreshAsync(db, currentIdentity, userId, activeCompany.Id, companyTime, context.RequestAborted);
            var shouldAllowSwitching = choices.Count > 1;
            var claimsAreCurrent =
                string.Equals(
                    context.User.FindFirstValue(CompanyClaims.CanSwitch),
                    shouldAllowSwitching ? "true" : "false",
                    StringComparison.OrdinalIgnoreCase
                )
                && context.User.FindFirstValue(CompanyClaims.CompanyCode) == activeCompany.Code
                && context.User.FindFirstValue(CompanyClaims.CompanyName) == activeCompany.Name;
            if (!claimsAreCurrent)
                await ReplaceCompanyClaimsAsync(context, activeCompany, shouldAllowSwitching);
            await next(context);
            return;
        }

        // Missing and revoked company claims are repaired to the same effective
        // default used at login. The chooser remains an explicit switcher in the
        // header, never a mandatory stop in the login flow.
        var startingCompany = CompanyContextService.SelectDefault(choices)!;
        await ReplaceCompanyClaimsAsync(context, startingCompany, choices.Count > 1);
        await next(context);
    }

    private static async Task ReplaceCompanyClaimsAsync(
        HttpContext context,
        CompanyChoice company,
        bool canSwitch
    )
    {
        var authentication = await context.AuthenticateAsync(
            CookieAuthenticationDefaults.AuthenticationScheme
        );
        if (!authentication.Succeeded || authentication.Principal is null)
        {
            await SignOutAndRedirectAsync(context);
            return;
        }

        var retainedClaims = authentication.Principal.Claims.Where(claim =>
            claim.Type
                is not (
                    CompanyClaims.CompanyId
                    or CompanyClaims.CompanyCode
                    or CompanyClaims.CompanyName
                    or CompanyClaims.CanSwitch
                    or CompanyClaims.LegacyWorkspaceScope
                )
        );
        var identity = new ClaimsIdentity(
            retainedClaims,
            CookieAuthenticationDefaults.AuthenticationScheme
        );
        identity.AddClaims(CompanyClaims.Build(company, canSwitch));
        if (long.TryParse(identity.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId))
            await CompanyRoleClaims.RefreshAsync(context.RequestServices.GetRequiredService<HrmsLogin.Data.HrmsDbContext>(),
                identity, userId, company.Id, context.RequestServices.GetRequiredService<ICompanyTimeService>(), context.RequestAborted);
        var principal = new ClaimsPrincipal(identity);

        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            authentication.Properties
        );
        context.User = principal;
    }

    private static async Task SignOutAndRedirectAsync(HttpContext context)
    {
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        context.Response.Redirect("/Login");
    }
}
