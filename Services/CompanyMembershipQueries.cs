using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public static class CompanyMembershipQueries
{
    /// <summary>Eligibility to work in a company, not a grant of module permissions.</summary>
    public static IQueryable<UserAccount> EligibleCompanyUsers(this HrmsDbContext db, long? companyId)
    {
        var users = db.Users.AsNoTracking().Where(u => u.DeletedAt == null);
        if (!db.CompanyAuthorizationEnabled)
            return users.Where(u => u.EmployeeId.HasValue && db.Employees.Any(e => e.Id == u.EmployeeId
                && e.DeletedAt == null && (companyId == null || e.CompanyId == companyId)));
        if (!companyId.HasValue) return users.Where(u => false);
        var timezone = db.Companies.AsNoTracking().Where(c => c.Id == companyId && c.IsActive && c.DeletedAt == null)
            .Select(c => c.Timezone).FirstOrDefault();
        if (timezone == null) return users.Where(u => false);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, CompanyTimeService.Resolve(timezone)).DateTime);
        return users.Where(u => db.Employees.Any(e => e.Id == u.EmployeeId && e.DeletedAt == null && e.CompanyId == companyId)
            || db.UserCompanyAccesses.Any(g => g.UserId == u.Id && g.CompanyId == companyId
                && (g.ValidFrom == null || g.ValidFrom <= today) && (g.ValidUntil == null || g.ValidUntil >= today)));
    }
}
