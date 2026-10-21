using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record CompanyChoice(long Id, string Code, string Name, bool IsDefault, bool IsHomeCompany)
{
    public string? LogoUrl { get; init; }

    // Reuse the saved company logo without fetching or copying it on the server.
    // Reject unsafe legacy values; company names/initials remain usable without an image.
    public string? DisplayLogoUrl
    {
        get
        {
            var value = LogoUrl?.Trim();
            if (ProfileImageService.IsManaged(value)) return value;
            if (string.IsNullOrEmpty(value) || value.Length > 500 || value.Any(char.IsControl)) return null;
            if (value.StartsWith("/uploads/company-logos/", StringComparison.OrdinalIgnoreCase)
                && !value.Contains('\\') && !value.Contains('%') && !value.Contains("..", StringComparison.Ordinal)) return value;
            return Uri.TryCreate(value, UriKind.Absolute, out var uri)
                && uri.Scheme is "https" or "http" && string.IsNullOrEmpty(uri.UserInfo) ? value : null;
        }
    }
}

public static class CompanyClaims
{
    public const string CompanyId = "company_id";
    public const string CompanyCode = "company_code";
    public const string CompanyName = "company_name";
    public const string CanSwitch = "can_switch_company";
    // Retained only so cookies issued before the System Administration migration
    // can have the obsolete claim removed when they are refreshed.
    public const string LegacyWorkspaceScope = "workspace_scope";

    public static long? GetCompanyId(this ClaimsPrincipal user) =>
        long.TryParse(user.FindFirstValue(CompanyId), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var id) ? id : null;

    public static IEnumerable<Claim> Build(CompanyChoice company, bool canSwitch) =>
    [
        new Claim(CompanyId, company.Id.ToString(CultureInfo.InvariantCulture)),
        new Claim(CompanyCode, company.Code),
        new Claim(CompanyName, company.Name),
        new Claim(CanSwitch, canSwitch ? "true" : "false")
    ];
}

public interface ICompanyContextService
{
    /// <summary>
    /// Resolves active companies from the employee's home company, valid
    /// user_company_access grants. Company membership is always explicit.
    /// </summary>
    Task<IReadOnlyList<CompanyChoice>> GetAllowedAsync(long userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<long>> GetAuthorizedCompanyIdsAsync(
        long userId,
        bool includeInactive = false,
        CancellationToken cancellationToken = default);
}

public interface ICurrentCompanyContext
{
    long? CompanyId { get; }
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
    public long RequireCompanyId() => CompanyId
        ?? throw new InvalidOperationException(
            "An active company is required. Sign out and sign in again to select a company workspace.");
}

public sealed class CompanyContextService(HrmsDbContext db, ICompanyTimeService? companyTime = null) : ICompanyContextService
{
    private static bool IsHeadquarters(string code, string name) =>
        code.Trim().Equals("HQ", StringComparison.OrdinalIgnoreCase)
        || name.Trim().Equals("HQ Holding Sdn Bhd", StringComparison.OrdinalIgnoreCase)
        || name.Trim().Equals("HQ Holdings Sdn Bhd", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Chooses a starting company exclusively from the caller's authorized
    /// choices. The order is: sole company, HQ, configured default, home, then
    /// the first deterministic choice.
    /// </summary>
    public static CompanyChoice? SelectDefault(IReadOnlyList<CompanyChoice> choices)
    {
        if (choices.Count == 0) return null;
        if (choices.Count == 1) return choices[0];
        return choices.FirstOrDefault(choice => IsHeadquarters(choice.Code, choice.Name))
            ?? choices.FirstOrDefault(choice => choice.IsDefault)
            ?? choices.FirstOrDefault(choice => choice.IsHomeCompany)
            ?? choices[0];
    }

    public async Task<IReadOnlyList<long>> GetAuthorizedCompanyIdsAsync(
        long userId,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        var homeCompanyId = await (
            from user in db.Users.AsNoTracking()
            join employee in db.Employees.AsNoTracking() on user.EmployeeId equals employee.Id
            where user.Id == userId && user.DeletedAt == null && employee.DeletedAt == null
            select (long?)employee.CompanyId)
            .SingleOrDefaultAsync(cancellationToken);

        var grants = await db.UserCompanyAccesses.AsNoTracking()
            .Where(grant => grant.UserId == userId)
            .ToListAsync(cancellationToken);
        var candidateIds = grants.Select(grant => grant.CompanyId).Append(homeCompanyId ?? 0).Distinct().ToArray();
        var companies = await db.Companies.AsNoTracking()
            .Where(company => company.DeletedAt == null
                && (includeInactive || company.IsActive)
                && candidateIds.Contains(company.Id))
            .OrderBy(company => company.CompanyName)
            .ToListAsync(cancellationToken);
        var allowed = new List<long>();
        foreach (var company in companies)
        {
            if (company.Id == homeCompanyId) { allowed.Add(company.Id); continue; }
            var today = companyTime is null ? DateOnly.FromDateTime(DateTime.UtcNow)
                : await companyTime.GetTodayForCompanyAsync(company.Id, cancellationToken);
            if (grants.Any(grant => grant.CompanyId == company.Id
                && (grant.ValidFrom == null || grant.ValidFrom <= today)
                && (grant.ValidUntil == null || grant.ValidUntil >= today))) allowed.Add(company.Id);
        }
        return allowed;
    }

    public async Task<IReadOnlyList<CompanyChoice>> GetAllowedAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        // Exit disables the linked account; existing sessions must not retain company access.
        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.IsActive && u.DeletedAt == null, cancellationToken))
            return [];
        var homeCompanyId = await (
            from user in db.Users.AsNoTracking()
            join employee in db.Employees.AsNoTracking() on user.EmployeeId equals employee.Id
            where user.Id == userId
                  && user.DeletedAt == null
                  && employee.DeletedAt == null
            select (long?)employee.CompanyId)
            .SingleOrDefaultAsync(cancellationToken);

        var grants = await db.UserCompanyAccesses.AsNoTracking()
            .Where(grant => grant.UserId == userId)
            .ToListAsync(cancellationToken);

        var grantIds = grants.Select(grant => grant.CompanyId).ToArray();
        var companies = await db.Companies.AsNoTracking()
            .Where(company => company.DeletedAt == null
                && company.IsActive
                && (company.Id == homeCompanyId || grantIds.Contains(company.Id)))
            .OrderBy(company => company.CompanyName)
            .Select(company => new { company.Id, company.CompanyCode, company.CompanyName, company.LogoUrl })
            .ToListAsync(cancellationToken);

        var validGrants = new List<UserCompanyAccess>();
        foreach (var grant in grants)
        {
            var today = companyTime is null ? DateOnly.FromDateTime(DateTime.UtcNow)
                : await companyTime.GetTodayForCompanyAsync(grant.CompanyId, cancellationToken);
            if ((grant.ValidFrom == null || grant.ValidFrom <= today)
                && (grant.ValidUntil == null || grant.ValidUntil >= today)) validGrants.Add(grant);
        }
        var validGrantIds = validGrants.Select(grant => grant.CompanyId).ToHashSet();
        companies = companies.Where(value => value.Id == homeCompanyId || validGrantIds.Contains(value.Id)).ToList();

        var configuredDefaultIds = validGrants
            .Where(grant => grant.IsDefault)
            .Select(grant => grant.CompanyId)
            .ToHashSet();
        var choices = companies.Select(company => new CompanyChoice(
                company.Id,
                company.CompanyCode,
                company.CompanyName,
                configuredDefaultIds.Contains(company.Id),
                company.Id == homeCompanyId) { LogoUrl = company.LogoUrl })
            .ToList();
        var effectiveDefault = SelectDefault(choices);
        return choices.Select(choice => choice with
        {
            IsDefault = choice.Id == effectiveDefault?.Id
        }).ToList();
    }
}
