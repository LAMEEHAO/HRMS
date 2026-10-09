using System.Security.Claims;
using HrmsLogin.Models;
using HrmsLogin.Pages.HolidayCalendar;
using HrmsLogin.Pages.Payroll;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace HRMS.Tests;

public sealed class LeavePayrollMergeTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private sealed class CompanyScope(long id) : ICurrentCompanyContext
    {
        public long? CompanyId => id;
        public long RequireCompanyId() => id;
    }
    private static Company Company() => new() { CompanyCode = Guid.NewGuid().ToString("N")[..10], CompanyName = "Merge test", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
    private static DefaultHttpContext Context(string role = "HR_MANAGER") => new() { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, role) }, "test")) };

    [Fact]
    public async Task CalendarViewIsReadOnlyAndFirstSaveUsesStableKeysThenUpdatesIdempotently()
    {
        await using var db = fixture.NewContext(); var company = Company(); var other = Company();
        db.Companies.AddRange(company, other); await db.SaveChangesAsync();
        var http = Context();
        var model = new HolidayCalendarModel(db, new CompanyScope(company.Id)) { PageContext = new PageContext { HttpContext = http }, TempData = new TempDataDictionary(http, new EmptyTempData()) };
        await model.OnGetAsync(2026, 10, other.Id, "settings");
        Assert.Equal(company.Id, model.SelectedCompanyId); Assert.Single(model.Companies);
        Assert.Equal(7, model.WorkingDays.Count); Assert.Equal(7, model.WorkingDays.Select(w => w.Id).Distinct().Count());
        Assert.All(model.WorkingDays, w => Assert.True(w.Id < 0));
        Assert.False(await db.CompanyWorkingDays.AnyAsync(w => w.CompanyId == company.Id));
        Assert.IsType<ForbidResult>(await model.OnPostSaveWorkingDaysAsync(other.Id, 2026, 10, []));
        Assert.IsType<ForbidResult>(await model.OnPostAddAsync(other.Id, 2026, 10));
        Assert.IsType<ForbidResult>(await model.OnPostEditAsync(Guid.NewGuid(), other.Id));
        Assert.IsType<ForbidResult>(await model.OnPostDeleteAsync(Guid.NewGuid(), other.Id, 2026, 10));
        http.Request.ContentType = "application/x-www-form-urlencoded";
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues> { ["WorkingHours_-2"] = "7.5" });
        Assert.IsType<RedirectToPageResult>(await model.OnPostSaveWorkingDaysAsync(company.Id, 2026, 10, [-2]));
        var days = await db.CompanyWorkingDays.AsNoTracking().Where(w => w.CompanyId == company.Id).ToListAsync();
        Assert.Equal(7, days.Count); Assert.All(days, w => Assert.True(w.Id > 0));
        var monday = days.Single(w => w.DayOfWeek == DayOfWeek.Monday);
        Assert.True(monday.IsWorkingDay); Assert.Equal(7.5m, monday.WorkingHours);
        Assert.All(days.Where(w => w.DayOfWeek != DayOfWeek.Monday), w => { Assert.False(w.IsWorkingDay); Assert.Equal(0, w.WorkingHours); });
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues> { [$"WorkingHours_{monday.Id}"] = "6" });
        Assert.IsType<RedirectToPageResult>(await model.OnPostSaveWorkingDaysAsync(company.Id, 2026, 10, [monday.Id]));
        Assert.Equal(7, await db.CompanyWorkingDays.CountAsync(w => w.CompanyId == company.Id));
        Assert.Equal(6, (await db.CompanyWorkingDays.AsNoTracking().SingleAsync(w => w.Id == monday.Id)).WorkingHours);
        Assert.False(await db.CompanyWorkingDays.AnyAsync(w => w.CompanyId == other.Id));
    }

    [Fact]
    public async Task PayrollAuditPreservesSetupAndCalculationHistoryWithinCompany()
    {
        await using var db = fixture.NewContext(); var company = Company(); var other = Company();
        db.Companies.AddRange(company, other); await db.SaveChangesAsync();
        var employee = new Employee { CompanyId = company.Id, EmployeeNo = Guid.NewGuid().ToString("N")[..10], FullName = "Synthetic employee", CreatedAt = DateTimeOffset.UtcNow };
        var foreign = new Employee { CompanyId = other.Id, EmployeeNo = Guid.NewGuid().ToString("N")[..10], FullName = "Other company", CreatedAt = DateTimeOffset.UtcNow };
        db.Employees.AddRange(employee, foreign); await db.SaveChangesAsync();
        db.AuditLogs.AddRange(
            new AuditLog { EntityType = "PayrollSetup", CompanyId = company.Id, MetadataJson = "{\"Section\":\"EPF\",\"Changes\":[{\"Field\":\"Rate\",\"OldValue\":11,\"NewValue\":12}]}", CreatedAt = DateTimeOffset.UtcNow },
            new AuditLog { EntityType = "PayrollSetup", CompanyId = other.Id, MetadataJson = "{\"Changes\":[{\"Field\":\"OtherCompanyRate\"}]}", CreatedAt = DateTimeOffset.UtcNow },
            new AuditLog { EntityType = "PayrollSetup", CompanyId = company.Id, MetadataJson = "invalid legacy JSON", CreatedAt = DateTimeOffset.UtcNow });
        db.PayrollAuditLogs.AddRange(
            new PayrollAuditLog { EmployeeId = (int)employee.Id, EmployeeName = "Synthetic employee", FieldName = "NetSalary", OldValue = 100, NewValue = 105, ModifiedBy = "Test", ModifiedAt = DateTime.UtcNow },
            new PayrollAuditLog { EmployeeId = (int)foreign.Id, EmployeeName = "Other company", FieldName = "ForeignSalary", OldValue = 100, NewValue = 105, ModifiedBy = "Test", ModifiedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        var model = new PayrollAuditModel(db, new CompanyScope(company.Id));
        await model.OnGetAsync();
        Assert.Equal(2, model.AuditLogs.Count);
        Assert.Contains(model.AuditLogs, a => a.EntityType == "PayrollSetup" && a.FieldName == "Rate");
        Assert.Contains(model.AuditLogs, a => a.EntityType == "PayrollRun" && a.FieldName == "NetSalary");
        Assert.All(model.AuditLogs, a => Assert.Equal(company.Id, a.CompanyId));
        model.FieldName = "NetSalary"; await model.OnGetAsync(); Assert.Single(model.AuditLogs);
    }

    [Theory]
    [InlineData("Production", "HR_MANAGER")]
    [InlineData("Development", "EMPLOYEE")]
    public async Task PayrollDeletionFailsClosedOutsideExplicitDisposableTestAccess(string environment, string role)
    {
        await using var db = fixture.NewContext();
        var run = new PayrollRun { PayPeriod = "TEST", Status = "Paid" }; db.PayrollRuns.Add(run); await db.SaveChangesAsync();
        var http = Context(role);
        var model = new HistoryModel(db, new TestEnvironment { EnvironmentName = environment }) { PageContext = new PageContext { HttpContext = http } };
        Assert.False(model.CanDeleteTestRuns);
        Assert.IsType<ForbidResult>(await model.OnPostDeleteTestRunAsync(run.PayrollRunID));
        Assert.True(await db.PayrollRuns.AnyAsync(r => r.PayrollRunID == run.PayrollRunID));
    }
    private sealed class EmptyTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    [Fact]
    public async Task ExplicitDisposableTestDeletionRetainsRetryStrategyCompatibility()
    {
        await using var db = fixture.NewContext();
        var run = new PayrollRun { PayPeriod = "DISPOSABLE-TEST", Status = "Paid" }; db.PayrollRuns.Add(run); await db.SaveChangesAsync();
        var http = Context();
        var model = new HistoryModel(db, new TestEnvironment()) { PageContext = new PageContext { HttpContext = http }, TempData = new TempDataDictionary(http, new EmptyTempData()) };
        Assert.True(model.CanDeleteTestRuns);
        Assert.IsType<RedirectToPageResult>(await model.OnPostDeleteTestRunAsync(run.PayrollRunID));
        Assert.False(await db.PayrollRuns.AnyAsync(r => r.PayrollRunID == run.PayrollRunID));
    }
    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
