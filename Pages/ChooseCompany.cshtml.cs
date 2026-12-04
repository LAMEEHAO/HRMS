using System.Globalization;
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

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ScopeNotice { get; set; }

    public string? ScopeNoticeMessage => ScopeNotice switch
    {
        "company-required" => HrmsLogin.Services.Localization.Loc.T("Choose the company whose records you want to work with."),
        _ => null
    };

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Choices = await LoadAsync(cancellationToken);
        if (Choices.Count == 0) return Forbid();

        // The header opens this selector explicitly, including for a sole company.
        // Login still selects its starting workspace without this extra stop.
        return Page();
    }

    public async Task<IActionResult> OnPostSwitchAsync(long companyId, CancellationToken cancellationToken)
    {
        Choices = await LoadAsync(cancellationToken);
        var selected = Choices.FirstOrDefault(company => company.Id == companyId);
        if (selected is null) return Forbid();

        var authentication = await HttpContext.AuthenticateAsync(
            CookieAuthenticationDefaults.AuthenticationScheme);
        if (!authentication.Succeeded || authentication.Principal is null)
            return Challenge();

        var previousCompanyId = authentication.Principal.GetCompanyId();
        var retainedClaims = authentication.Principal.Claims.Where(claim => claim.Type is not (
            CompanyClaims.CompanyId or CompanyClaims.CompanyCode or CompanyClaims.CompanyName
            or CompanyClaims.CanSwitch or CompanyClaims.LegacyWorkspaceScope));
        var identity = new ClaimsIdentity(retainedClaims, CookieAuthenticationDefaults.AuthenticationScheme);
        identity.AddClaims(CompanyClaims.Build(selected, Choices.Count > 1));
        await CompanyRoleClaims.RefreshAsync(db, identity, userId: long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!),
            companyId, new CompanyTimeService(db, new CurrentCompanyContext(new HttpContextAccessor { HttpContext = HttpContext })), cancellationToken);
        var principal = new ClaimsPrincipal(identity);
        HttpContext.User = principal;

        var runtimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        authentication.Properties.AllowRefresh = true;
        authentication.Properties.IssuedUtc = now;
        authentication.Properties.ExpiresUtc = now.AddMinutes(runtimeParameters.SessionTimeoutMinutes);
        authentication.Properties.Items[SessionStamp.SessionTimeoutItemKey] =
            runtimeParameters.SessionTimeoutMinutes.ToString(CultureInfo.InvariantCulture);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            authentication.Properties);

        audit.Record(
            "CompanySwitch",
            AuditAction.Update,
            GetUserId(),
            $"Switched active company to {selected.Code}.",
            new { FromCompanyId = previousCompanyId, ToCompanyId = selected.Id });
        await db.SaveChangesAsync(cancellationToken);

        return LocalRedirect(ResolveDestination(previousCompanyId, selected.Id));
    }

    private Task<IReadOnlyList<CompanyChoice>> LoadAsync(CancellationToken cancellationToken) =>
        companyContext.GetAllowedAsync(GetUserId(), cancellationToken);

    private long GetUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : throw new InvalidOperationException("The signed-in account has no user identifier.");

    // A local URL may still contain record IDs from the previous company.
    internal string ResolveDestination(long? previousCompanyId, long selectedCompanyId) =>
        previousCompanyId == selectedCompanyId &&
        !string.IsNullOrWhiteSpace(ReturnUrl) && Url.IsLocalUrl(ReturnUrl)
            ? ReturnUrl
            : dashboardResolver.Resolve(User.FindFirstValue(ClaimTypes.Role) ?? string.Empty);
}
