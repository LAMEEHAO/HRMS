using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Accounting;

/// <summary>
/// Shared by the Accounting pages. Works out what the signed-in user may do on one module slug,
/// using the same module rights as the sidebar (Access Right Setup).
/// </summary>
public abstract class AccountingPageModel : PageModel
{
    protected readonly HrmsDbContext Db;
    private readonly ICurrentCompanyContext _companyContext;
    private readonly INavigationPermissionService? _navigation;

    protected AccountingPageModel(
        HrmsDbContext db,
        ICurrentCompanyContext companyContext,
        INavigationPermissionService? navigation
    )
    {
        Db = db;
        _companyContext = companyContext;
        _navigation = navigation;
    }

    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanDelete { get; private set; }

    /// <summary>Issue purchase orders; post bills; issue invoices.</summary>
    public bool CanApprove { get; private set; }

    protected long CompanyId => _companyContext.RequireCompanyId();

    protected string CurrentUserName =>
        User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";

    /// <summary>What the signed-in user may do on one module.</summary>
    protected sealed record Rights(bool Create, bool Edit, bool Delete, bool Approve);

    /// <summary>The user's rights on a module slug, or null when they cannot open it.</summary>
    protected async Task<Rights?> GetRightsAsync(string moduleSlug)
    {
        if (_navigation?.IsDatabaseDriven != true)
        {
            var admin = User.IsInRole("HR_MANAGER") || User.IsInRole("SYSTEM_DEVELOPER");
            return admin ? new Rights(true, true, true, true) : null;
        }

        var access = await _navigation.GetModuleAccessAsync(
            User,
            moduleSlug,
            HttpContext.RequestAborted
        );

        if (access == null)
            return null;

        var system = access.IsSystemAccount;
        return new Rights(
            system || access.CanCreate,
            system || access.CanEdit,
            system || access.CanDelete,
            system || access.CanApprove
        );
    }

    /// <summary>Sets CanCreate / CanEdit / ... for this page. False when the user may not open it.</summary>
    protected async Task<bool> ResolveAccessAsync(string moduleSlug)
    {
        var rights = await GetRightsAsync(moduleSlug);
        if (rights == null)
            return false;

        CanCreate = rights.Create;
        CanEdit = rights.Edit;
        CanDelete = rights.Delete;
        CanApprove = rights.Approve;
        return true;
    }
}
