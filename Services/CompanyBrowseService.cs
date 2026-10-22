using System.Security.Claims;
using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record CompanyBrowseRow(long Id, string Code, string Name, string? Logo, bool IsActive,
    bool IsAssigned, bool CanOpen, bool IsCurrent, bool IsHome);
public sealed record CompanyBrowseResult(IReadOnlyList<CompanyBrowseRow> Rows, int Total, int Page, int Pages);

public sealed class CompanyBrowseService(HrmsDbContext db, CompanyBrowseAccess access, ICompanyContextService companies)
{
    public const int PageSize = 24;

    public async Task<CompanyBrowseResult> LoadAsync(ClaimsPrincipal user, bool directory, string? search,
        string? status, int page, CancellationToken ct = default)
    {
        if (!await access.HasActiveAccountAsync(user, ct)
            || directory && !await access.CanViewDirectoryAsync(user, ct)) throw new UnauthorizedAccessException();
        var actor = long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var assigned = await companies.GetAuthorizedCompanyIdsAsync(actor, includeInactive: true, ct);
        var choices = await companies.GetAllowedAsync(actor, ct);
        var query = db.Companies.AsNoTracking().Where(c => c.DeletedAt == null);
        if (!directory) query = query.Where(c => assigned.Contains(c.Id));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(c => c.CompanyName.Contains(term) || c.CompanyCode.Contains(term));
        }
        if (status == "active") query = query.Where(c => c.IsActive);
        else if (status == "inactive") query = query.Where(c => !c.IsActive);
        var total = await query.CountAsync(ct);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, pages);
        // Deliberately exclude registration, contacts, employee counts, salary and business data.
        var rows = await query.OrderBy(c => c.CompanyName).ThenBy(c => c.Id)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(c => new { c.Id, c.CompanyCode, c.CompanyName, c.LogoUrl, c.IsActive }).ToListAsync(ct);
        return new(rows.Select(c => new CompanyBrowseRow(c.Id, c.CompanyCode, c.CompanyName,
            new CompanyChoice(c.Id, c.CompanyCode, c.CompanyName, false, false) { LogoUrl = c.LogoUrl }.DisplayLogoUrl,
            c.IsActive, assigned.Contains(c.Id), choices.Any(x => x.Id == c.Id), c.Id == user.GetCompanyId(),
            choices.Any(x => x.Id == c.Id && x.IsHomeCompany))).ToList(), total, page, pages);
    }
}
