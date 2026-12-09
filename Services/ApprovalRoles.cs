using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

internal static class ApprovalRoles
{
    public static IQueryable<UserRole> ForCompany(HrmsDbContext db, long? companyId)
    {
        var roles = db.UserRoles.AsNoTracking()
            .Where(r => r.User.IsActive && r.User.DeletedAt == null && r.User.LockedAt == null);
        if (companyId == null) return roles.Where(_ => false);
        if (db.CompanyAuthorizationEnabled)
        {
            var eligibleUsers = db.EligibleCompanyUsers(companyId).Select(u => u.Id);
            return roles.IgnoreQueryFilters().Where(r => r.CompanyId == companyId && eligibleUsers.Contains(r.UserId));
        }

        // Legacy role rows do not contain a company id. Limit approval roles to the employee's home company.
        return roles.Where(r => db.Employees.Any(e => e.Id == r.User.EmployeeId &&
            e.CompanyId == companyId && e.IsActive && e.DeletedAt == null));
    }
}
