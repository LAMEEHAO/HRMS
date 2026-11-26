using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class IndexModel : PageModel
{
    public IActionResult OnGet(string? roleDashboard, string? tab)
    {
        return (tab?.ToLowerInvariant()) switch
        {
            "my-learning" or "my-training" => RedirectToPage("/Learning/MyTraining", new { roleDashboard }),
            "manage" or "courses" or "admin" => RedirectToPage("/Learning/Manage", new { roleDashboard }),
            "assign" or "assign-users" or "learning-assign-users" => RedirectToPage("/Learning/AssignUsers", new { roleDashboard }),
            "records" or "training-records" => RedirectToPage("/Learning/Records", new { roleDashboard }),
            _ => RedirectToPage("/Learning/Catalog", new { roleDashboard })
        };
    }
}
