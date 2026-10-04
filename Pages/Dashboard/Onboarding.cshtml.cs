using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
namespace HrmsLogin.Pages.Dashboard;
[Authorize]
public sealed class OnboardingModel(HrmsDbContext db,RecruitmentService service,INavigationPermissionService navigation):PageModel
{
    public RoleDashboardDefinition Definition {get;private set;}=null!;
    public OnboardingCase Case {get;private set;}=null!;
    public Employee Employee {get;private set;}=null!;
    public List<EmployeeBankAccount> Banks {get;private set;}=[];
    public List<EmployeeEmergencyContact> Contacts {get;private set;}=[];
    public List<EmployeeDependent> Dependants {get;private set;}=[];
    public List<ReferenceValue> References {get;private set;}=[];
    public bool CanEdit {get;private set;}
    [BindProperty] public OnboardingInput Input {get;set;}=new();
    [TempData] public string? Message {get;set;}
    private async Task<bool> LoadAsync(long id,CancellationToken ct)
    {
        if(User.GetCompanyId() is not {} company)return false;
        Definition=(await navigation.GetDefinitionAsync(User,ct))!;
        var access=await navigation.GetModuleAccessAsync(User,RecruitmentModuleSlugs.Canonical,ct);
        if(Definition==null||access==null||!access.CanViewSensitive)return false;
        var scope=await db.Modules.Where(m=>m.Id==access.ModuleId).Select(m=>m.DataScope).SingleAsync(ct);
        if(scope is "SELF" or "TEAM" or "ASSIGNED")return false;
        Case=(await db.Set<OnboardingCase>().AsNoTracking().SingleOrDefaultAsync(o=>o.Id==id&&o.DeletedAt==null&&db.Employees.Any(e=>e.Id==o.EmployeeId&&e.CompanyId==company&&e.DeletedAt==null),ct))!;
        if(Case==null)return false;
        Employee=await db.Employees.AsNoTracking().SingleAsync(e=>e.Id==Case.EmployeeId,ct);
        CanEdit=access.CanEdit&&Case.CompletedAt==null;
        Banks=await db.EmployeeBankAccounts.AsNoTracking().Where(b=>b.EmployeeId==Employee.Id&&b.DeletedAt==null).ToListAsync(ct);
        Contacts=await db.EmployeeEmergencyContacts.AsNoTracking().Where(c=>c.EmployeeId==Employee.Id).ToListAsync(ct);
        Dependants=await db.EmployeeDependents.AsNoTracking().Where(d=>d.EmployeeId==Employee.Id&&d.DeletedAt==null).ToListAsync(ct);
        References=await db.ReferenceValues.AsNoTracking().Include(r=>r.ReferenceType).Where(r=>(r.ReferenceType.TypeCode=="BANK"||r.ReferenceType.TypeCode=="RELATIONSHIP")&&(r.CompanyId==null||r.CompanyId==company)&&r.IsActive&&r.DeletedAt==null).ToListAsync(ct);
        return true;
    }
    public async Task<IActionResult> OnGetAsync(long id,CancellationToken ct)
    {
        if(!await LoadAsync(id,ct))return Forbid();
        Input=new(){Id=Case.Id,RowVersion=Convert.ToBase64String(Case.RowVersion),EmployeeVersion=Convert.ToBase64String(Employee.RowVersion)};
        return Page();
    }
    public async Task<IActionResult> OnPostAsync(long id,CancellationToken ct)
    {
        if(id!=Input.Id||!await LoadAsync(id,ct)||!CanEdit)return Forbid();
        try
        {
            if(!ModelState.IsValid)throw new EmployeeRuleException("Review the highlighted fields.");
            await service.SaveOnboardingAsync(Input,ct);Message="Onboarding saved.";
            return RedirectToPage(new{roleDashboard=Definition.Slug,id});
        }
        catch(Exception ex) when(ex is EmployeeRuleException or DbUpdateException)
        {db.ChangeTracker.Clear();ModelState.AddModelError("",ex is EmployeeRuleException?ex.Message:"This record changed. Refresh before saving again.");return Page();}
    }
}
