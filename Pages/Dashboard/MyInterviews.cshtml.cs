using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class MyInterviewsModel(INavigationPermissionService navigation) : PageModel
{
    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(roleDashboard))
        {
            var definition = await navigation.GetDefinitionAsync(User, ct);
            roleDashboard = definition?.Slug ?? "employee";
        }
        return RedirectToPage("/Dashboard/Interviews", new { roleDashboard, Mine = true });
    }
}

