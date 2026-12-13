using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

internal static class LeaveCoverage
{
    internal static async Task<List<T>> ReadAsync<T>(HrmsDbContext db, WorkingCalendarService calendar,
        long companyId, IQueryable<Employee> employees, Func<DateTime, LeaveApplication, T> project,
        CancellationToken ct)
    {
        var today = DateTime.Today;
        var start = new DateTime(today.Year, today.Month, 1);
        var next = start.AddMonths(1);
        var end = next.AddDays(-1);
        var applications = await (from leave in db.LeaveApplications.AsNoTracking()
            join account in db.Users.AsNoTracking() on leave.UserId equals account.Id.ToString()
            join employee in employees on account.EmployeeId equals (long?)employee.Id
            where leave.Status == "Approved" && leave.FromDate < next && leave.ToDate >= start
                && (leave.CompanyId == null || leave.CompanyId == companyId)
            orderby leave.FromDate, leave.Id
            select new { Leave = leave, EmployeeId = employee.Id }).ToListAsync(ct);

        var dates = new Dictionary<long, HashSet<DateTime>>();
        var result = new List<T>();
        foreach (var row in applications)
        {
            if (!dates.TryGetValue(row.EmployeeId, out var working))
                dates[row.EmployeeId] = working = await calendar.ListWorkingDatesAsync(row.EmployeeId, start, end, ct);
            for (var date = row.Leave.FromDate.Date < start ? start : row.Leave.FromDate.Date;
                date < next && date <= row.Leave.ToDate.Date; date = date.AddDays(1))
            {
                if (working.Contains(date)) result.Add(project(date, row.Leave));
            }
        }
        return result;
    }
}
