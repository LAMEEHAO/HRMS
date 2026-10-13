using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class MyInterviewsModel(INavigationPermissionService navigation, RecruitmentSecurity security) : PageModel
{
    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var isSystem = string.Equals(roleCode, "SYSTEM_DEVELOPER", StringComparison.OrdinalIgnoreCase)
            || navigation.IsSystemRoleCode(roleCode)
            || await navigation.IsSystemAccountAsync(User, ct);
        var employee = await security.EmployeeIdAsync(ct);

        if (string.IsNullOrWhiteSpace(roleDashboard))
        {
            var definition = await navigation.GetDefinitionAsync(User, ct);
            roleDashboard = definition?.Slug ?? (isSystem ? "hr-manager" : "employee");
        }

        if (isSystem || !employee.HasValue)
        {
            return RedirectToPage("/Dashboard/Recruitment", new { roleDashboard, section = "interviews" });
        }

        return RedirectToPage("/Dashboard/Interviews", new { roleDashboard, Mine = true });
    }
}

