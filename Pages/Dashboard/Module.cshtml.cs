using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class ModuleModel(
    IRoleDashboardCatalog catalog,
    INavigationPermissionService navigation,
    IRoleDashboardResolver dashboardResolver) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public DashboardModuleMatch Module { get; private set; } = null!;

    /// <summary>
    /// The user's rights on this page, resolved from role_module_permissions. Null
    /// while Navigation:DatabaseDriven is off.
    /// </summary>
    public ModuleAccess? Access { get; private set; }

    public async Task<IActionResult> OnGetAsync(
        string roleDashboard,
        string moduleSlug,
        CancellationToken cancellationToken)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        // Authorisation gate. When the sidebar is database-driven, a page the user
        // has no can_view grant on must not be reachable by typing its URL either.
        // This runs before the redirects below so the dedicated setup pages are
        // covered by the same check.
        if (navigation.IsDatabaseDriven)
        {
            Access = await navigation.GetModuleAccessAsync(User, moduleSlug, cancellationToken);
            if (Access is null) return Forbid();
        }

        if (moduleSlug.Equals("company", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN", "HR_MANAGER"))
        {
            return RedirectToPage("/Dashboard/Company", new { roleDashboard });
        }

        if (moduleSlug.Equals("module-setup", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN"))
        {
            return RedirectToPage("/Dashboard/ModuleSetup", new { roleDashboard });
        }

        if (moduleSlug.Equals("user-group-setup", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN"))
        {
            return RedirectToPage("/Dashboard/UserGroupSetup", new { roleDashboard });
        }

        if (moduleSlug.Equals("access-right-setup", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN"))
        {
            return RedirectToPage("/Dashboard/AccessRightSetup", new { roleDashboard });
        }

        if (moduleSlug.Equals("user-access-group-setup", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN"))
        {
            return RedirectToPage("/Dashboard/UserAccessGroupSetup", new { roleDashboard });
        }

        Module = FindModule(roleCode, moduleSlug)!;
        return Module is null ? Forbid() : Page();
    }

    /// <summary>
    /// While the menu is database-driven the permission grant is the authority, so
    /// the hard-coded role list is only consulted in the legacy mode.
    /// </summary>
    private bool IsAllowed(string roleCode, params string[] roleCodes) =>
        navigation.IsDatabaseDriven || roleCodes.Contains(roleCode, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The placeholder page needs a group title and an item title. Prefer the
    /// resolved definition (database-driven or not) and only fall back to the
    /// hard-coded catalog if the slug is not in it.
    /// </summary>
    private DashboardModuleMatch? FindModule(string roleCode, string moduleSlug)
    {
        foreach (var group in Definition.Groups)
        {
            var item = group.Items.FirstOrDefault(x =>
                !x.IsSection && x.Slug.Equals(moduleSlug, StringComparison.OrdinalIgnoreCase));
            if (item is not null) return new DashboardModuleMatch(group, item);
        }

        return catalog.FindModule(roleCode, moduleSlug);
    }
}
