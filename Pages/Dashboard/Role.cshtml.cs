using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

public sealed record DashboardShortcut(int Index, string GroupTitle, string Slug, string Initial);

public sealed record DashboardModuleSummary(
    string Title,
    string Initial,
    int PageCount,
    string FirstPageSlug,
    string SearchText);

public sealed record GlobalCompanySummary(
    long Id,
    string Code,
    string Name,
    bool IsActive,
    int EmployeeCount,
    int BranchCount,
    int DepartmentCount);

[Authorize]
public sealed class RoleModel(
    INavigationPermissionService navigation,
    IRoleDashboardResolver dashboardResolver,
    ICompanyContextService companyContext,
    HrmsDbContext db) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public string Email { get; private set; } = string.Empty;
    public long UserId { get; private set; }
    public long? EmployeeId { get; private set; }
    public int ModuleCount { get; private set; }
    public int PageCount { get; private set; }
    public string? ModuleSetupSlug { get; private set; }
    public string? AccessRightSetupSlug { get; private set; }
    public IReadOnlyList<DashboardShortcut> FeaturedShortcuts { get; private set; } = [];
    public IReadOnlyList<DashboardModuleSummary> ModuleSummaries { get; private set; } = [];
    public bool IsGlobalWorkspace { get; private set; }
    public int AuthorizedCompanyCount { get; private set; }
    public int ActiveCompanyCount { get; private set; }
    public int InactiveCompanyCount { get; private set; }
    public int GlobalEmployeeCount { get; private set; }
    public int GlobalBranchCount { get; private set; }
    public int GlobalDepartmentCount { get; private set; }
    public IReadOnlyList<GlobalCompanySummary> GlobalCompanies { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        Email = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "Unknown";
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Forbid();
        UserId = userId;
        IsGlobalWorkspace = User.IsGlobalWorkspace();
        EmployeeId = long.TryParse(User.FindFirstValue("employee_id"), out var employeeId) ? employeeId : null;
        ModuleCount = Definition.Groups.Count;
        PageCount = Definition.Groups.Sum(group => group.Items.Count(item => !item.IsSection));

        var shortcuts = new List<DashboardShortcut>(3);
        var summaries = new List<DashboardModuleSummary>(Definition.Groups.Count);
        foreach (var group in Definition.Groups)
        {
            var pages = group.Items.Where(item => !item.IsSection).ToList();
            var firstPage = pages.FirstOrDefault();
            if (firstPage is null) continue;

            ModuleSetupSlug ??= pages.FirstOrDefault(page =>
                page.Slug.Equals("module-setup", StringComparison.OrdinalIgnoreCase))?.Slug;
            AccessRightSetupSlug ??= pages.FirstOrDefault(page =>
                page.Slug.Equals("access-right-setup", StringComparison.OrdinalIgnoreCase))?.Slug;

            summaries.Add(new DashboardModuleSummary(
                group.Title,
                group.Title[..1],
                pages.Count,
                firstPage.Slug,
                $"{group.Title} {string.Join(' ', pages.Select(page => page.Title))}"));

            if (shortcuts.Count < 3)
            {
                shortcuts.Add(new DashboardShortcut(
                    shortcuts.Count,
                    group.Title,
                    firstPage.Slug,
                    group.Title[..1]));
            }
        }

        FeaturedShortcuts = shortcuts;
        ModuleSummaries = summaries;

        if (IsGlobalWorkspace)
        {
            await LoadGlobalSummaryAsync(cancellationToken);
        }
        return Page();
    }

    private async Task LoadGlobalSummaryAsync(CancellationToken cancellationToken)
    {
        var companyIds = (await companyContext.GetAuthorizedCompanyIdsAsync(
                UserId, includeInactive: true, cancellationToken))
            .ToArray();

        var companies = await db.Companies.AsNoTracking()
            .Where(company => companyIds.Contains(company.Id) && company.DeletedAt == null)
            .OrderBy(company => company.CompanyName)
            .Select(company => new { company.Id, company.CompanyCode, company.CompanyName, company.IsActive })
            .ToListAsync(cancellationToken);

        var employeeCounts = await db.Employees.AsNoTracking()
            .Where(employee => companyIds.Contains(employee.CompanyId)
                && employee.DeletedAt == null && employee.IsActive)
            .GroupBy(employee => employee.CompanyId)
            .Select(group => new { CompanyId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.CompanyId, row => row.Count, cancellationToken);

        var branchCounts = await db.BranchSites.AsNoTracking()
            .Where(branch => companyIds.Contains(branch.CompanyId)
                && branch.DeletedAt == null && branch.IsActive)
            .GroupBy(branch => branch.CompanyId)
            .Select(group => new { CompanyId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.CompanyId, row => row.Count, cancellationToken);

        var departmentCounts = await db.Departments.AsNoTracking()
            .Where(department => companyIds.Contains(department.CompanyId)
                && department.DeletedAt == null && department.IsActive)
            .GroupBy(department => department.CompanyId)
            .Select(group => new { CompanyId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.CompanyId, row => row.Count, cancellationToken);

        GlobalCompanies = companies.Select(company => new GlobalCompanySummary(
                company.Id,
                company.CompanyCode,
                company.CompanyName,
                company.IsActive,
                employeeCounts.GetValueOrDefault(company.Id),
                branchCounts.GetValueOrDefault(company.Id),
                departmentCounts.GetValueOrDefault(company.Id)))
            .ToArray();

        AuthorizedCompanyCount = GlobalCompanies.Count;
        ActiveCompanyCount = GlobalCompanies.Count(company => company.IsActive);
        InactiveCompanyCount = AuthorizedCompanyCount - ActiveCompanyCount;
        GlobalEmployeeCount = GlobalCompanies.Sum(company => company.EmployeeCount);
        GlobalBranchCount = GlobalCompanies.Sum(company => company.BranchCount);
        GlobalDepartmentCount = GlobalCompanies.Sum(company => company.DepartmentCount);
    }
}
