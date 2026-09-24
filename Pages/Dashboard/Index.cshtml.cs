using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class IndexModel(IRoleDashboardResolver dashboardResolver) : PageModel
{
    public IActionResult OnGet()
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var destination = dashboardResolver.Resolve(roleCode);
        return destination.Equals("/Dashboard", StringComparison.OrdinalIgnoreCase)
            ? Forbid()
            : LocalRedirect(destination);
    }
}
