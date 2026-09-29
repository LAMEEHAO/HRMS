using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

public sealed record DashboardShortcut(int Index, string GroupTitle, string Slug, string Initial);

public sealed record DashboardModuleSummary(
    string Title,
    string Initial,
    int PageCount,
    string FirstPageSlug,
    string SearchText);

[Authorize]
public sealed class RoleModel(
    INavigationPermissionService navigation,
    IRoleDashboardResolver dashboardResolver) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public string Email { get; private set; } = string.Empty;
    public long UserId { get; private set; }
    public long? EmployeeId { get; private set; }
    public int ModuleCount { get; private set; }
    public int PageCount { get; private set; }
    public string? ModuleSetupSlug { get; private set; }
    public string? AccessRightSetupSlug { get; private set; }
    public IReadOnlyList<DashboardShortcut> FeaturedShortcuts { get; private set; } = [];
    public IReadOnlyList<DashboardModuleSummary> ModuleSummaries { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        Email = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "Unknown";
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Forbid();
        UserId = userId;
        EmployeeId = long.TryParse(User.FindFirstValue("employee_id"), out var employeeId) ? employeeId : null;
        ModuleCount = Definition.Groups.Count;
        PageCount = Definition.Groups.Sum(group => group.Items.Count(item => !item.IsSection));

        var shortcuts = new List<DashboardShortcut>(3);
        var summaries = new List<DashboardModuleSummary>(Definition.Groups.Count);
        foreach (var group in Definition.Groups)
        {
            var pages = group.Items.Where(item => !item.IsSection).ToList();
            var firstPage = pages.FirstOrDefault();
            if (firstPage is null) continue;

            ModuleSetupSlug ??= pages.FirstOrDefault(page =>
                page.Slug.Equals("module-setup", StringComparison.OrdinalIgnoreCase))?.Slug;
            AccessRightSetupSlug ??= pages.FirstOrDefault(page =>
                page.Slug.Equals("access-right-setup", StringComparison.OrdinalIgnoreCase))?.Slug;

            summaries.Add(new DashboardModuleSummary(
                group.Title,
                group.Title[..1],
                pages.Count,
                firstPage.Slug,
                $"{group.Title} {string.Join(' ', pages.Select(page => page.Title))}"));

            if (shortcuts.Count < 3)
            {
                shortcuts.Add(new DashboardShortcut(
                    shortcuts.Count,
                    group.Title,
                    firstPage.Slug,
                    group.Title[..1]));
            }
        }

        FeaturedShortcuts = shortcuts;
        ModuleSummaries = summaries;

        return Page();
    }
}
