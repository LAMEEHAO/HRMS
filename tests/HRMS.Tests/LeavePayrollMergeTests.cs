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

public sealed class LeavePayrollMergeTests(SqlServerFixture fixture)
    : IClassFixture<SqlServerFixture>
{
    private sealed class CompanyScope(long id) : ICurrentCompanyContext
    {
        public long? CompanyId => id;

        public long RequireCompanyId() => id;
    }

    private static Company Company() =>
        new()
        {
            CompanyCode = Guid.NewGuid().ToString("N")[..10],
            CompanyName = "Merge test",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

    private static DefaultHttpContext Context(string role = "HR_MANAGER") =>
        new()
        {
            User = new ClaimsPrincipal(
                new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, role) }, "test")
            ),
        };

    [Fact]
    private static HolidayCalendarModel CalendarModel(
        HrmsLogin.Data.HrmsDbContext db,
        long companyId,
        DefaultHttpContext http
    ) =>
        new(
            db,
            new CompanyScope(companyId),
            new HrmsAuditWriter(db, new HttpContextAccessor { HttpContext = http })
        )
        {
            PageContext = new PageContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new EmptyTempData()),
        };

    [Fact]
    public async Task CalendarViewIsReadOnlyAndListsEachWeekdayOnceEvenWithBranchRows()
    {
        await using var db = fixture.NewContext();
        var company = Company();
        var other = Company();
        db.Companies.AddRange(company, other);
        await db.SaveChangesAsync();
        var http = Context();
        var model = CalendarModel(db, company.Id, http);
        // A branch specific row for the same weekday must not make Monday appear twice.
        db.CompanyWorkingDays.Add(
            new CompanyWorkingDay
            {
                CompanyId = company.Id,
                BranchId = 987654,
                DayOfWeek = DayOfWeek.Monday,
                IsWorkingDay = true,
                WorkingHours = 8,
            }
        );
        await db.SaveChangesAsync();
        await model.OnGetAsync(2026, 10, other.Id, "settings");
        Assert.Equal(company.Id, model.SelectedCompanyId);
        Assert.Single(model.Companies);
        Assert.Equal(7, model.WorkingDays.Count);
        Assert.Equal(7, model.WorkingDays.Select(w => w.DayOfWeek).Distinct().Count());
        Assert.Equal(7, model.ShiftDays.Count);
        Assert.Equal(1, await db.CompanyWorkingDays.CountAsync(w => w.CompanyId == company.Id));
        Assert.False(await db.CompanyShifts.AnyAsync(s => s.CompanyId == company.Id));
        Assert.IsType<ForbidResult>(
            await model.OnPostSaveShiftsAsync(other.Id, 2026, 10, [], [], [], [], [])
        );
        Assert.IsType<ForbidResult>(await model.OnPostAddAsync(other.Id, 2026, 10));
        Assert.IsType<ForbidResult>(await model.OnPostEditAsync(Guid.NewGuid(), other.Id));
        Assert.IsType<ForbidResult>(
            await model.OnPostDeleteAsync(Guid.NewGuid(), other.Id, 2026, 10)
        );
    }

    [Fact]
    public async Task SavingShiftsMakesDaysWorkingUpdatesTimesRemovesShiftsAndIsAudited()
    {
        await using var db = fixture.NewContext();
        var company = Company();
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        var http = Context();
        var model = CalendarModel(db, company.Id, http);
        var mon = (int)DayOfWeek.Monday;
        var sat = (int)DayOfWeek.Saturday;

        // Monday gets two shifts, Saturday one: both become working days, other days do not.
        Assert.IsType<RedirectToPageResult>(
            await model.OnPostSaveShiftsAsync(
                company.Id,
                2026,
                10,
                [mon, mon, sat],
                ["Morning", "Afternoon", "Half day"],
                ["09:00", "14:00", "09:00"],
                ["13:00", "18:00", "13:00"],
                [0, 0, 0]
            )
        );
        var days = await db
            .CompanyWorkingDays.AsNoTracking()
            .Where(w => w.CompanyId == company.Id)
            .ToListAsync();
        Assert.Equal(7, days.Count);
        Assert.True(days.Single(d => d.DayOfWeek == DayOfWeek.Monday).IsWorkingDay);
        Assert.Equal(8m, days.Single(d => d.DayOfWeek == DayOfWeek.Monday).WorkingHours);
        Assert.True(days.Single(d => d.DayOfWeek == DayOfWeek.Saturday).IsWorkingDay);
        Assert.False(days.Single(d => d.DayOfWeek == DayOfWeek.Tuesday).IsWorkingDay);
        Assert.Equal(3, await db.CompanyShifts.CountAsync(s => s.CompanyId == company.Id));
        Assert.Equal(
            1,
            await db.AuditLogs.CountAsync(a =>
                a.EntityType == "WorkingShift" && a.EntityId == company.Id
            )
        );

        // Overlapping shifts are rejected and nothing changes.
        await model.OnPostSaveShiftsAsync(
            company.Id,
            2026,
            10,
            [mon, mon],
            ["A", "B"],
            ["09:00", "12:00"],
            ["13:00", "15:00"],
            [0, 0]
        );
        Assert.False(model.IsSuccess);
        Assert.Equal(3, await db.CompanyShifts.CountAsync(s => s.CompanyId == company.Id));

        // Update Monday to one shorter shift and remove Saturday entirely.
        Assert.IsType<RedirectToPageResult>(
            await model.OnPostSaveShiftsAsync(
                company.Id,
                2026,
                10,
                [mon],
                ["Morning"],
                ["08:00"],
                ["12:00"],
                [0]
            )
        );
        days = await db
            .CompanyWorkingDays.AsNoTracking()
            .Where(w => w.CompanyId == company.Id)
            .ToListAsync();
        Assert.Equal(4m, days.Single(d => d.DayOfWeek == DayOfWeek.Monday).WorkingHours);
        Assert.False(days.Single(d => d.DayOfWeek == DayOfWeek.Saturday).IsWorkingDay);
        var shift = await db
            .CompanyShifts.AsNoTracking()
            .SingleAsync(s => s.CompanyId == company.Id);
        Assert.Equal(new TimeOnly(8, 0), shift.StartTime);
        Assert.Equal(new TimeOnly(12, 0), shift.EndTime);
        Assert.Equal(
            2,
            await db.AuditLogs.CountAsync(a =>
                a.EntityType == "WorkingShift" && a.EntityId == company.Id
            )
        );
    }

    [Fact]
    public async Task PayrollAuditPreservesSetupAndCalculationHistoryWithinCompany()
    {
        await using var db = fixture.NewContext();
        var company = Company();
        var other = Company();
        db.Companies.AddRange(company, other);
        await db.SaveChangesAsync();
        var employee = new Employee
        {
            CompanyId = company.Id,
            EmployeeNo = Guid.NewGuid().ToString("N")[..10],
            FullName = "Synthetic employee",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var foreign = new Employee
        {
            CompanyId = other.Id,
            EmployeeNo = Guid.NewGuid().ToString("N")[..10],
            FullName = "Other company",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Employees.AddRange(employee, foreign);
        await db.SaveChangesAsync();
        db.AuditLogs.AddRange(
            new AuditLog
            {
                EntityType = "PayrollSetup",
                CompanyId = company.Id,
                MetadataJson =
                    "{\"Section\":\"EPF\",\"Changes\":[{\"Field\":\"Rate\",\"OldValue\":11,\"NewValue\":12}]}",
                CreatedAt = DateTimeOffset.UtcNow,
            },
            new AuditLog
            {
                EntityType = "PayrollSetup",
                CompanyId = other.Id,
                MetadataJson = "{\"Changes\":[{\"Field\":\"OtherCompanyRate\"}]}",
                CreatedAt = DateTimeOffset.UtcNow,
            },
            new AuditLog
            {
                EntityType = "PayrollSetup",
                CompanyId = company.Id,
                MetadataJson = "invalid legacy JSON",
                CreatedAt = DateTimeOffset.UtcNow,
            }
        );
        db.PayrollAuditLogs.AddRange(
            new PayrollAuditLog
            {
                EmployeeId = (int)employee.Id,
                EmployeeName = "Synthetic employee",
                FieldName = "NetSalary",
                OldValue = 100,
                NewValue = 105,
                ModifiedBy = "Test",
                ModifiedAt = DateTime.UtcNow,
            },
            new PayrollAuditLog
            {
                EmployeeId = (int)foreign.Id,
                EmployeeName = "Other company",
                FieldName = "ForeignSalary",
                OldValue = 100,
                NewValue = 105,
                ModifiedBy = "Test",
                ModifiedAt = DateTime.UtcNow,
            }
        );
        await db.SaveChangesAsync();
        var model = new PayrollAuditModel(db, new CompanyScope(company.Id));
        await model.OnGetAsync();
        Assert.Equal(2, model.AuditLogs.Count);
        Assert.Contains(
            model.AuditLogs,
            a => a.EntityType == "PayrollSetup" && a.FieldName == "Rate"
        );
        Assert.Contains(
            model.AuditLogs,
            a => a.EntityType == "PayrollRun" && a.FieldName == "NetSalary"
        );
        Assert.All(model.AuditLogs, a => Assert.Equal(company.Id, a.CompanyId));
        model.FieldName = "NetSalary";
        await model.OnGetAsync();
        Assert.Single(model.AuditLogs);
    }

    [Theory]
    [InlineData("Production", "HR_MANAGER")]
    [InlineData("Development", "EMPLOYEE")]
    public async Task PayrollDeletionFailsClosedOutsideExplicitDisposableTestAccess(
        string environment,
        string role
    )
    {
        await using var db = fixture.NewContext();
        var run = new PayrollRun { PayPeriod = "TEST", Status = "Paid" };
        db.PayrollRuns.Add(run);
        await db.SaveChangesAsync();
        var http = Context(role);
        var model = new HistoryModel(db, new TestEnvironment { EnvironmentName = environment })
        {
            PageContext = new PageContext { HttpContext = http },
        };
        Assert.False(model.CanDeleteTestRuns);
        Assert.IsType<ForbidResult>(await model.OnPostDeleteTestRunAsync(run.PayrollRunID));
        Assert.True(await db.PayrollRuns.AnyAsync(r => r.PayrollRunID == run.PayrollRunID));
    }

    private sealed class EmptyTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) =>
            new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    [Fact]
    public async Task ExplicitDisposableTestDeletionRetainsRetryStrategyCompatibility()
    {
        await using var db = fixture.NewContext();
        var run = new PayrollRun { PayPeriod = "DISPOSABLE-TEST", Status = "Paid" };
        db.PayrollRuns.Add(run);
        await db.SaveChangesAsync();
        var http = Context();
        var model = new HistoryModel(db, new TestEnvironment())
        {
            PageContext = new PageContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new EmptyTempData()),
        };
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
