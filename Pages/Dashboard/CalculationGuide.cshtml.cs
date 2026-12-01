using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class CalculationGuideModel(INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken ct)
    {
        var definition = await navigation.GetDefinitionAsync(User, ct);
        if (definition == null || !definition.Groups.SelectMany(group => group.Items)
                .Any(item => item.Slug == "calculation-guide"))
            return Forbid();

        Definition = definition;
        return string.Equals(roleDashboard, definition.Slug, StringComparison.OrdinalIgnoreCase)
            ? Page()
            : RedirectToPage(new { roleDashboard = definition.Slug });
    }
}
