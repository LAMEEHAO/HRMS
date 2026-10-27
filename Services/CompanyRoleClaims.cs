using System.Security.Claims;
using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public static class CompanyRoleClaims
{
    public static async Task RefreshAsync(HrmsDbContext db, ClaimsIdentity identity, long userId, long companyId,
        ICompanyTimeService time, CancellationToken ct)
    {
        if (!db.CompanyAuthorizationEnabled) return;
        var today = await time.GetTodayForCompanyAsync(companyId, ct);
        db.AuthorizationDate = today;
        var selected = await db.UserRoles.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.UserId == userId && r.CompanyId == companyId && r.ValidFrom <= today
                && (r.ValidUntil == null || r.ValidUntil >= today) && r.Role.IsActive && r.Role.DeletedAt == null)
            .OrderByDescending(r => r.IsPrimary).ThenBy(r => r.RoleId)
            .Select(r => new { r.Role.RoleCode, r.Role.RoleName }).FirstOrDefaultAsync(ct);
        foreach (var claim in identity.FindAll(ClaimTypes.Role).Concat(identity.FindAll("role_name")).ToList()) identity.RemoveClaim(claim);
        identity.AddClaim(new(ClaimTypes.Role, selected?.RoleCode ?? "UNASSIGNED"));
        identity.AddClaim(new("role_name", selected?.RoleName ?? "Unassigned"));
    }
}
