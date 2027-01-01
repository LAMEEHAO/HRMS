using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

internal static class LeaveRequestBalances
{
    internal static async Task<string?> ApplyAsync(
        HrmsDbContext db,
        LeaveYearService years,
        WorkingCalendarService calendar,
        LeaveApplication application,
        Employee employee,
        CancellationToken ct
    )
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
            quantities = await years.WorkingDaysByYearAsync(
                calendar,
                company,
                employee.Id,
                application.FromDate,
                application.ToDate,
                application.Duration.Equals("Half day", StringComparison.OrdinalIgnoreCase),
                ct
            );
        }
        catch (InvalidOperationException error)
        {
            return error.Message;
        }

        if (quantities.Count == 0)
            return Loc.T("This leave contains no working days.");

        var labels = quantities.Keys.ToArray();
        var balances = await db
            .LeaveBalances.Where(row =>
                row.EmployeeID == employee.Id
                && row.LeaveTypeID == type.LeaveTypeID
                && labels.Contains(row.Year)
            )
            .ToListAsync(ct);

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
        db.Add(
            new LeaveApprovalBalanceSnapshot
            {
                LeaveApplicationId = application.Id,
                IsPaid = type.IsPaid,
                DeductionsJson = JsonSerializer.Serialize(
                    balances.ToDictionary(row => row.BalanceID, row => quantities[row.Year])
                ),
            }
        );
        application.Days = quantities.Values.Sum();
        return null;
    }

    internal static async Task<string?> RestoreAsync(
        HrmsDbContext db,
        LeaveYearService years,
        LeaveApplication application,
        Employee employee,
        CancellationToken ct
    )
    {
        var snapshot = await db.Set<LeaveApprovalBalanceSnapshot>().FindAsync([application.Id], ct);
        var deductions = new Dictionary<int, decimal>();
        bool paid;
        if (snapshot != null)
        {
            paid = snapshot.IsPaid;
            deductions =
                JsonSerializer.Deserialize<Dictionary<int, decimal>>(snapshot.DeductionsJson)
                ?? new();
        }
        else
        {
            var type = await FindTypeAsync(
                db,
                employee.CompanyId,
                application.LeaveType,
                false,
                ct
            );
            if (type == null)
                return Loc.T(
                    "HR must review the original leave balance before cancelling this request."
                );
            paid = type.IsPaid;
            var periods = await years.SplitAsync(
                employee.CompanyId,
                application.FromDate,
                application.ToDate,
                ct
            );
            var labels = periods.Select(part => part.Period.Label).Distinct().ToArray();
            var legacyBalances = await db
                .LeaveBalances.Where(row =>
                    row.EmployeeID == employee.Id
                    && row.LeaveTypeID == type.LeaveTypeID
                    && labels.Contains(row.Year)
                )
                .ToListAsync(ct);
            // Older approvals recorded only the total. Do not guess a split or whether an optional unpaid balance was charged.
            if (paid && labels.Length == 1 && legacyBalances.Count == 1 && application.Days > 0)
                deductions.Add(legacyBalances[0].BalanceID, application.Days);
            else if (paid || legacyBalances.Count != 0)
                return Loc.T(
                    "HR must review the original leave balance before cancelling this request."
                );
        }

        if (!paid)
        {
            var months = new List<string>();
            for (
                var month = new DateTime(application.FromDate.Year, application.FromDate.Month, 1);
                month <= application.ToDate;
                month = month.AddMonths(1)
            )
                months.Add(
                    month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture)
                );
            if (
                await (
                    from item in db.PayrollItems
                    join run in db.PayrollRuns on item.PayrollRunId equals run.PayrollRunID
                    where
                        item.EmployeeId == employee.Id
                        && run.CompanyId == employee.CompanyId
                        && run.Status != "Rejected"
                        && months.Contains(run.PayPeriod)
                    select item.Id
                ).AnyAsync(ct)
            )
                return Loc.T(
                    "This unpaid leave overlaps a saved payroll run. Ask Payroll to review the run before cancelling."
                );
        }

        var ids = deductions.Keys.ToArray();
        var balances = await db
            .LeaveBalances.Where(row =>
                row.EmployeeID == employee.Id && ids.Contains(row.BalanceID)
            )
            .ToListAsync(ct);
        if (
            balances.Count != deductions.Count
            || balances.Any(row =>
                deductions[row.BalanceID] <= 0 || row.UsedDays < deductions[row.BalanceID]
            )
        )
            return Loc.T(
                "HR must review the original leave balance before cancelling this request."
            );

        foreach (var balance in balances)
            balance.UsedDays -= deductions[balance.BalanceID];
        return null;
    }

    internal static Task<LeaveType?> FindTypeAsync(
        HrmsDbContext db,
        long company,
        string name,
        bool activeOnly,
        CancellationToken ct
    ) =>
        db
            .LeaveTypes.AsNoTracking()
            .Where(type =>
                type.Name == name && type.CompanyId == company && (!activeOnly || type.IsActive)
            )
            .OrderByDescending(type => type.CompanyId == company)
            .ThenByDescending(type => type.IsActive)
            .ThenBy(type => type.LeaveTypeID)
            .FirstOrDefaultAsync(ct);
}
