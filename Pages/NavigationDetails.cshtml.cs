using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
namespace HrmsLogin.Pages;
[Authorize,ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class NavigationDetailsModel(HrmsDbContext db,INavigationPermissionService navigation,ICompanyContextService companies,RecruitmentSecurity recruitment):PageModel
{
    public async Task<IActionResult> OnGetAsync(string module,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(module)||module.Length>150)return BadRequest();
        if(!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)||!await db.Users.AnyAsync(u=>u.Id==id&&u.IsActive&&u.DeletedAt==null&&u.LockedAt==null,ct))return Forbid();
        var company=User.GetCompanyId();
        var allowed=await companies.GetAllowedAsync(id,ct);
        var active=allowed.SingleOrDefault(c=>c.Id==company);if(active==null)return Forbid();
        IActionResult ReadOnlyDetails(string title, string description, string dataScope) => new JsonResult(new
        {
            title = Loc.T(title), description = Loc.T(description), scope = "Company — selected company only",
            company = active.Name, rights = new[] { Loc.T("View") }, actions = Array.Empty<string>(), dataScope
        });
        if (module == "calculation-guide")
        {
            var definition = await navigation.GetDefinitionAsync(User, ct);
            if (definition?.Groups.SelectMany(group => group.Items).Any(item => item.Slug == module) != true)
                return Forbid();
            return ReadOnlyDetails("Calculation Guide", "Try example calculations for appraisal scores, company KPIs and 360° feedback.", "COMPANY");
        }
        var access=await navigation.GetModuleAccessAsync(User,module,ct);
        if (access == null && module == "dashboard")
            return ReadOnlyDetails("Dashboard", "See updates and shortcuts for your current company workspace.", "COMPANY");
        if (access == null && module == RecruitmentModuleSlugs.MyInterviews)
        {
            try { await recruitment.InterviewAccessAsync(ct); }
            catch (EmployeeRuleException) { return Forbid(); }
            return ReadOnlyDetails("My Interviews", "View your assigned interviews in the current company.", "ASSIGNED");
        }
        if(access==null)return Forbid();
        var saved=await db.Modules.AsNoTracking().SingleOrDefaultAsync(m=>m.Id==access.ModuleId&&m.IsActive&&m.DeletedAt==null,ct);if(saved==null)return NotFound();
        var actions=await db.ModuleActions.AsNoTracking().Where(a=>a.ModuleId==saved.Id&&a.IsActive&&a.DeletedAt==null&&a.ActionCode!="parameters.default-password").OrderBy(a=>a.SortOrder).Select(a=>new{a.ActionCode,a.Label}).ToListAsync(ct);
        var rights=new List<string>{HrmsLogin.Services.Localization.Loc.T("View")};
        if(access.CanCreate)rights.Add(HrmsLogin.Services.Localization.Loc.T("Create"));if(access.CanEdit)rights.Add(HrmsLogin.Services.Localization.Loc.T("Edit"));if(access.CanDelete)rights.Add(HrmsLogin.Services.Localization.Loc.T("Delete"));if(access.CanApprove)rights.Add(HrmsLogin.Services.Localization.Loc.T("Approve"));if(access.CanExport)rights.Add(HrmsLogin.Services.Localization.Loc.T("Export"));if(access.CanViewSensitive)rights.Add(HrmsLogin.Services.Localization.Loc.T("View sensitive information"));
        var description = saved.Description;
        if (string.IsNullOrWhiteSpace(description))
            description = Loc.T(module switch
            {
                "appraisal-360" => "Create feedback rounds, assign at least three distinct reviewers per employee, and release confidential summaries.",
                "assigned-peer-reviews" or "assigned-360-reviews" => "View your assigned feedback reviews, save drafts and submit responses.",
                _ => "No guidance has been added for this page yet."
            });
        return new JsonResult(new{title=HrmsLogin.Services.Localization.Loc.T(saved.ModuleName),description,scope=saved.WorkspaceScope=="SYSTEM"?"Global — shared across companies":"Company — selected company only",company=active.Name,rights,actions=actions.Where(a=>access.CanDo(a.ActionCode)).Select(a=>string.IsNullOrWhiteSpace(a.Label)?a.ActionCode:a.Label),dataScope=access.DataScope});
    }
}
