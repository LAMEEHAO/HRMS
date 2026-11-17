using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RequisitionApprovalSetupModel(HrmsDbContext db, RecruitmentService service, RecruitmentSecurity security, INavigationPermissionService navigation) : PageModel
{
    public sealed record GroupUserChoice(long Id, string Label, List<long> RoleIds);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    [BindProperty] public long? Id { get; set; }
    [BindProperty] public string? RowVersion { get; set; }
    [BindProperty] public long? DepartmentId { get; set; }

    // Step 1
    [BindProperty] public long Step1RoleId { get; set; }
    [BindProperty] public long? ReviewerId { get; set; }
    [BindProperty] public long? AlternateId { get; set; }

    // Step 2
    [BindProperty] public long Step2RoleId { get; set; }
    [BindProperty] public long? Step2ReviewerId { get; set; }
    [BindProperty] public long? Step2AlternateId { get; set; }

    [BindProperty] public bool IsActive { get; set; } = true;
    public bool Ready { get; private set; }
    public string CompanyName { get; private set; } = "";
    public List<RequisitionHrRule> Rules { get; private set; } = [];
    public List<RecruitmentModel.Choice> Departments { get; private set; } = [];
    public List<RecruitmentModel.Choice> UserGroups { get; private set; } = [];
    public List<RecruitmentModel.Choice> Users { get; private set; } = [];
    public List<GroupUserChoice> GroupUsers { get; private set; } = [];

    public IEnumerable<GroupUserChoice> GetUsersForRole(long roleId) =>
        roleId > 0 ? GroupUsers.Where(u => u.RoleIds.Contains(roleId)) : Enumerable.Empty<GroupUserChoice>();

    [TempData] public string? Message { get; set; }

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;
        var access = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.RequisitionApprovalSetup, ct);
        if (access != null && access.CanEdit) return true;
        return await service.CanConfigureHrReviewAsync(ct);
    }

    public async Task<IActionResult> OnGetAsync(long? id, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();
        await LoadAsync(ct);
        if (id.HasValue)
        {
            var rule = Rules.SingleOrDefault(x => x.Id == id);
            if (rule == null) return NotFound();
            Id = rule.Id; RowVersion = Convert.ToBase64String(rule.RowVersion); DepartmentId = rule.DepartmentId;
            Step1RoleId = rule.Step1RoleId ?? (await db.Roles.Where(r => r.RoleCode == "HR_MANAGER" && r.IsActive && r.DeletedAt == null).Select(r => r.Id).FirstOrDefaultAsync(ct));
            ReviewerId = rule.ReviewerUserId;
            AlternateId = rule.AlternateUserId;
            Step2RoleId = rule.Step2RoleId ?? (await db.Roles.Where(r => r.RoleCode == "SUPER_ADMIN" && r.IsActive && r.DeletedAt == null).Select(r => r.Id).FirstOrDefaultAsync(ct));
            Step2ReviewerId = rule.Step2ReviewerUserId;
            Step2AlternateId = rule.Step2AlternateUserId;
            IsActive = rule.IsActive;
        }
        else
        {
            var hrRole = await db.Roles.FirstOrDefaultAsync(r => r.RoleCode == "HR_MANAGER" && r.IsActive && r.DeletedAt == null, ct);
            var saRole = await db.Roles.FirstOrDefaultAsync(r => r.RoleCode == "SUPER_ADMIN" && r.IsActive && r.DeletedAt == null, ct);
            Step1RoleId = hrRole?.Id ?? (UserGroups.FirstOrDefault()?.Id ?? 0);
            Step2RoleId = saRole?.Id ?? (UserGroups.FirstOrDefault()?.Id ?? 0);
        }
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();
        try
        {
            if (Step1RoleId <= 0)
                ModelState.AddModelError("Step1RoleId", Loc.T("Select a valid user group for Step 1."));
            if (Step2RoleId <= 0)
                ModelState.AddModelError("Step2RoleId", Loc.T("Select a valid user group for Step 2."));

            if (ReviewerId.HasValue && !await security.IsUserInRoleAsync(ReviewerId.Value, Step1RoleId, ct))
                ModelState.AddModelError("ReviewerId", Loc.T("The primary reviewer must belong to the selected Step 1 user group."));
            if (AlternateId.HasValue && !await security.IsUserInRoleAsync(AlternateId.Value, Step1RoleId, ct))
                ModelState.AddModelError("AlternateId", Loc.T("The alternate reviewer must belong to the selected Step 1 user group."));

            if (Step2ReviewerId.HasValue && !await security.IsUserInRoleAsync(Step2ReviewerId.Value, Step2RoleId, ct))
                ModelState.AddModelError("Step2ReviewerId", Loc.T("The primary approver must belong to the selected Step 2 user group."));
            if (Step2AlternateId.HasValue && !await security.IsUserInRoleAsync(Step2AlternateId.Value, Step2RoleId, ct))
                ModelState.AddModelError("Step2AlternateId", Loc.T("The alternate approver must belong to the selected Step 2 user group."));

            if (!ModelState.IsValid) throw new EmployeeRuleException(Loc.T("Review the highlighted fields."));
            var id = await service.SaveHrRuleAsync(
                Id, RowVersion, DepartmentId,
                Step1RoleId, ReviewerId, AlternateId,
                Step2RoleId, Step2ReviewerId, Step2AlternateId,
                IsActive, ct);
            Message = Loc.T("Approval route saved. Pending requests retain their existing assigned reviewers.");
            return RedirectToPage(new { roleDashboard = Definition.Slug, id });
        }
        catch (Exception e) when (e is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError(e is RecruitmentFieldRuleException f ? f.Field : "", e is EmployeeRuleException ? e.Message : Loc.T("This rule changed. Reload before saving."));
            await LoadAsync(ct); return Page();
        }
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Ready = await service.HrReviewReadyAsync(ct);
        CompanyName = await db.Companies.Where(c => c.Id == security.Company).Select(c => c.CompanyName).SingleAsync(ct);
        Departments = await db.Departments.Where(d => d.CompanyId == security.Company && d.IsActive && d.DeletedAt == null).OrderBy(d => d.DepartmentName).Select(d => new RecruitmentModel.Choice(d.Id, d.DepartmentName)).ToListAsync(ct);
        UserGroups = await db.Roles.Where(r => r.IsActive && r.DeletedAt == null).OrderBy(r => r.RoleName).Select(r => new RecruitmentModel.Choice(r.Id, r.RoleName)).ToListAsync(ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var directUsers = await (from u in db.Users.AsNoTracking()
            join e in db.Employees.AsNoTracking() on u.EmployeeId equals e.Id
            where u.IsActive && u.DeletedAt == null && e.CompanyId == security.Company && e.IsActive && e.DeletedAt == null
            select new { u.Id, Name = e.FullName ?? u.Email }).ToListAsync(ct);

        var accessUsers = await (from uca in db.UserCompanyAccesses.AsNoTracking()
            join u in db.Users.AsNoTracking() on uca.UserId equals u.Id
            join e in db.Employees.AsNoTracking() on u.EmployeeId equals e.Id into empJoin
            from e in empJoin.DefaultIfEmpty()
            where uca.CompanyId == security.Company && u.IsActive && u.DeletedAt == null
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
            .Select(ur => new { ur.UserId, ur.RoleId })
            .ToListAsync(ct);

        var rolesByUser = userRoleRows
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.RoleId).Distinct().ToList());

        GroupUsers = allUsersDict.OrderBy(kv => kv.Value).Select(kv => new GroupUserChoice(
            kv.Key,
            kv.Value,
            rolesByUser.TryGetValue(kv.Key, out var rids) ? rids : []
        )).ToList();

        Users = GroupUsers.Select(u => new RecruitmentModel.Choice(u.Id, u.Label)).ToList();

        if (!Ready) return;
        Rules = await db.Set<RequisitionHrRule>().AsNoTracking()
            .Where(x => x.CompanyId == security.Company && x.DeletedAt == null)
            .OrderBy(x => x.DepartmentId).ToListAsync(ct);
    }
}
