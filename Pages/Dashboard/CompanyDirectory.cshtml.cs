using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class CompanyDirectoryModel(CompanyBrowseService browse, CompanyBrowseAccess access,
    INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public CompanyBrowseResult Results { get; private set; } = new([], 0, 1, 1);
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public int PageNumber { get; set; } = 1;
    public IActionResult OnPost() => StatusCode(405);
    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken ct)
    {
        if (!await access.CanViewDirectoryAsync(User, ct)) return Forbid();
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();
        if (roleDashboard != Definition.Slug)
            return RedirectToPage(new { roleDashboard = Definition.Slug, Search, Status, PageNumber });
        Results = await browse.LoadAsync(User, true, Search, Status, PageNumber, ct);
        return Page();
    }
}
