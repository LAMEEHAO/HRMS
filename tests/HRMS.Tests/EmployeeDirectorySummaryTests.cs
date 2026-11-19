using HrmsLogin.Models;
using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public class EmployeeDirectorySummaryTests
{
    [Fact]
    public void New_joiners_matches_summary_window_and_excludes_future_starts()
    {
        var today = new DateOnly(2026, 11, 16);
        var employees = new[] { -31, -30, -1, 0, 1 }.Select(offset =>
            new Employee { DateOfJoining = today.AddDays(offset) }).AsQueryable();
        var result = EmployeeDirectoryFilters.ApplyView(employees, "new-joiners", today).ToArray();
        Assert.Equal(3, result.Length);
        Assert.All(result, e => Assert.InRange(e.DateOfJoining, today.AddDays(-30), today));
        Assert.Equal("new-joiners", EmployeeDirectoryFilters.NormalizeView(" NEW-JOINERS "));
    }
}
