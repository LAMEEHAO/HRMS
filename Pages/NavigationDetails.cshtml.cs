using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
namespace HrmsLogin.Pages;
[Authorize,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class NavigationDetailsModel(HrmsDbContext db,INavigationPermissionService navigation,ICompanyContextService companies):PageModel
{
    public async Task<IActionResult> OnGetAsync(string module,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(module)||module.Length>150)return BadRequest();
        if(!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)||!await db.Users.AnyAsync(u=>u.Id==id&&u.IsActive&&u.DeletedAt==null&&u.LockedAt==null,ct))return Forbid();
        var company=User.GetCompanyId();
        var allowed=await companies.GetAllowedAsync(id,ct);
        var active=allowed.SingleOrDefault(c=>c.Id==company);if(active==null)return Forbid();
        var access=await navigation.GetModuleAccessAsync(User,module,ct);if(access==null)return Forbid();
        var saved=await db.Modules.AsNoTracking().SingleOrDefaultAsync(m=>m.Id==access.ModuleId&&m.IsActive&&m.DeletedAt==null,ct);if(saved==null)return NotFound();
        var actions=await db.ModuleActions.AsNoTracking().Where(a=>a.ModuleId==saved.Id&&a.IsActive&&a.DeletedAt==null&&a.ActionCode!="parameters.default-password").OrderBy(a=>a.SortOrder).Select(a=>new{a.ActionCode,a.Label}).ToListAsync(ct);
        var rights=new List<string>{HrmsLogin.Services.Localization.Loc.T("View")};
        if(access.CanCreate)rights.Add(HrmsLogin.Services.Localization.Loc.T("Create"));if(access.CanEdit)rights.Add(HrmsLogin.Services.Localization.Loc.T("Edit"));if(access.CanDelete)rights.Add(HrmsLogin.Services.Localization.Loc.T("Delete"));if(access.CanApprove)rights.Add(HrmsLogin.Services.Localization.Loc.T("Approve"));if(access.CanExport)rights.Add(HrmsLogin.Services.Localization.Loc.T("Export"));if(access.CanViewSensitive)rights.Add(HrmsLogin.Services.Localization.Loc.T("View sensitive information"));
        return new JsonResult(new{title=HrmsLogin.Services.Localization.Loc.T(saved.ModuleName),description=string.IsNullOrWhiteSpace(saved.Description)?"No guidance has been added for this page yet.":saved.Description,scope=saved.WorkspaceScope=="SYSTEM"?"Global — shared across companies":"Company — selected company only",company=active.Name,rights,actions=actions.Where(a=>access.CanDo(a.ActionCode)).Select(a=>string.IsNullOrWhiteSpace(a.Label)?a.ActionCode:a.Label),dataScope=access.DataScope});
    }
}
