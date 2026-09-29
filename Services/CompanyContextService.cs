using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record CompanyChoice(long Id, string Code, string Name, bool IsDefault, bool IsHomeCompany);

public static class WorkspaceScopes
{
    public const string Global = "GLOBAL";
    public const string Company = "COMPANY";
}

public static class CompanyClaims
{
    public const string CompanyId = "company_id";
    public const string CompanyCode = "company_code";
    public const string CompanyName = "company_name";
    public const string CanSwitch = "can_switch_company";
    public const string WorkspaceScope = "workspace_scope";

    public static long? GetCompanyId(this ClaimsPrincipal user) =>
        long.TryParse(user.FindFirstValue(CompanyId), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var id) ? id : null;

    public static bool IsGlobalWorkspace(this ClaimsPrincipal user) =>
        string.Equals(user.FindFirstValue(WorkspaceScope), WorkspaceScopes.Global, StringComparison.OrdinalIgnoreCase);

    public static bool HasExplicitWorkspace(this ClaimsPrincipal user) =>
        user.HasClaim(claim => claim.Type == WorkspaceScope);

    public static IEnumerable<Claim> Build(CompanyChoice company, bool canSwitch) =>
    [
        new Claim(WorkspaceScope, WorkspaceScopes.Company),
        new Claim(CompanyId, company.Id.ToString(CultureInfo.InvariantCulture)),
        new Claim(CompanyCode, company.Code),
        new Claim(CompanyName, company.Name),
        new Claim(CanSwitch, canSwitch ? "true" : "false")
    ];

    public static IEnumerable<Claim> BuildGlobal(bool canSwitch) =>
    [
        new Claim(WorkspaceScope, WorkspaceScopes.Global),
        new Claim(CanSwitch, canSwitch ? "true" : "false")
    ];
}

public interface ICompanyContextService
{
    /// <summary>
    /// Resolves active companies from the employee's home company, valid
    /// user_company_access grants, and any active role marked cross-company.
    /// </summary>
    Task<IReadOnlyList<CompanyChoice>> GetAllowedAsync(long userId, CancellationToken cancellationToken = default);
    Task<bool> CanAccessGlobalAsync(long userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<long>> GetAuthorizedCompanyIdsAsync(
        long userId,
        bool includeInactive = false,
        CancellationToken cancellationToken = default);
}

public interface ICurrentCompanyContext
{
    long? CompanyId { get; }
    bool IsGlobal { get; }
    string Scope { get; }
    long RequireCompanyId();
}

/// <summary>
/// The company selected into the signed authentication cookie. Setup services
/// use this as their server-side tenant boundary; request fields are never
/// trusted to choose a different company.
/// </summary>
public sealed class CurrentCompanyContext(IHttpContextAccessor httpContextAccessor) : ICurrentCompanyContext
{
    public long? CompanyId => httpContextAccessor.HttpContext?.User.GetCompanyId();
    public bool IsGlobal => httpContextAccessor.HttpContext?.User.IsGlobalWorkspace() == true;
    public string Scope => IsGlobal ? WorkspaceScopes.Global : WorkspaceScopes.Company;

    public long RequireCompanyId() => CompanyId
        ?? throw new InvalidOperationException(
            "An active company is required. Sign out and sign in again to select a company workspace.");
}

public sealed class CompanyContextService(HrmsDbContext db) : ICompanyContextService
{
    public async Task<IReadOnlyList<long>> GetAuthorizedCompanyIdsAsync(
        long userId,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var homeCompanyId = await (
            from user in db.Users.AsNoTracking()
            join employee in db.Employees.AsNoTracking() on user.EmployeeId equals employee.Id
            where user.Id == userId && user.DeletedAt == null && employee.DeletedAt == null
            select (long?)employee.CompanyId)
            .SingleOrDefaultAsync(cancellationToken);

        var hasCrossCompanyRole = await db.UserRoles.AsNoTracking().AnyAsync(assignment =>
            assignment.UserId == userId
            && assignment.ValidFrom <= today
            && (assignment.ValidUntil == null || assignment.ValidUntil >= today)
            && assignment.Role.IsActive
            && assignment.Role.DeletedAt == null
            && assignment.Role.IsCrossCompany,
            cancellationToken);

        var grantedIds = db.UserCompanyAccesses.AsNoTracking()
            .Where(grant => grant.UserId == userId
                && (grant.ValidFrom == null || grant.ValidFrom <= today)
                && (grant.ValidUntil == null || grant.ValidUntil >= today))
            .Select(grant => grant.CompanyId);

        return await db.Companies.AsNoTracking()
            .Where(company => company.DeletedAt == null
                && (includeInactive || company.IsActive)
                && (hasCrossCompanyRole || company.Id == homeCompanyId || grantedIds.Contains(company.Id)))
            .OrderBy(company => company.CompanyName)
            .Select(company => company.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> CanAccessGlobalAsync(long userId, CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return await db.UserRoles.AsNoTracking().AnyAsync(assignment =>
            assignment.UserId == userId
            && assignment.ValidFrom <= today
            && (assignment.ValidUntil == null || assignment.ValidUntil >= today)
            && assignment.Role.IsActive
            && assignment.Role.DeletedAt == null
            && assignment.Role.CanAccessGlobal,
            cancellationToken);
    }

    public async Task<IReadOnlyList<CompanyChoice>> GetAllowedAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var homeCompanyId = await (
            from user in db.Users.AsNoTracking()
            join employee in db.Employees.AsNoTracking() on user.EmployeeId equals employee.Id
            where user.Id == userId
                  && user.DeletedAt == null
                  && employee.DeletedAt == null
            select (long?)employee.CompanyId)
            .SingleOrDefaultAsync(cancellationToken);

        var hasCrossCompanyRole = await db.UserRoles.AsNoTracking().AnyAsync(assignment =>
            assignment.UserId == userId
            && assignment.ValidFrom <= today
            && (assignment.ValidUntil == null || assignment.ValidUntil >= today)
            && assignment.Role.IsActive
            && assignment.Role.DeletedAt == null
            && assignment.Role.IsCrossCompany,
            cancellationToken);

        var grants = await db.UserCompanyAccesses.AsNoTracking()
            .Where(grant => grant.UserId == userId
                && (grant.ValidFrom == null || grant.ValidFrom <= today)
                && (grant.ValidUntil == null || grant.ValidUntil >= today))
            .Select(grant => new { grant.CompanyId, grant.IsDefault })
            .ToListAsync(cancellationToken);

        var grantIds = grants.Select(grant => grant.CompanyId).ToArray();
        var companies = await db.Companies.AsNoTracking()
            .Where(company => company.DeletedAt == null
                && company.IsActive
                && (hasCrossCompanyRole || company.Id == homeCompanyId || grantIds.Contains(company.Id)))
            .OrderBy(company => company.CompanyName)
            .Select(company => new { company.Id, company.CompanyCode, company.CompanyName })
            .ToListAsync(cancellationToken);

        var defaultCompanyId = grants
            .Where(grant => grant.IsDefault)
            .Select(grant => (long?)grant.CompanyId)
            .FirstOrDefault() ?? homeCompanyId;

        return companies.Select(company => new CompanyChoice(
                company.Id,
                company.CompanyCode,
                company.CompanyName,
                company.Id == defaultCompanyId,
                company.Id == homeCompanyId))
            .ToList();
    }
}
