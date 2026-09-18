using System.Security.Claims;
using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Services;

public static class KpiAuth
{
    public static readonly string[] ManagerRoles = ["superadmin", "hr_manager"];

    public static string RoleOf(ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.Role) ?? "";

    public static bool CanManage(ClaimsPrincipal user)
    {
        var role = RoleOf(user);
        return ManagerRoles.Contains(role);
    }

    public static bool IsBuildingManager(ClaimsPrincipal user) => RoleOf(user) == "building_manager";
    public static bool IsStaff(ClaimsPrincipal user) => RoleOf(user) == "staff";
    public static bool CanEditPerformance(ClaimsPrincipal user) => CanManage(user) || IsBuildingManager(user);

    public static Task<Employee?> CurrentEmployeeAsync(HrmsDbContext db, ClaimsPrincipal user)
    {
        var email = user.FindFirstValue(ClaimTypes.Email) ?? user.Identity?.Name;
        return string.IsNullOrWhiteSpace(email)
            ? Task.FromResult<Employee?>(null)
            : db.Employees.SingleOrDefaultAsync(e => e.Email == email);
    }

    public static bool CanAccessEmployee(ClaimsPrincipal user, Employee? currentEmployee, int? employeeId, int? employeeSiteId)
    {
        if (CanManage(user)) return true;
        if (currentEmployee is null || employeeId is null) return false;
        if (IsBuildingManager(user))
            return currentEmployee.SiteId is not null && currentEmployee.SiteId == employeeSiteId;
        return IsStaff(user) && currentEmployee.EmployeeID == employeeId;
    }
}
