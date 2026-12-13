using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

internal static class LeaveRequestBalances
{
    internal static async Task<string?> ApplyAsync(
        HrmsDbContext db, LeaveYearService years, WorkingCalendarService calendar,
        LeaveApplication application, Employee employee, CancellationToken ct)
    {
        var company = employee.CompanyId;
        if (application.CompanyId is long recorded && recorded != company)
            return Loc.T("This request belongs to another company.");

        var type = await FindTypeAsync(db, company, application.LeaveType, false, ct);
        if (type is null)
            return Loc.T("The leave type '{0}' no longer exists.", Loc.T(application.LeaveType));

        Dictionary<int, decimal> quantities;
        try
        {
            quantities = await years.WorkingDaysByYearAsync(calendar, company, employee.Id,
                application.FromDate, application.ToDate,
                application.Duration.Equals("Half day", StringComparison.OrdinalIgnoreCase), ct);
        }
        catch (InvalidOperationException error) { return error.Message; }

        if (quantities.Count == 0)
            return Loc.T("This leave contains no working days.");

        var labels = quantities.Keys.ToArray();
        var balances = await db.LeaveBalances.Where(row => row.EmployeeID == employee.Id
            && row.LeaveTypeID == type.LeaveTypeID && labels.Contains(row.Year)).ToListAsync(ct);

        if (type.IsPaid)
        {
            foreach (var (year, days) in quantities)
            {
                var balance = balances.SingleOrDefault(row => row.Year == year);
                if (balance == null)
                    return Loc.T("No leave balance was found for leave year {0}.", year);
                if (days > balance.TotalDays - balance.UsedDays)
                    return Loc.T("Insufficient {0} balance for leave year {1}.", type.Name, year);
            }
        }

        foreach (var balance in balances)
            balance.UsedDays += quantities[balance.Year];
        application.Days = quantities.Values.Sum();
        return null;
    }

    internal static Task<LeaveType?> FindTypeAsync(
        HrmsDbContext db, long company, string name, bool activeOnly, CancellationToken ct)
        => db.LeaveTypes.AsNoTracking().Where(type => type.Name == name
            && type.CompanyId == company
            && (!activeOnly || type.IsActive))
            .OrderByDescending(type => type.CompanyId == company)
            .ThenByDescending(type => type.IsActive)
            .ThenBy(type => type.LeaveTypeID)
            .FirstOrDefaultAsync(ct);
}
