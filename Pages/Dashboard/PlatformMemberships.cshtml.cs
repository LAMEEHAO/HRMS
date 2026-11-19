using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class PlatformMembershipsModel(HrmsDbContext db, INavigationPermissionService navigation, PlatformMembershipService service) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanEdit { get; private set; }
    public List<PlatformMembershipService.Member> Members { get; private set; } = [];
    public List<(long Id, string Name)> Groups { get; private set; } = [];
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [TempData] public string? Message { get; set; }
    [BindProperty] public string Email { get; set; } = "";
    [BindProperty] public long RoleId { get; set; }
    [BindProperty] public DateOnly From { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    [BindProperty] public DateOnly? Until { get; set; }
    private async Task<bool> Gate(string roleDashboard, CancellationToken ct)
    {
        if (!db.CompanyAuthorizationEnabled) return false;
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        var access = await navigation.GetModuleAccessAsync(User, PlatformMembershipService.Slug, ct);
        CanEdit = access?.CanEdit == true;
        return Definition != null && Definition.Slug == roleDashboard && access != null;
    }
    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken ct)
    {
        if (!await Gate(roleDashboard, ct)) return Forbid();
        Members = await service.ListAsync(Search, ct);
        Groups = (await db.Roles.Where(r => r.IsActive && r.DeletedAt == null).OrderBy(r => r.RoleName)
            .Select(r => new { r.Id, r.RoleName }).ToListAsync(ct)).Select(r => (r.Id, r.RoleName)).ToList();
        return Page();
    }
    public async Task<IActionResult> OnPostSaveAsync(string roleDashboard, CancellationToken ct)
    {
        if (!await Gate(roleDashboard, ct) || !CanEdit) return Forbid();
        var id = await db.Users.Where(u => u.Email == Email.Trim() && u.DeletedAt == null).Select(u => (long?)u.Id).SingleOrDefaultAsync(ct);
        if (!id.HasValue) { Message = Loc.T("Account not found. Use its existing login email."); return RedirectToPage(new { roleDashboard }); }
        var result = await service.SaveAsync(id.Value, RoleId, From, Until, false, ct); Message = result.Message;
        return RedirectToPage(new { roleDashboard });
    }
    public async Task<IActionResult> OnPostRemoveAsync(string roleDashboard, long userId, long groupId, CancellationToken ct)
    {
        if (!await Gate(roleDashboard, ct) || !CanEdit) return Forbid();
        Message = (await service.SaveAsync(userId, groupId, From, Until, true, ct)).Message;
        return RedirectToPage(new { roleDashboard });
    }
}
