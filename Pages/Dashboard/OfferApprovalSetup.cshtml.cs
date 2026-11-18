using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class OfferApprovalSetupModel(
    HrmsDbContext db,
    RecruitmentService service,
    RecruitmentSecurity security,
    INavigationPermissionService navigation) : PageModel
{
    public sealed record UserGroupChoice(long Id, string RoleCode, string RoleName);
    public sealed record GroupUserChoice(long Id, string Label, List<string> RoleCodes);
    public sealed record WorkflowRouteRow(
        long Id,
        long? DepartmentId,
        string ScopeName,
        string WorkflowName,
        string Step1Summary,
        string Step2Summary,
        int Version,
        bool IsActive,
        string RowVersion);

    public sealed record RuleClientDto(
        long Id,
        long? DepartmentId,
        string WorkflowName,
        bool IsActive,
        string? EffectiveFrom,
        string? EffectiveTo,
        string RowVersion,
        List<RuleStepClientDto> Steps);

    public sealed record RuleStepClientDto(
        int StepOrder,
        string StepName,
        string? ApproverRoleCode,
        long? ApproverUserId,
        bool IsRequired);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    public string CompanyName { get; private set; } = "";

    [BindProperty] public long? DepartmentId { get; set; }

    [BindProperty, ValidateNever]
    public OfferWorkflowConfigInput OfferWorkflowInput { get; set; } = new();

    public List<RecruitmentModel.Choice> Departments { get; private set; } = [];
    public List<UserGroupChoice> UserGroups { get; private set; } = [];
    public List<GroupUserChoice> GroupUsers { get; private set; } = [];
    public List<RecruitmentModel.Choice> EligibleOfferApproverUsers { get; private set; } = [];
    public List<WorkflowRouteRow> Routes { get; private set; } = [];
    public string RulesJson { get; private set; } = "[]";

    [TempData] public string? Message { get; set; }

    public IEnumerable<GroupUserChoice> GetUsersForRoleCode(string? roleCode) =>
        !string.IsNullOrWhiteSpace(roleCode)
            ? GroupUsers.Where(u => u.RoleCodes.Contains(roleCode, StringComparer.OrdinalIgnoreCase))
            : Enumerable.Empty<GroupUserChoice>();

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.OfferApprovalSetup, ct))!;

        return RecruitmentStageAccess.HasCompanyScope(Access);
    }

    private async Task LoadAsync(CancellationToken ct, long? id = null, long? dept = null, bool? create = null)
    {
        var companyId = security.Company;
        var company = await db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId, ct);
        CompanyName = company?.CompanyName ?? "";

        Departments = await db.Departments.AsNoTracking()
            .Where(d => d.CompanyId == companyId && d.IsActive && d.DeletedAt == null)
            .OrderBy(d => d.DepartmentName)
            .Select(d => new RecruitmentModel.Choice(d.Id, d.DepartmentName))
            .ToListAsync(ct);

        UserGroups = await db.Roles.AsNoTracking()
            .Where(r => r.IsActive && r.DeletedAt == null)
            .OrderBy(r => r.RoleName)
            .Select(r => new UserGroupChoice(r.Id, r.RoleCode, r.RoleName))
            .ToListAsync(ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var directUsers = await (from u in db.Users.AsNoTracking()
            join e in db.Employees.AsNoTracking() on u.EmployeeId equals e.Id
            where u.IsActive && u.DeletedAt == null && e.CompanyId == companyId && e.IsActive && e.DeletedAt == null
            select new { u.Id, Name = e.FullName ?? u.Email }).ToListAsync(ct);

        var accessUsers = await (from uca in db.UserCompanyAccesses.AsNoTracking()
            join u in db.Users.AsNoTracking() on uca.UserId equals u.Id
            join e in db.Employees.AsNoTracking() on u.EmployeeId equals e.Id into empJoin
            from e in empJoin.DefaultIfEmpty()
            where uca.CompanyId == companyId && u.IsActive && u.DeletedAt == null
                && uca.ValidFrom <= today && (uca.ValidUntil == null || uca.ValidUntil >= today)
            select new { u.Id, Name = (e != null ? e.FullName : null) ?? u.Email }).ToListAsync(ct);

        var allUsersDict = new Dictionary<long, string>();
        foreach (var u in directUsers) allUsersDict[u.Id] = u.Name;
        foreach (var u in accessUsers) allUsersDict[u.Id] = u.Name;

        var allUserIds = allUsersDict.Keys.ToList();

        var userRoleRows = await db.UserRoles.AsNoTracking()
            .Where(ur => allUserIds.Contains(ur.UserId)
                && ur.Role.IsActive && ur.Role.DeletedAt == null
                && ur.ValidFrom <= today && (ur.ValidUntil == null || ur.ValidUntil >= today))
            .Select(ur => new { ur.UserId, ur.Role.RoleCode })
            .ToListAsync(ct);

        var rolesByUser = userRoleRows
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.RoleCode).Distinct(StringComparer.OrdinalIgnoreCase).ToList());

        GroupUsers = allUsersDict.OrderBy(kv => kv.Value).Select(kv => new GroupUserChoice(
            kv.Key,
            kv.Value,
            rolesByUser.TryGetValue(kv.Key, out var rcodes) ? rcodes : []
        )).ToList();

        EligibleOfferApproverUsers = GroupUsers.Select(u => new RecruitmentModel.Choice(u.Id, u.Label)).ToList();

        var allWfs = await db.Set<ApprovalWorkflowDefinition>().AsNoTracking()
            .Where(w => w.CompanyId == companyId && w.ProcessCode == "JOB_OFFER" && w.DeletedAt == null)
            .OrderByDescending(w => w.UpdatedAt ?? w.CreatedAt)
            .ThenByDescending(w => w.Id)
            .ToListAsync(ct);

        var latestWfs = allWfs
            .GroupBy(w => w.DepartmentId)
            .Select(g => g.OrderByDescending(w => w.IsActive).ThenByDescending(w => w.VersionNo).ThenByDescending(w => w.Id).First())
            .OrderBy(w => w.DepartmentId.HasValue ? 1 : 0)
            .ThenBy(w => w.DepartmentId.HasValue ? Departments.FirstOrDefault(d => d.Id == w.DepartmentId.Value)?.Label ?? "" : "")
            .ToList();

        var wfIds = latestWfs.Select(w => w.Id).ToList();
        var allSteps = await db.Set<ApprovalWorkflowStep>().AsNoTracking()
            .Where(s => wfIds.Contains(s.WorkflowDefinitionId) && s.DeletedAt == null)
            .OrderBy(s => s.StepOrder)
            .ToListAsync(ct);

        Routes = latestWfs.Select(w => {
            var s1 = allSteps.FirstOrDefault(s => s.WorkflowDefinitionId == w.Id && s.StepOrder == 1);
            var s2 = allSteps.FirstOrDefault(s => s.WorkflowDefinitionId == w.Id && s.StepOrder == 2);
            var s1Group = UserGroups.FirstOrDefault(g => string.Equals(g.RoleCode, s1?.ApproverRoleCode, StringComparison.OrdinalIgnoreCase))?.RoleName ?? s1?.ApproverRoleCode ?? "HR Manager";
            var s1User = s1?.ApproverUserId.HasValue == true ? GroupUsers.FirstOrDefault(u => u.Id == s1.ApproverUserId.Value)?.Label ?? Loc.T("Assigned") : Loc.T("Any member in user group");
            var s2Group = UserGroups.FirstOrDefault(g => string.Equals(g.RoleCode, s2?.ApproverRoleCode, StringComparison.OrdinalIgnoreCase))?.RoleName ?? s2?.ApproverRoleCode ?? "Super Admin";
            var s2User = s2?.ApproverUserId.HasValue == true ? GroupUsers.FirstOrDefault(u => u.Id == s2.ApproverUserId.Value)?.Label ?? Loc.T("Assigned") : Loc.T("Any member in user group");

            var scope = w.DepartmentId.HasValue
                ? Departments.FirstOrDefault(d => d.Id == w.DepartmentId.Value)?.Label ?? Loc.T("Unavailable department")
                : Loc.T("Company default");

            return new WorkflowRouteRow(
                w.Id,
                w.DepartmentId,
                scope,
                w.WorkflowName,
                $"{s1Group} ({s1User})" + (s1?.IsRequired == true ? " · " + Loc.T("Required") : " · " + Loc.T("Optional")),
                $"{s2Group} ({s2User})" + (s2?.IsRequired == true ? " · " + Loc.T("Required") : " · " + Loc.T("Optional")),
                w.VersionNo,
                w.IsActive,
                Convert.ToBase64String(w.RowVersion)
            );
        }).ToList();

        var clientRules = latestWfs.Select(w => {
            var steps = allSteps.Where(s => s.WorkflowDefinitionId == w.Id).OrderBy(s => s.StepOrder).Take(2).Select(s => new RuleStepClientDto(
                s.StepOrder,
                s.StepName,
                s.ApproverRoleCode,
                s.ApproverUserId,
                s.IsRequired
            )).ToList();
            return new RuleClientDto(
                w.Id,
                w.DepartmentId,
                w.WorkflowName,
                w.IsActive,
                w.EffectiveFrom?.ToString("yyyy-MM-dd"),
                w.EffectiveTo?.ToString("yyyy-MM-dd"),
                Convert.ToBase64String(w.RowVersion),
                steps
            );
        }).ToList();
        RulesJson = System.Text.Json.JsonSerializer.Serialize(clientRules);

        ApprovalWorkflowDefinition? targetWf = null;
        if (id.HasValue)
        {
            targetWf = allWfs.FirstOrDefault(w => w.Id == id.Value);
        }
        else if (dept.HasValue)
        {
            targetWf = latestWfs.FirstOrDefault(w => w.DepartmentId == dept.Value);
        }
        else if (create == true)
        {
            targetWf = null;
        }
        else
        {
            targetWf = latestWfs.FirstOrDefault(w => w.DepartmentId == null);
        }

        if (targetWf != null && (OfferWorkflowInput.Steps.Count == 0 || id.HasValue || dept.HasValue))
        {
            var steps = allSteps.Where(s => s.WorkflowDefinitionId == targetWf.Id).OrderBy(s => s.StepOrder).Take(2).ToList();
            if (steps.Count == 0)
            {
                steps = await db.Set<ApprovalWorkflowStep>().AsNoTracking()
                    .Where(s => s.WorkflowDefinitionId == targetWf.Id && s.DeletedAt == null)
                    .OrderBy(s => s.StepOrder)
                    .Take(2)
                    .ToListAsync(ct);
            }

            DepartmentId = targetWf.DepartmentId;
            OfferWorkflowInput.Id = targetWf.Id;
            OfferWorkflowInput.DepartmentId = targetWf.DepartmentId;
            OfferWorkflowInput.WorkflowName = targetWf.WorkflowName;
            OfferWorkflowInput.IsActive = targetWf.IsActive;
            OfferWorkflowInput.EffectiveFrom = targetWf.EffectiveFrom;
            OfferWorkflowInput.EffectiveTo = targetWf.EffectiveTo;
            OfferWorkflowInput.Steps = steps.Select(s => new OfferWorkflowStepInput
            {
                StepOrder = s.StepOrder,
                StepName = s.StepName,
                ApproverSelectionMethod = s.ApproverSelectionMethod,
                ApproverRoleCode = s.ApproverRoleCode,
                ApproverUserId = s.ApproverUserId,
                IsRequired = s.IsRequired
            }).ToList();
        }
        else if (create == true)
        {
            DepartmentId = dept;
            OfferWorkflowInput.Id = null;
            OfferWorkflowInput.DepartmentId = dept;
            var dName = dept.HasValue ? Departments.FirstOrDefault(d => d.Id == dept.Value)?.Label : null;
            OfferWorkflowInput.WorkflowName = !string.IsNullOrWhiteSpace(dName) ? $"{dName} Job Offer Approval" : "Company Job Offer Approval";
            OfferWorkflowInput.IsActive = true;
            OfferWorkflowInput.EffectiveFrom = null;
            OfferWorkflowInput.EffectiveTo = null;
            OfferWorkflowInput.Steps = [];
        }

        while (OfferWorkflowInput.Steps.Count < 2)
        {
            var isStep1 = OfferWorkflowInput.Steps.Count == 0;
            OfferWorkflowInput.Steps.Add(new OfferWorkflowStepInput
            {
                StepOrder = OfferWorkflowInput.Steps.Count + 1,
                StepName = isStep1 ? "HR / Department Approval" : "Executive / Director Approval",
                ApproverSelectionMethod = "ROLE",
                ApproverRoleCode = isStep1 ? "HR_MANAGER" : "SUPER_ADMIN",
                IsRequired = isStep1
            });
        }

        foreach (var step in OfferWorkflowInput.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.ApproverRoleCode) && step.ApproverUserId.HasValue)
            {
                var userRoles = GroupUsers.FirstOrDefault(u => u.Id == step.ApproverUserId.Value)?.RoleCodes;
                step.ApproverRoleCode = userRoles?.FirstOrDefault() ?? "HR_MANAGER";
            }
        }
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, long? id, long? dept, bool? create, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug, id, dept, create });
        }

        await LoadAsync(ct, id, dept, create);
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(string roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !Access.CanEdit) return Forbid();

        try
        {
            OfferWorkflowInput.DepartmentId = DepartmentId;

            if (OfferWorkflowInput.Steps != null)
            {
                if (OfferWorkflowInput.Steps.Count > 2)
                {
                    OfferWorkflowInput.Steps = OfferWorkflowInput.Steps.Take(2).ToList();
                }

                for (var i = 0; i < OfferWorkflowInput.Steps.Count; i++)
                {
                    var s = OfferWorkflowInput.Steps[i];
                    s.StepOrder = i + 1;
                    s.MinSalaryThreshold = null;

                    if (string.IsNullOrWhiteSpace(s.StepName))
                    {
                        s.StepName = i == 0 ? "HR / Department Approval" : "Executive / Director Approval";
                    }

                    if (string.IsNullOrWhiteSpace(s.ApproverRoleCode))
                    {
                        ModelState.AddModelError($"OfferWorkflowInput.Steps[{i}].ApproverRoleCode", Loc.T("Select a valid user group for Step {0}.", i + 1));
                    }

                    if (s.ApproverUserId.HasValue && s.ApproverUserId.Value > 0)
                    {
                        s.ApproverSelectionMethod = "SPECIFIC_USER";
                    }
                    else
                    {
                        s.ApproverSelectionMethod = "ROLE";
                        s.ApproverUserId = null;
                    }
                }

                if (!OfferWorkflowInput.Steps.Any(s => s.IsRequired))
                {
                    if (OfferWorkflowInput.Steps.Count > 0)
                        OfferWorkflowInput.Steps[0].IsRequired = true;
                }
            }

            if (!ModelState.IsValid)
            {
                await LoadAsync(ct, OfferWorkflowInput.Id, DepartmentId);
                return Page();
            }

            await service.SaveOfferApprovalWorkflowAsync(OfferWorkflowInput, ct);
            Message = DepartmentId.HasValue
                ? Loc.T("Job offer approval workflow for department saved successfully.")
                : Loc.T("Company default job offer approval workflow saved successfully.");
            return RedirectToPage(new { roleDashboard = Definition.Slug, dept = DepartmentId });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("Workflow configuration could not be saved."));
            await LoadAsync(ct, OfferWorkflowInput.Id, DepartmentId);
            return Page();
        }
    }
}
