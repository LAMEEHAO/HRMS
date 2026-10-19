using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentOnboardingModel(
    HrmsDbContext db,
    RecruitmentService service,
    RecruitmentSecurity security,
    INavigationPermissionService navigation,
    RecruitmentPipelineService pipeline) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    public List<PipelineStageItem> PipelineStages { get; private set; } = [];

    [BindProperty(SupportsGet = true)] public string? Filter { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }

    [TempData] public string? Message { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    public sealed record OnboardingRow(
        long Id,
        string OnboardingNo,
        string EmployeeName,
        string PositionTitle,
        string DepartmentName,
        DateOnly StartDate,
        string StageName,
        int CompletedTasks,
        int TotalTasks,
        string StatusCode,
        string Stage,
        string NextStep,
        DateTimeOffset? CompletedAt,
        bool IsArchived);

    public List<OnboardingRow> Cases { get; private set; } = [];

    public bool CanCompleteTask => Access.IsSystemAccount || Access.CanDo("onboarding.complete_task") || Access.CanEdit;

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Onboarding, ct)
            ?? await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Canonical, ct))!;

        return RecruitmentStageAccess.HasCompanyScope(Access);
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug, Filter, Search });
        }

        var companyId = security.Company;
        PipelineStages = await pipeline.GetPipelineStagesAsync(User, companyId, "onboarding", ct);

        var query = from c in db.Set<OnboardingCase>().AsNoTracking()
                    join a in db.Set<JobApplication>().AsNoTracking() on c.ApplicationId equals a.Id into apps
                    from a in apps.DefaultIfEmpty()
                    join e in db.Employees.AsNoTracking() on c.EmployeeId equals e.Id into emps
                    from e in emps.DefaultIfEmpty()
                    join p in db.Positions.AsNoTracking() on e.PositionId equals p.Id into poss
                    from p in poss.DefaultIfEmpty()
                    join d in db.Departments.AsNoTracking() on p.DepartmentId equals d.Id into depts
                    from d in depts.DefaultIfEmpty()
                    join st in db.ReferenceValues.AsNoTracking() on c.StatusId equals st.Id into sts
                    from st in sts.DefaultIfEmpty()
                    join stage in db.Set<OnboardingStageDefinition>().AsNoTracking() on c.CurrentStageId equals stage.Id into stages
                    from stage in stages.DefaultIfEmpty()
                    where (a != null && a.AppliedCompanyId == companyId || e != null && e.CompanyId == companyId)
                       && c.DeletedAt == null
                    select new
                    {
                        c.Id,
                        c.OnboardingNo,
                        EmployeeName = e != null ? (e.FullName ?? e.EmployeeNo ?? "Employee") : "New Hire",
                        PositionTitle = p != null ? p.PositionTitle : "Unspecified Position",
                        DepartmentName = d != null ? d.DepartmentName : "Unspecified Dept",
                        c.StartDate,
                        StageName = stage != null ? stage.StageName : "Pre-Boarding",
                        StatusCode = st != null ? st.ValueCode : "NOT_STARTED",
                        StatusName = st != null ? st.ValueName : "Not Started",
                        c.CompletedAt,
                        c.ArchivedAt
                    };

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var s = Search.Trim().ToLower();
            query = query.Where(x => x.EmployeeName.ToLower().Contains(s) || x.OnboardingNo.ToLower().Contains(s) || x.PositionTitle.ToLower().Contains(s));
        }

        var filter = (Filter ?? "all").ToLowerInvariant();
        if (filter == "archived")
        {
            query = query.Where(x => x.ArchivedAt != null);
        }
        else
        {
            query = query.Where(x => x.ArchivedAt == null);
            if (filter == "in-progress")
            {
                query = query.Where(x => x.CompletedAt == null && x.StatusCode != "COMPLETED");
            }
            else if (filter == "completed")
            {
                query = query.Where(x => x.CompletedAt != null || x.StatusCode == "COMPLETED");
            }
            else if (filter == "needs-action")
            {
                query = query.Where(x => x.CompletedAt == null);
            }
        }

        var items = await query.OrderByDescending(x => x.Id).Take(100).ToListAsync(ct);
        var caseIds = items.Select(x => x.Id).ToList();

        var taskStats = await db.Set<OnboardingTask>().AsNoTracking()
            .Where(t => caseIds.Contains(t.OnboardingCaseId) && t.DeletedAt == null)
            .GroupBy(t => t.OnboardingCaseId)
            .Select(g => new
            {
                CaseId = g.Key,
                Total = g.Count(),
                Completed = g.Count(t => t.CompletedAt != null)
            })
            .ToDictionaryAsync(x => x.CaseId, x => x, ct);

        Cases = items.Select(x =>
        {
            taskStats.TryGetValue(x.Id, out var stats);
            var total = stats?.Total ?? 0;
            var completed = stats?.Completed ?? 0;
            var nextStep = x.CompletedAt != null
                ? "Onboarding finalized · Employee active"
                : (total > 0 ? $"Complete onboarding tasks ({completed}/{total} finished)" : "Assign onboarding task checklist");

            return new OnboardingRow(
                x.Id,
                x.OnboardingNo,
                x.EmployeeName,
                x.PositionTitle,
                x.DepartmentName,
                x.StartDate,
                x.StageName,
                completed,
                total,
                x.StatusCode,
                "Onboarding",
                nextStep,
                x.CompletedAt,
                x.ArchivedAt != null
            );
        }).ToList();

        return Page();
    }
}
