using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class CompanyAccessSetupModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    IRoleDashboardResolver dashboardResolver,
    ICompanyContextService companyContext,
    IHrmsAuditWriter audit) : PageModel
{
    private const string Slug = "company-access-setup";
    private HashSet<long> _authorizedCompanyIds = [];

    public sealed record UserRow(
        long Id,
        string Email,
        string DisplayName,
        long? HomeCompanyId,
        string HomeCompany,
        int GrantCount);

    public sealed record GrantRow(
        long Id,
        long CompanyId,
        string CompanyCode,
        string CompanyName,
        bool IsDefault,
        DateOnly? ValidFrom,
        DateOnly? ValidUntil,
        bool IsCurrent);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanDelete { get; private set; }
    public List<Role> Roles { get; private set; } = [];
    public List<Company> Companies { get; private set; } = [];
    public List<Company> AvailableCompanies { get; private set; } = [];
    public List<UserRow> Users { get; private set; } = [];
    public List<GrantRow> Grants { get; private set; } = [];
    public UserRow? SelectedUser { get; private set; }
    public int TotalUserCount { get; private set; }
    public int CrossCompanyRoleCount => Roles.Count(role => role.IsCrossCompany);
    public int GlobalRoleCount => Roles.Count(role => role.CanAccessGlobal);
    public int UserGrantCount { get; private set; }

    [BindProperty(SupportsGet = true)]
    public long? UserId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Query { get; set; }

    [TempData] public string? SuccessMessage { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var gate = await GateAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;

        Roles = await db.Roles.AsNoTracking()
            .Where(role => role.DeletedAt == null && role.IsActive)
            .OrderBy(role => role.RoleName)
            .ToListAsync(cancellationToken);

        Companies = await db.Companies.AsNoTracking()
            .Where(company => company.DeletedAt == null && company.IsActive
                && _authorizedCompanyIds.Contains(company.Id))
            .OrderBy(company => company.CompanyName)
            .ToListAsync(cancellationToken);

        var accounts = await db.Users.AsNoTracking()
            .Where(user => user.DeletedAt == null && user.IsActive
                && (user.EmployeeId == null || db.Employees.Any(employee =>
                    employee.Id == user.EmployeeId
                    && employee.DeletedAt == null
                    && _authorizedCompanyIds.Contains(employee.CompanyId))))
            .OrderBy(user => user.Email)
            .ToListAsync(cancellationToken);
        TotalUserCount = accounts.Count;

        var employeeIds = accounts.Where(user => user.EmployeeId.HasValue)
            .Select(user => user.EmployeeId!.Value)
            .ToArray();
        var employees = await db.Employees.AsNoTracking()
            .Where(employee => employeeIds.Contains(employee.Id) && employee.DeletedAt == null
                && _authorizedCompanyIds.Contains(employee.CompanyId))
            .ToDictionaryAsync(employee => employee.Id, cancellationToken);
        var companyNames = await db.Companies.AsNoTracking()
            .Where(company => company.DeletedAt == null && _authorizedCompanyIds.Contains(company.Id))
            .ToDictionaryAsync(company => company.Id, cancellationToken);
        var grantCounts = await db.UserCompanyAccesses.AsNoTracking()
            .Where(grant => _authorizedCompanyIds.Contains(grant.CompanyId))
            .GroupBy(grant => grant.UserId)
            .Select(group => new { UserId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.UserId, group => group.Count, cancellationToken);
        UserGrantCount = grantCounts.Values.Sum();

        var allUsers = accounts.Select(account =>
        {
            Employee? employee = null;
            if (account.EmployeeId is { } employeeId) employees.TryGetValue(employeeId, out employee);
            var homeCompany = employee is not null && companyNames.TryGetValue(employee.CompanyId, out var company)
                ? company.CompanyName
                : "Not linked";
            return new UserRow(
                account.Id,
                account.Email,
                string.IsNullOrWhiteSpace(employee?.FullName) ? account.Email.Split('@')[0] : employee.FullName,
                employee?.CompanyId,
                homeCompany,
                grantCounts.GetValueOrDefault(account.Id));
        }).ToList();

        SelectedUser = UserId is { } selectedId
            ? allUsers.FirstOrDefault(user => user.Id == selectedId)
            : null;

        var normalizedQuery = Query?.Trim();
        Users = string.IsNullOrWhiteSpace(normalizedQuery)
            ? allUsers
            : allUsers.Where(user =>
                    user.Email.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)
                    || user.DisplayName.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase)
                    || user.HomeCompany.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
                .ToList();

        if (SelectedUser is not null && Users.All(user => user.Id != SelectedUser.Id))
            Users.Insert(0, SelectedUser);

        if (SelectedUser is not null)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var rows = await db.UserCompanyAccesses.AsNoTracking()
                .Where(grant => grant.UserId == SelectedUser.Id
                    && _authorizedCompanyIds.Contains(grant.CompanyId))
                .ToListAsync(cancellationToken);
            Grants = rows.Select(grant =>
                {
                    var company = companyNames.GetValueOrDefault(grant.CompanyId);
                    return new GrantRow(
                        grant.Id,
                        grant.CompanyId,
                        company?.CompanyCode ?? $"#{grant.CompanyId}",
                        company?.CompanyName ?? $"Company {grant.CompanyId}",
                        grant.IsDefault,
                        grant.ValidFrom,
                        grant.ValidUntil,
                        (grant.ValidFrom == null || grant.ValidFrom <= today)
                        && (grant.ValidUntil == null || grant.ValidUntil >= today));
                })
                .OrderBy(grant => grant.CompanyName)
                .ToList();

            var grantedCompanyIds = Grants.Select(grant => grant.CompanyId).ToHashSet();
            AvailableCompanies = Companies.Where(company =>
                    company.Id != SelectedUser.HomeCompanyId
                    && !grantedCompanyIds.Contains(company.Id))
                .ToList();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostRoleAsync(
        string roleDashboard,
        long roleId,
        bool isCrossCompany,
        CancellationToken cancellationToken)
    {
        var gate = await GateAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanEdit) return Forbid();

        var role = await db.Roles.SingleOrDefaultAsync(
            item => item.Id == roleId && item.DeletedAt == null,
            cancellationToken);
        if (role is null)
        {
            ErrorMessage = "The selected user group no longer exists.";
            return Back(roleDashboard);
        }

        if (!isCrossCompany && role.RoleCode.Equals("SYSTEM_DEVELOPER", StringComparison.OrdinalIgnoreCase))
        {
            ErrorMessage = "System Developer must retain cross-company access so company access can always be repaired.";
            return Back(roleDashboard);
        }

        role.IsCrossCompany = isCrossCompany;
        role.UpdatedAt = DateTimeOffset.UtcNow;
        role.UpdatedBy = GetUserId();
        audit.Record(
            "Role",
            AuditAction.Update,
            role.Id,
            $"{(isCrossCompany ? "Enabled" : "Disabled")} cross-company access for {role.RoleCode}.",
            new { role.RoleCode, IsCrossCompany = isCrossCompany });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            SuccessMessage = $"{role.RoleName} can now {(isCrossCompany ? "work in every active company" : "use assigned companies only")}.";
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = "This user group changed while you were editing. Reload and try again.";
        }

        return Back(roleDashboard);
    }

    public async Task<IActionResult> OnPostGlobalRoleAsync(
        string roleDashboard,
        long roleId,
        bool canAccessGlobal,
        CancellationToken cancellationToken)
    {
        var gate = await GateAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanEdit) return Forbid();

        var role = await db.Roles.SingleOrDefaultAsync(
            item => item.Id == roleId && item.DeletedAt == null,
            cancellationToken);
        if (role is null)
        {
            ErrorMessage = "The selected user group no longer exists.";
            return Back(roleDashboard);
        }

        if (!canAccessGlobal && role.RoleCode.Equals("SYSTEM_DEVELOPER", StringComparison.OrdinalIgnoreCase))
        {
            ErrorMessage = "System Developer must retain Global Workspace access so organisation access can always be repaired.";
            return Back(roleDashboard);
        }

        role.CanAccessGlobal = canAccessGlobal;
        role.UpdatedAt = DateTimeOffset.UtcNow;
        role.UpdatedBy = GetUserId();
        audit.Record(
            "Role",
            AuditAction.Update,
            role.Id,
            $"{(canAccessGlobal ? "Enabled" : "Disabled")} Global Workspace access for {role.RoleCode}.",
            new { role.RoleCode, CanAccessGlobal = canAccessGlobal });

        await db.SaveChangesAsync(cancellationToken);
        SuccessMessage = $"{role.RoleName} can now {(canAccessGlobal ? "enter Global Workspace" : "use company workspaces only")}.";
        return Back(roleDashboard);
    }

    public async Task<IActionResult> OnPostGrantAsync(
        string roleDashboard,
        long userId,
        long companyId,
        bool isDefault,
        DateOnly? validFrom,
        DateOnly? validUntil,
        CancellationToken cancellationToken)
    {
        var gate = await GateAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanCreate && !CanEdit) return Forbid();

        var account = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(user => user.Id == userId && user.DeletedAt == null
                && (user.EmployeeId == null || db.Employees.Any(employee =>
                    employee.Id == user.EmployeeId
                    && employee.DeletedAt == null
                    && _authorizedCompanyIds.Contains(employee.CompanyId))), cancellationToken);
        var company = await db.Companies.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == companyId
                && _authorizedCompanyIds.Contains(item.Id)
                && item.DeletedAt == null && item.IsActive, cancellationToken);
        if (account is null || company is null)
        {
            ErrorMessage = "Select an existing user and an active company.";
            return Back(roleDashboard, userId);
        }

        if (account.EmployeeId is { } employeeId)
        {
            var homeCompanyId = await db.Employees.AsNoTracking()
                .Where(employee => employee.Id == employeeId && employee.DeletedAt == null)
                .Select(employee => (long?)employee.CompanyId)
                .SingleOrDefaultAsync(cancellationToken);
            if (homeCompanyId == companyId)
            {
                ErrorMessage = "The home company is always available and does not need an extra access record.";
                return Back(roleDashboard, userId);
            }
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        validFrom ??= today;
        if (validUntil is { } until && until < validFrom.Value)
        {
            ErrorMessage = "The end date cannot be earlier than the start date.";
            return Back(roleDashboard, userId);
        }

        var grant = await db.UserCompanyAccesses.SingleOrDefaultAsync(
            item => item.UserId == userId && item.CompanyId == companyId,
            cancellationToken);
        if (grant is null)
        {
            if (!CanCreate) return Forbid();
            grant = new UserCompanyAccess { UserId = userId, CompanyId = companyId };
            db.UserCompanyAccesses.Add(grant);
        }
        else if (!CanEdit)
        {
            return Forbid();
        }

        grant.ValidFrom = validFrom;
        grant.ValidUntil = validUntil;
        grant.IsDefault = isDefault;

        if (isDefault)
        {
            var otherDefaults = await db.UserCompanyAccesses
                .Where(item => item.UserId == userId && item.CompanyId != companyId && item.IsDefault)
                .ToListAsync(cancellationToken);
            foreach (var other in otherDefaults) other.IsDefault = false;
        }

        audit.Record(
            "UserCompanyAccess",
            AuditAction.Update,
            userId,
            "Saved company access.",
            new { UserId = userId, CompanyId = companyId, IsDefault = isDefault, ValidFrom = validFrom, ValidUntil = validUntil });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            SuccessMessage = $"Company access for {company.CompanyName} was saved.";
        }
        catch (DbUpdateException)
        {
            ErrorMessage = "That company access could not be saved. Reload the page and try again.";
        }

        return Back(roleDashboard, userId);
    }

    public async Task<IActionResult> OnPostRevokeAsync(
        string roleDashboard,
        long grantId,
        long userId,
        CancellationToken cancellationToken)
    {
        var gate = await GateAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanDelete) return Forbid();

        var manageableUser = await db.Users.AsNoTracking().AnyAsync(user =>
            user.Id == userId && user.DeletedAt == null
            && (user.EmployeeId == null || db.Employees.Any(employee =>
                employee.Id == user.EmployeeId
                && employee.DeletedAt == null
                && _authorizedCompanyIds.Contains(employee.CompanyId))), cancellationToken);
        if (!manageableUser) return Forbid();

        var grant = await db.UserCompanyAccesses.SingleOrDefaultAsync(
            item => item.Id == grantId && item.UserId == userId
                && _authorizedCompanyIds.Contains(item.CompanyId),
            cancellationToken);
        if (grant is not null)
        {
            db.UserCompanyAccesses.Remove(grant);
            audit.Record(
                "UserCompanyAccess",
                AuditAction.Delete,
                userId,
                "Revoked company access.",
                new { UserId = userId, CompanyId = grant.CompanyId });
            await db.SaveChangesAsync(cancellationToken);
            SuccessMessage = "Company access was removed. The user's home company remains available.";
        }

        return Back(roleDashboard, userId);
    }

    private IActionResult Back(string roleDashboard, long? userId = null) =>
        RedirectToPage("/Dashboard/CompanyAccessSetup", new { roleDashboard, userId });

    private long? GetUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private async Task<IActionResult?> GateAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
            return LocalRedirect(dashboardResolver.Resolve(roleCode));

        if (!User.IsGlobalWorkspace()) return Forbid();
        var currentUserId = GetUserId();
        if (!currentUserId.HasValue) return Forbid();
        _authorizedCompanyIds = (await companyContext.GetAuthorizedCompanyIdsAsync(
                currentUserId.Value, includeInactive: true, cancellationToken))
            .ToHashSet();
        if (_authorizedCompanyIds.Count == 0) return Forbid();

        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(User, Slug, cancellationToken);
            if (access is null) return Forbid();
            CanCreate = access.CanCreate;
            CanEdit = access.CanEdit;
            CanDelete = access.CanDelete;
            return null;
        }

        if (roleCode is not ("SYSTEM_DEVELOPER" or "SUPER_ADMIN")) return Forbid();
        CanCreate = CanEdit = CanDelete = true;
        return null;
    }
}
