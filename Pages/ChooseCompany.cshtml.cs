using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages;

[Authorize]
public sealed class ChooseCompanyModel(
    ICompanyContextService companyContext,
    IRoleDashboardResolver dashboardResolver,
    ISystemParameterService systemParameters,
    IHrmsAuditWriter audit,
    HrmsDbContext db) : PageModel
{
    public IReadOnlyList<CompanyChoice> Choices { get; private set; } = [];
    public long? ActiveCompanyId => User.GetCompanyId();
    public bool IsGlobalActive => User.IsGlobalWorkspace();
    public bool CanAccessGlobal { get; private set; }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ScopeNotice { get; set; }

    public string? ScopeNoticeMessage => ScopeNotice switch
    {
        "company-required" => "This function belongs to a company workspace. Choose the company whose records you want to work with.",
        "global-required" => "This function is managed from Global Workspace. Switch to Global to continue.",
        _ => null
    };

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Choices = await LoadAsync(cancellationToken);
        CanAccessGlobal = await companyContext.CanAccessGlobalAsync(GetUserId(), cancellationToken);
        if (Choices.Count == 0) return Forbid();

        // A single-company user has no decision to make. The company was
        // already placed in their signed authentication cookie at login.
        return Choices.Count == 1 && !CanAccessGlobal ? LocalRedirect(SafeReturnUrl()) : Page();
    }

    public async Task<IActionResult> OnPostSwitchAsync(long companyId, CancellationToken cancellationToken)
    {
        Choices = await LoadAsync(cancellationToken);
        CanAccessGlobal = await companyContext.CanAccessGlobalAsync(GetUserId(), cancellationToken);
        var selected = Choices.FirstOrDefault(company => company.Id == companyId);
        if (selected is null) return Forbid();

        var authentication = await HttpContext.AuthenticateAsync(
            CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authentication.Succeeded || authentication.Principal is null)
            return Challenge();

        var previousCompanyId = authentication.Principal.GetCompanyId();
        var previousScope = authentication.Principal.FindFirstValue(CompanyClaims.WorkspaceScope);

        var retainedClaims = authentication.Principal.Claims.Where(claim => claim.Type is not (
            CompanyClaims.CompanyId or CompanyClaims.CompanyCode or CompanyClaims.CompanyName
            or CompanyClaims.CanSwitch or CompanyClaims.WorkspaceScope));
        var identity = new ClaimsIdentity(retainedClaims, CookieAuthenticationDefaults.AuthenticationScheme);
        identity.AddClaims(CompanyClaims.Build(selected, Choices.Count > 1 || CanAccessGlobal));
        var principal = new ClaimsPrincipal(identity);
        HttpContext.User = principal;

        var runtimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        authentication.Properties.IssuedUtc = now;
        authentication.Properties.ExpiresUtc = now.AddMinutes(runtimeParameters.SessionTimeoutMinutes);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            authentication.Properties);

        audit.Record(
            "CompanySwitch",
            AuditAction.Update,
            GetUserId(),
            $"Switched active company to {selected.Code}.",
            new { FromCompanyId = previousCompanyId, FromScope = previousScope, ToCompanyId = selected.Id, ToScope = WorkspaceScopes.Company });
        await db.SaveChangesAsync(cancellationToken);

        return LocalRedirect(SafeReturnUrl());
    }

    public async Task<IActionResult> OnPostGlobalAsync(CancellationToken cancellationToken)
    {
        Choices = await LoadAsync(cancellationToken);
        CanAccessGlobal = await companyContext.CanAccessGlobalAsync(GetUserId(), cancellationToken);
        if (!CanAccessGlobal) return Forbid();

        var authentication = await HttpContext.AuthenticateAsync(
            CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authentication.Succeeded || authentication.Principal is null)
            return Challenge();

        var previousCompanyId = authentication.Principal.GetCompanyId();
        var previousScope = authentication.Principal.FindFirstValue(CompanyClaims.WorkspaceScope);

        var retainedClaims = authentication.Principal.Claims.Where(claim => claim.Type is not (
            CompanyClaims.CompanyId or CompanyClaims.CompanyCode or CompanyClaims.CompanyName
            or CompanyClaims.CanSwitch or CompanyClaims.WorkspaceScope));
        var identity = new ClaimsIdentity(retainedClaims, CookieAuthenticationDefaults.AuthenticationScheme);
        identity.AddClaims(CompanyClaims.BuildGlobal(canSwitch: Choices.Count > 0));
        var principal = new ClaimsPrincipal(identity);
        HttpContext.User = principal;

        var runtimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        authentication.Properties.IssuedUtc = now;
        authentication.Properties.ExpiresUtc = now.AddMinutes(runtimeParameters.SessionTimeoutMinutes);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            authentication.Properties);

        audit.Record(
            "WorkspaceSwitch",
            AuditAction.Update,
            GetUserId(),
            "Switched active workspace to Global — All Companies.",
            new { FromCompanyId = previousCompanyId, FromScope = previousScope, ToScope = WorkspaceScopes.Global });
        await db.SaveChangesAsync(cancellationToken);

        return LocalRedirect(SafeReturnUrl());
    }

    private Task<IReadOnlyList<CompanyChoice>> LoadAsync(CancellationToken cancellationToken) =>
        companyContext.GetAllowedAsync(GetUserId(), cancellationToken);

    private long GetUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : throw new InvalidOperationException("The signed-in account has no user identifier.");

    private string SafeReturnUrl() =>
        !string.IsNullOrWhiteSpace(ReturnUrl) && Url.IsLocalUrl(ReturnUrl)
            ? ReturnUrl
            : dashboardResolver.Resolve(User.FindFirstValue(ClaimTypes.Role) ?? string.Empty);
}
