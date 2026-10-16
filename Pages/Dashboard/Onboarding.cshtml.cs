using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
namespace HrmsLogin.Pages.Dashboard;
[Authorize]
public sealed class OnboardingModel(HrmsDbContext db,RecruitmentService service,RecruitmentSecurity recruitmentSecurity,INavigationPermissionService navigation):PageModel
{
    public RoleDashboardDefinition Definition {get;private set;}=null!;
    public OnboardingCase Case {get;private set;}=null!;
    public Employee Employee {get;private set;}=null!;
    public List<EmployeeBankAccount> Banks {get;private set;}=[];
    public List<EmployeeEmergencyContact> Contacts {get;private set;}=[];
    public List<EmployeeDependent> Dependants {get;private set;}=[];
    public List<OnboardingStageDefinition> Stages {get;private set;}=[];
    public OnboardingStageDefinition? CurrentStage => Stages.FirstOrDefault(s => s.Id == Case.CurrentStageId);
    public OnboardingStageDefinition? NextStage => Stages.FirstOrDefault(s => s.Sequence == (CurrentStage?.Sequence ?? 0) + 1);
    public OnboardingStageDefinition? PreviousStage => Stages.Where(s => s.Sequence < (CurrentStage?.Sequence ?? 0)).OrderByDescending(s => s.Sequence).FirstOrDefault();
    public DateTimeOffset? WelcomeAboardSentAt { get; private set; }
    public List<OnboardingTask> Tasks {get;private set;}=[];
    public List<RecruitmentModel.Choice> TaskUsers {get;private set;}=[];
    public List<ReferenceValue> References {get;private set;}=[];
    public bool CanEdit {get;private set;}
    public bool CanManageStage {get;private set;}
    [BindProperty] public OnboardingInput Input {get;set;}=new();
    [BindProperty] public RecruitmentWorkflowInput TaskInput {get;set;}=new();
    [TempData] public string? Message {get;set;}
    public List<string> PendingRequiredTasksInCurrentStage()
    {
        if (!Case.CurrentStageId.HasValue) return [];
        return Tasks.Where(t => t.StageDefinitionId == Case.CurrentStageId && t.IsRequired && t.CompletedAt == null)
                    .Select(t => t.TaskName).ToList();
    }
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
        CanEdit=access.CanEdit&&Case.CompletedAt==null&&Case.ArchivedAt==null;
        CanManageStage=access.CanEdit&&Case.ArchivedAt==null;
        Banks=await db.EmployeeBankAccounts.AsNoTracking().Where(b=>b.EmployeeId==Employee.Id&&b.DeletedAt==null).ToListAsync(ct);
        Contacts=await db.EmployeeEmergencyContacts.AsNoTracking().Where(c=>c.EmployeeId==Employee.Id).ToListAsync(ct);
        Dependants=await db.EmployeeDependents.AsNoTracking().Where(d=>d.EmployeeId==Employee.Id&&d.DeletedAt==null).ToListAsync(ct);
        Stages=await db.Set<OnboardingStageDefinition>().AsNoTracking().Where(s=>(s.CompanyId==null||s.CompanyId==company)&&s.IsActive&&s.DeletedAt==null).OrderBy(s=>s.Sequence).ToListAsync(ct);
        Tasks=await db.Set<OnboardingTask>().AsNoTracking().Where(t=>t.OnboardingCaseId==Case.Id&&t.DeletedAt==null).OrderBy(t=>t.Sequence).ThenBy(t=>t.CompletedAt!=null).ThenBy(t=>t.DueDate).ThenBy(t=>t.Id).ToListAsync(ct);
        if(CanEdit && (Tasks.Count == 0 || (!Case.CurrentStageId.HasValue && Stages.Count > 0)))
        {
            await service.EnsureOnboardingCaseReadyAsync(Case.Id, ct);
            Case=(await db.Set<OnboardingCase>().AsNoTracking().SingleOrDefaultAsync(o=>o.Id==id&&o.DeletedAt==null,ct))!;
            Tasks=await db.Set<OnboardingTask>().AsNoTracking().Where(t=>t.OnboardingCaseId==Case.Id&&t.DeletedAt==null).OrderBy(t=>t.Sequence).ThenBy(t=>t.CompletedAt!=null).ThenBy(t=>t.DueDate).ThenBy(t=>t.Id).ToListAsync(ct);
        }
        References=await db.ReferenceValues.AsNoTracking().Include(r=>r.ReferenceType).Where(r=>(r.ReferenceType.TypeCode=="BANK"||r.ReferenceType.TypeCode=="RELATIONSHIP"||r.ReferenceType.TypeCode=="ONBOARDING_TASK_STATUS")&&(r.CompanyId==null||r.CompanyId==company)&&r.IsActive&&r.DeletedAt==null).ToListAsync(ct);
        WelcomeAboardSentAt=await db.Set<RecruitmentEmail>()
            .Where(m=>(m.ApplicationId==Case.ApplicationId||m.DeduplicationKey.StartsWith($"welcome-aboard:{Case.Id}:"))&&m.TemplateCode=="WELCOME_ABOARD"&&m.DeletedAt==null)
            .OrderByDescending(m=>m.CreatedAt)
            .Select(m=>(DateTimeOffset?)m.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if(CanEdit)
        {
            var users=await db.Users.AsNoTracking().Where(u=>u.IsActive&&u.DeletedAt==null).Select(u=>new RecruitmentModel.Choice(u.Id,u.Email)).ToListAsync(ct);
            foreach(var user in users)if(await recruitmentSecurity.UserAssignedAsync(user.Id,ct))TaskUsers.Add(user);
        }
        return true;
    }
    public async Task<IActionResult> OnGetAsync(long id,CancellationToken ct)
    {
        if(!await LoadAsync(id,ct))return Forbid();
        Input=new()
        {
            Id=Case.Id,
            RowVersion=Convert.ToBase64String(Case.RowVersion),
            EmployeeVersion=Convert.ToBase64String(Employee.RowVersion),
            DependantsReviewed=Case.DependantsReviewed
        };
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

    public async Task<IActionResult> OnPostTaskAsync(long id,CancellationToken ct)
    {
        if(!await LoadAsync(id,ct)||!CanEdit||!TaskInput.Id.HasValue||!await db.Set<OnboardingTask>().AnyAsync(t=>t.Id==TaskInput.Id&&t.OnboardingCaseId==id&&t.DeletedAt==null,ct))return Forbid();
        ModelState.Remove("TaskInput.Name");
        try
        {
            await service.TaskAsync(TaskInput,ct);
            Message=TaskInput.Action=="complete"?"Onboarding task completed.":"Onboarding task updated.";
            return RedirectToPage(new{roleDashboard=Definition.Slug,id});
        }
        catch(Exception ex) when(ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();ModelState.AddModelError("",ex is EmployeeRuleException?ex.Message:"This task changed. Refresh before trying again.");return Page();
        }
    }

    public async Task<IActionResult> OnPostChangeStageAsync(long id, long targetStageId, CancellationToken ct)
    {
        if (!await LoadAsync(id, ct) || !CanManageStage) return Forbid();
        try
        {
            await service.ChangeOnboardingStageAsync(id, targetStageId, ct);
            Message = "Onboarding stage updated.";
            return RedirectToPage(new { roleDashboard = Definition.Slug, id });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : "Failed to update stage. Refresh and try again.");
            return Page();
        }
    }

    public async Task<IActionResult> OnPostSendWelcomeAboardAsync(long id, CancellationToken ct)
    {
        if (!await LoadAsync(id, ct) || !CanEdit) return Forbid();
        try
        {
            await service.SendWelcomeAboardPackAsync(id, ct);
            Message = "Welcome Aboard email pack sent successfully to the new hire.";
            return RedirectToPage(new { roleDashboard = Definition.Slug, id });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : "Failed to send Welcome Aboard email. Refresh and try again.");
            return Page();
        }
    }

    public string TaskStatus(long? statusId)=>References.FirstOrDefault(r=>r.Id==statusId)?.ValueName??"Pending";
    public string StageState(OnboardingStageDefinition stage)
    {
        if (Case.CompletedAt != null && stage.IsFinalStage) return "completed";
        if (Case.CurrentStageId == stage.Id) return "active";
        if (Case.CurrentStageId.HasValue && Stages.Any(s => s.Id == Case.CurrentStageId && s.Sequence > stage.Sequence)) return "completed";
        return "upcoming";
    }
    public List<OnboardingTask> TasksForStage(long stageId) => Tasks.Where(t => t.StageDefinitionId == stageId).ToList();
    public List<OnboardingTask> UnassignedTasks() => Tasks.Where(t => !t.StageDefinitionId.HasValue).ToList();
}
