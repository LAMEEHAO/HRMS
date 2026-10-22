using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class MyCompaniesModel(CompanyBrowseService browse, CompanyBrowseAccess access,
    INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public CompanyBrowseResult Results { get; private set; } = new([], 0, 1, 1);
    public bool CanViewDirectory { get; private set; }
    public bool CanCreateCompany { get; private set; }
    public bool CanEditCompany { get; private set; }
    public bool CanViewCompany { get; private set; }
    [TempData] public string? SuccessMessage { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public int PageNumber { get; set; } = 1;
    public IActionResult OnPost() => StatusCode(405);
    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken ct)
    {
        if (!await access.HasActiveAccountAsync(User, ct)
            || await navigation.GetModuleAccessAsync(User, CompanyBrowseAccess.MineSlug, ct) == null) return Forbid();
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();
        if (roleDashboard != Definition.Slug)
            return RedirectToPage(new { roleDashboard = Definition.Slug, Search, Status, PageNumber });
        Results = await browse.LoadAsync(User, false, Search, Status, PageNumber, ct);
        CanViewDirectory = await access.CanViewDirectoryAsync(User, ct);
        var management = await navigation.GetModuleAccessAsync(User, "company", ct);
        CanViewCompany = management != null;
        CanCreateCompany = management?.CanCreate == true;
        CanEditCompany = management?.CanEdit == true;
        return Page();
    }
}
