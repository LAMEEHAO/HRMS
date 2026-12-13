using System.Security.Claims;
using HrmsLogin.Models;
using HrmsLogin.Pages.Approval;
using HrmsLogin.Pages.CompanyCalendar;
using HrmsLogin.Pages.Payroll;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace HRMS.Tests;

public sealed partial class LeavePayrollMergeTests(SqlServerFixture fixture)
    : IClassFixture<SqlServerFixture>
{
    private static ApprovalNotifier TestApprovalNotifier(HrmsLogin.Data.HrmsDbContext db)
    {
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        var mail = new RecruitmentMessaging(db,
            new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider(),
            new RecruitmentSettings(db, config), templates: EmailTemplateTestSetup.Renderer(db));
        return new ApprovalNotifier(db, mail,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ApprovalNotifier>.Instance);
    }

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

    private static CompanyCalendarModel CalendarModel(
        HrmsLogin.Data.HrmsDbContext db,
        long companyId,
        DefaultHttpContext http,
        INavigationPermissionService? navigation = null
    ) =>
        new(
            db,
            new CompanyScope(companyId),
            new HrmsAuditWriter(db, new HttpContextAccessor { HttpContext = http }),
            navigation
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
        var model = CalendarModel(db, company.Id, http, new MergeNavigation(Grant("company-calendar")));
        await InitializePermissions(model);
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
        await InitializePermissions(model);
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
    public async Task PayrollAuditPreservesSetupEventsWithoutInferringLegacyCalculationTenant()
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
        var bundle = await ModuleAuditTestSetup.CreateAsync(db, company.Id);
        await ModuleAuditTestSetup.Grant(db, bundle, "payroll-audit", company.Id, true);
        var result = await bundle.Reader.ReadAsync(bundle.User, "payroll-audit", new());
        Assert.Equal(2, result.Rows.Count); // Includes the safely scoped malformed legacy event, without raw details.
        Assert.Contains(result.Rows, a => a.Changes.Any(c => c.Field == "Rate"));
        Assert.All(result.Rows, a => Assert.Equal("PayrollSetup", a.EntityType));
        Assert.Equal(2, await db.PayrollAuditLogs.CountAsync()); // Untouched, not assigned to a tenant by today's employee record.
        Assert.Empty((await bundle.Reader.ReadAsync(bundle.User, "payroll-audit", new() { Search = "NetSalary" })).Rows);
    }

    [Theory]
    [InlineData("Production", "HR_MANAGER")]
    [InlineData("Development", "EMPLOYEE")]
    [InlineData("Development", "SUPER_ADMIN")]
    [InlineData("Production", "SYSTEM_DEVELOPER")]
    public async Task PayrollDeletionFailsClosedOutsideExplicitDisposableTestAccess(
        string environment,
        string role
    )
    {
        await using var db = fixture.NewContext();
        var company = Company();
        db.Add(company);
        await db.SaveChangesAsync();
        var run = new PayrollRun { CompanyId = company.Id, PayPeriod = "TEST", Status = "Calculated" };
        db.PayrollRuns.Add(run);
        await db.SaveChangesAsync();
        var http = Context(role);
        var model = new HistoryModel(db, new TestEnvironment { EnvironmentName = environment })
        {
            PageContext = new PageContext { HttpContext = http },
        };
        Assert.False(model.CanDeleteTestRuns);
        Assert.IsType<ForbidResult>(await model.OnPostDeleteTestRunAsync(run.PayrollRunID));
        Assert.IsType<ForbidResult>(await model.OnPostDeletePayrollRunAsync(run.PayrollRunID));
        Assert.True(await db.PayrollRuns.AnyAsync(r => r.PayrollRunID == run.PayrollRunID));
    }

    private sealed class EmptyTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) =>
            new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    [Fact]
    public async Task DisposableTestDeletionCannotRemovePayrollAuditHistory()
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
        Assert.False(model.CanDeleteTestRuns);
        Assert.IsType<ForbidResult>(await model.OnPostDeleteTestRunAsync(run.PayrollRunID));
        Assert.True(await db.PayrollRuns.AnyAsync(r => r.PayrollRunID == run.PayrollRunID));
    }

    [Fact]
    public async Task ClaimsAndCarryOverRespectCompanyScopeIncludingForgedPostIds()
    {
        await using var db = fixture.NewContext();
        var company = Company(); var other = Company();
        db.Companies.AddRange(company, other);
        await db.SaveChangesAsync();
        var local = new Employee { CompanyId = company.Id, FullName = "Local", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        var foreign = new Employee { CompanyId = other.Id, FullName = "Other", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Employees.AddRange(local, foreign);
        await db.SaveChangesAsync();
        var uid = await fixture.AddUserAsync($"claims-{Guid.NewGuid():N}@example.invalid");
        var account = await db.Users.SingleAsync(x => x.Id == uid);
        account.EmployeeId = foreign.Id;
        var ownClaim = new ClaimApplication { EmployeeId = local.Id, UserId = uid + 1, ClaimType = "Travel", Description = "Local", Amount = 10, ClaimDate = DateTime.Today };
        var foreignClaim = new ClaimApplication { EmployeeId = foreign.Id, UserId = uid, ClaimType = "Travel", Description = "Other", Amount = 20, ClaimDate = DateTime.Today };
        var localCarry = new PayrollCarryOverItem { EmployeeId = local.Id, Section = "Claim", Description = "Local", Amount = 10 };
        var foreignCarry = new PayrollCarryOverItem { EmployeeId = foreign.Id, Section = "Claim", Description = "Other", Amount = 20 };
        db.ClaimApplications.AddRange(ownClaim, foreignClaim);
        db.PayrollCarryOverItems.AddRange(localCarry, foreignCarry);
        await db.SaveChangesAsync();
        var http = Context();
        ((ClaimsIdentity)http.User.Identity!).AddClaim(new Claim(ClaimTypes.NameIdentifier, uid.ToString()));
        var scope = new CompanyScope(company.Id);
        var approvals = new ClaimsApprovalModel(db, scope, new TestEnvironment()) { PageContext = new PageContext { HttpContext = http }, TempData = new TempDataDictionary(http, new EmptyTempData()) };
        await InitializePermissions(approvals);
        await approvals.OnGetAsync();
        Assert.Equal(new[] { ownClaim.Id }, approvals.Claims.Select(x => x.Id));
        await approvals.OnPostApproveAsync(foreignClaim.Id, "forged");
        Assert.Equal("Pending", foreignClaim.Status);
        await approvals.OnPostApproveAsync(ownClaim.Id, "checked");
        Assert.Equal("Approved", ownClaim.Status);
        Assert.Single(await db.PayrollCarryOverItems.Where(x => x.ClaimId == ownClaim.Id).ToListAsync());
        await approvals.OnPostApproveAsync(ownClaim.Id, "retry");
        Assert.Single(await db.PayrollCarryOverItems.Where(x => x.ClaimId == ownClaim.Id).ToListAsync());
        var carry = new CarryOverModel(db, scope) { PageContext = new PageContext { HttpContext = http }, TempData = new TempDataDictionary(http, new EmptyTempData()) };
        await InitializePermissions(carry);
        await carry.OnGetAsync();
        Assert.DoesNotContain(carry.Items, x => x.EmployeeId == foreign.Id);
        await carry.OnPostCancelAsync(foreignCarry.Id);
        Assert.Equal("Pending", foreignCarry.Status);
        await carry.OnPostAddAsync(foreign.Id, "Claim", "forged", 10);
        Assert.Single(await db.PayrollCarryOverItems.Where(x => x.EmployeeId == foreign.Id).ToListAsync());
        await carry.OnPostCancelAsync(localCarry.Id);
        Assert.Equal("Cancelled", localCarry.Status);
        var mine = new MyClaimsModel(db, scope, new ApprovalFlowService(db, [], new HrmsAuditWriter(db,new HttpContextAccessor{HttpContext=http}), TestApprovalNotifier(db)), new TestEnvironment()) { PageContext = new PageContext { HttpContext = http }, TempData = new TempDataDictionary(http, new EmptyTempData()) };
        await mine.OnGetAsync();
        Assert.Empty(mine.Claims);
        await mine.OnPostCancelAsync(foreignClaim.Id);
        Assert.Equal("Pending", foreignClaim.Status);
        Assert.IsType<ForbidResult>(await mine.OnPostSubmitAsync("Travel", DateTime.Today, 10, "Wrong company", null));

        db.ClaimApplications.AddRange(Enumerable.Range(1, 31).Select(number => new ClaimApplication
        {
            EmployeeId = local.Id, UserId = uid + 1, ClaimType = "Travel", Description = $"Local claim {number}",
            Amount = 10, ClaimDate = DateTime.Today
        }));
        await db.SaveChangesAsync();
        await approvals.OnGetAsync();
        Assert.Equal(2, approvals.TotalPages);
        Assert.Equal(30, approvals.Claims.Count);
        Assert.All(approvals.Claims, claim => Assert.Equal("Pending", claim.Status));
        approvals.PageNumber = int.MaxValue;
        await approvals.OnGetAsync();
        Assert.Equal(2, approvals.PageNumber);
        Assert.Equal(2, approvals.Claims.Count);
        Assert.Equal(ownClaim.Id, approvals.Claims[^1].Id);
        Assert.All(approvals.Claims, claim => Assert.Equal(local.Id, claim.EmployeeId));
    }

    [Fact]
    public async Task Leave_approval_calendar_reads_only_the_displayed_month_and_preserves_summary()
    {
        await using var db = fixture.NewContext();
        var company = Company();
        var previousCompany = Company();
        db.Companies.AddRange(company, previousCompany);
        await db.SaveChangesAsync();
        var employee = new Employee { CompanyId = company.Id, FullName = "Calendar test", IsActive = true };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        var userId = await fixture.AddUserAsync($"leave-calendar-{Guid.NewGuid():N}@example.invalid");
        var account = await db.Users.SingleAsync(row => row.Id == userId);
        account.EmployeeId = employee.Id;
        var today = DateTime.Today;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var submitted = monthStart.AddMonths(-3).AddHours(17);
        db.LeaveApplications.AddRange(
            new LeaveApplication
            {
                CompanyId = company.Id, UserId = userId.ToString(), EmployeeName = "Spanning",
                Status = "Approved", FromDate = monthStart.AddDays(-2), ToDate = monthStart.AddDays(1),
                SubmittedAt = submitted, ApprovedAt = submitted.AddDays(31).AddHours(12)
            },
            new LeaveApplication
            {
                CompanyId = company.Id, UserId = userId.ToString(), EmployeeName = "Past",
                Status = "Approved", FromDate = monthStart.AddMonths(-1), ToDate = monthStart.AddDays(-3)
            },
            new LeaveApplication
            {
                CompanyId = previousCompany.Id, UserId = userId.ToString(), EmployeeName = "Previous company",
                Status = "Approved", FromDate = monthStart, ToDate = monthStart.AddDays(1),
                SubmittedAt = submitted, ApprovedAt = submitted.AddDays(50)
            });
        await db.SaveChangesAsync();

        var http = Context();
        var years = new LeaveYearService(db);
        var page = new LeaveApprovalsModel(db, new LeaveBalanceService(db, years), new WorkingCalendarService(db),
            new CompanyScope(company.Id), new ApprovalFlowService(db, [],
                new HrmsAuditWriter(db, new HttpContextAccessor { HttpContext = http }), TestApprovalNotifier(db)), years)
        {
            PageContext = new PageContext { HttpContext = http },
        };
        await InitializePermissions(page);

        Assert.IsType<PageResult>(await page.OnGetAsync());
        Assert.Equal(new[] { monthStart, monthStart.AddDays(1) }, page.LeaveEntries.Select(row => row.Date));
        Assert.All(page.LeaveEntries, row => Assert.Equal("Spanning", row.EmployeeName));
        Assert.Equal(31.5m, page.Summary.AverageApprovalTime);
    }

    [Fact]
    public async Task WorkingDayCountHonoursBranchOverrides()
    {
        await using var db = fixture.NewContext();
        var company = Company(); db.Companies.Add(company); await db.SaveChangesAsync();
        db.CompanyWorkingDays.Add(new CompanyWorkingDay { CompanyId = company.Id, BranchId = 123, DayOfWeek = DayOfWeek.Monday, IsWorkingDay = false, WorkingHours = 0 });
        await db.SaveChangesAsync();
        var service = new WorkingCalendarService(db);
        var monday = new DateTime(2026, 10, 19);
        Assert.Equal(1, await service.CountWorkingDaysAsync(company.Id, monday, monday));
        Assert.Equal(0, await service.CountWorkingDaysAsync(company.Id, monday, monday, branchId: 123));
    }

    [Theory]
    [InlineData("HR_MANAGER")]
    [InlineData("SUPER_ADMIN")]
    [InlineData("SYSTEM_DEVELOPER")]
    public async Task DatabaseViewOnlyRightsCannotBeBypassedByRoleNames(string role)
    {
        await using var db = fixture.NewContext();
        var company = Company(); db.Companies.Add(company); await db.SaveChangesAsync();
        var http = Context(role);
        var navigation = new MergeNavigation(Grant("company-calendar"), Grant("claims-approval"),
            Grant("payroll-carry-over"), Grant("employee-epf"));
        var calendar = CalendarModel(db, company.Id, http, navigation);
        await InitializePermissions(calendar);
        Assert.False(calendar.CanChangeShifts);
        Assert.IsType<ForbidResult>(await calendar.OnPostAddAsync(company.Id, 2026, 10));
        var scope = new CompanyScope(company.Id);
        var claims = new ClaimsApprovalModel(db, scope, new TestEnvironment(), navigation: navigation)
        { PageContext = new PageContext { HttpContext = http } };
        await InitializePermissions(claims);
        Assert.IsType<ForbidResult>(await claims.OnPostApproveAsync(1, "denied"));
        var carry = new CarryOverModel(db, scope, navigation)
        { PageContext = new PageContext { HttpContext = http } };
        await InitializePermissions(carry);
        Assert.IsType<ForbidResult>(await carry.OnPostCancelAsync(1));
        var epf = new EmployeeEpfModel(db, scope, navigation)
        { PageContext = new PageContext { HttpContext = http } };
        await InitializePermissions(epf);
        Assert.True(epf.CanView);
        Assert.False(epf.CanEdit);
        Assert.IsType<ForbidResult>(await epf.OnPostSaveAsync(1, false, true, true,
            .11m, .13m, DateTime.Today, null, null));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task CustomRoleUsesItsDatabaseGrant(bool view, bool edit, bool expected)
    {
        var navigation = new MergeNavigation(view ? [Grant("claims-approval") with { CanEdit = edit }] : []);
        Assert.Equal(expected, await PayrollPageAccess.HasAsync(navigation, Context("CUSTOM_ROLE").User,
            "claims-approval", a => a.CanEdit, default, "HR_MANAGER"));
    }

    [Fact]
    public async Task AnonymousRoleClaimAndMissingModuleCannotGrantPayrollActions()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "HR_MANAGER")]));
        Assert.False(await PayrollPageAccess.HasAsync(null, anonymous, "claims-approval", a => a.CanEdit,
            default, "HR_MANAGER"));
        Assert.False(await PayrollPageAccess.HasAsync(new MergeNavigation(), Context().User,
            "claims-approval", a => a.CanEdit, default, "HR_MANAGER"));
    }

    [Fact]
    public async Task EmployeeEpfSaveIsCompanyScopedAndVisibleInPayrollAudit()
    {
        await using var db = fixture.NewContext();
        var company = Company(); var other = Company();
        db.Companies.AddRange(company, other); await db.SaveChangesAsync();
        var local = new Employee { CompanyId = company.Id, FullName = "EPF local", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        var foreign = new Employee { CompanyId = other.Id, FullName = "EPF other", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Employees.AddRange(local, foreign); await db.SaveChangesAsync();
        var uid = await fixture.AddUserAsync($"epf-{Guid.NewGuid():N}@example.invalid");
        var http = Context("CUSTOM_ROLE");
        ((ClaimsIdentity)http.User.Identity!).AddClaims([
            new Claim(ClaimTypes.NameIdentifier, uid.ToString()),
            new Claim("company_id", company.Id.ToString())]);
        var model = new EmployeeEpfModel(db, new CompanyScope(company.Id),
            new MergeNavigation(Grant("employee-epf") with { CanEdit = true }),
            new HrmsAuditWriter(db, new HttpContextAccessor { HttpContext = http }))
        { PageContext = new PageContext { HttpContext = http }, TempData = new TempDataDictionary(http, new EmptyTempData()) };
        await InitializePermissions(model);
        Assert.True(model.CanEdit);
        Assert.IsType<NotFoundResult>(await model.OnPostSaveAsync(foreign.Id, false, true, true,
            .11m, .13m, DateTime.Today, null, null));
        Assert.IsType<RedirectToPageResult>(await model.OnPostSaveAsync(local.Id, false, true, true,
            .11m, .13m, DateTime.Today, null, "Private remarks must not appear in audit"));
        var setting = await db.EmployeeEpfSettings.SingleAsync(x => x.EmployeeId == local.Id);
        Assert.Equal(.11m, setting.EmployeeRateOverride);
        Assert.False(await db.EmployeeEpfSettings.AnyAsync(x => x.EmployeeId == foreign.Id));
        var log = await db.AuditLogs.SingleAsync(x => x.EntityType == "EmployeeEpfSetting" && x.EntityId == setting.Id);
        Assert.Equal(uid, log.UserId);
        Assert.Equal(company.Id, log.CompanyId);
        Assert.Contains("EmployeeEpfSetting", AuditTrailCatalog.Find("payroll-audit")!.EntityTypes);
        var rendered = AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, "Tester", true);
        Assert.Contains(rendered.Changes, x => x.Field == "Employee rate");
        Assert.DoesNotContain("Private remarks", log.MetadataJson);
        Assert.Empty(AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, "Tester", false).Changes);
    }

    private static Task InitializePermissions(PageModel page)
    {
        page.PageContext.RouteData ??= new Microsoft.AspNetCore.Routing.RouteData();
        page.PageContext.ActionDescriptor ??= new CompiledPageActionDescriptor();
        var executing = new PageHandlerExecutingContext(page.PageContext, [], null,
            new Dictionary<string, object?>(), page);
        return page.OnPageHandlerExecutionAsync(executing,
            () => Task.FromResult(new PageHandlerExecutedContext(page.PageContext, [], null, page)));
    }

    private static ModuleAccess Grant(string slug) => new(1, "MERGE_TEST", "Merge test", slug,
        "Test", false, false, false, false, false, false);

    private sealed class MergeNavigation(params ModuleAccess[] grants) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? roleCode) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) => Task.FromResult<RoleDashboardDefinition?>(null);
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? moduleSlug, CancellationToken cancellationToken = default) =>
            Task.FromResult(grants.SingleOrDefault(x => x.RouteSlug == moduleSlug));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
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
