using System.Security.Claims;
using HrmsLogin.Models;
using HrmsLogin.Pages.Approval;
using HrmsLogin.Pages.Approvals;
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
using Microsoft.Extensions.DependencyInjection;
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
    public async Task LeaveApprovalSplitsWorkingDaysBetweenCompanyPeriodsBeforeUsingBalances()
    {
        await using var db = fixture.NewContext();
        var company = Company();
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var employee = new Employee
        {
            CompanyId = company.Id, EmployeeNo = "FISCAL-1", FullName = "Synthetic leave applicant",
            IsActive = true, DateOfJoining = new DateOnly(2024, 1, 1)
        };
        var type = new LeaveType { CompanyId = company.Id, Name = "Annual leave", DefaultDays = 12 };
        db.AddRange(employee, type);
        var firstDay = new DateTime(2026, 12, 4); // Friday
        var secondDay = firstDay.AddDays(3); // Monday
        db.Set<LeavePeriod>().AddRange(
            new LeavePeriod
            {
                CompanyId = company.Id, Label = 2025, StartDate = new DateTime(2025, 12, 7),
                EndDate = secondDay.AddDays(-1)
            },
            new LeavePeriod
            {
                CompanyId = company.Id, Label = 2027, StartDate = secondDay,
                EndDate = new DateTime(2027, 12, 6)
            });
        await db.SaveChangesAsync();

        var prior = new LeaveBalance { EmployeeID = employee.Id, LeaveTypeID = type.LeaveTypeID, Year = 2025, TotalDays = 12 };
        var current = new LeaveBalance { EmployeeID = employee.Id, LeaveTypeID = type.LeaveTypeID, Year = 2027, TotalDays = 1, UsedDays = 1 };
        var application = new LeaveApplication
        {
            CompanyId = company.Id, UserId = "1", ApproverUserId = "2", EmployeeName = employee.FullName,
            LeaveType = type.Name, FromDate = firstDay, ToDate = secondDay, Days = 4, Reason = "Test request"
        };
        db.AddRange(prior, current, application);
        await db.SaveChangesAsync();

        var calendar = new WorkingCalendarService(db);
        await calendar.EnsureDefaultScheduleAsync(company.Id);
        var outcome = new LeaveApprovalOutcomeHandler(db, calendar, new LeaveYearService(db), new CompanyScope(company.Id));
        var request = new ApprovalFlowRequest
        {
            CompanyId = company.Id, ApplicantEmployeeId = employee.Id, ApplicantUserId = 1, EntityId = application.Id
        };

        var error = await outcome.ApplyAsync(request, true, 2, null, default);
        Assert.NotNull(error);
        Assert.Contains("2027", error);
        Assert.Equal("Pending", application.Status);
        Assert.Equal(0m, prior.UsedDays);
        Assert.Equal(1m, current.UsedDays);

        current.TotalDays = 12;
        await db.SaveChangesAsync();
        Assert.Null(await outcome.ApplyAsync(request, true, 2, null, default));
        await db.SaveChangesAsync();

        await using var reloaded = fixture.NewContext();
        Assert.Equal(1m, (await reloaded.LeaveBalances.FindAsync(prior.BalanceID))!.UsedDays);
        Assert.Equal(2m, (await reloaded.LeaveBalances.FindAsync(current.BalanceID))!.UsedDays);
        var approved = (await reloaded.LeaveApplications.FindAsync(application.Id))!;
        Assert.Equal("Approved", approved.Status);
        Assert.Equal(2m, approved.Days);
    }

    [Fact]
    public async Task LeaveSubmissionRoutesToLocalApproverAndProtectsTheSupportingDocument()
    {
        await using var db = fixture.NewContext();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync(
            "EXEC sys.sp_set_session_context @key=N'ApproveMergedBranchSetup',@value=1; CREATE TABLE dbo.hrms_setup_versions(version_key varchar(150) PRIMARY KEY);");
        // Compatibility migration 179 also reads the legacy SQL-only entitlement tier table.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.LeaveEntitlementTiers (
                Id int IDENTITY PRIMARY KEY, LeaveTypeID int NOT NULL,
                MinYearsOfService decimal(9,2) NOT NULL, Days decimal(18,2) NOT NULL);
            """);
        foreach (var script in new[]
        {
            "Leave/143_LeaveAccrualTransactions.sql",
            "Leave/179_MergedLeaveAccountingCompatibility.sql",
            "Leave/181_LeaveCarryForwardElections.sql",
            "Leave/StoredProcedures/Leave/EntitledLeavesCalcRules.sql",
            "Leave/StoredProcedures/Leave/03_LeaveBalanceProcedures.sql"
        })
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database", script));
            foreach (var batch in System.Text.RegularExpressions.Regex.Split(sql, @"^\s*GO\s*$",
                         System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                if (!string.IsNullOrWhiteSpace(batch))
                    await db.Database.ExecuteSqlRawAsync(batch);
        }

        var company = Company();
        var other = Company();
        db.Companies.AddRange(company, other);
        await db.SaveChangesAsync();

        var position = new Position { CompanyId = company.Id, PositionCode = "LEAVE-TEST", PositionTitle = "Test position" };
        var applicant = new Employee { CompanyId = company.Id, EmployeeNo = "E1", FullName = "Applicant", Position = position, IsActive = true, DateOfJoining = new DateOnly(2024, 1, 1) };
        var localManager = new Employee { CompanyId = company.Id, EmployeeNo = "E2", FullName = "Local manager", IsActive = true };
        var otherManager = new Employee { CompanyId = other.Id, EmployeeNo = "E3", FullName = "Other manager", IsActive = true };
        var role = new Role { RoleCode = "HR_MANAGER", RoleName = "HR manager", IsActive = true };
        var type = new LeaveType { CompanyId = company.Id, Name = "Documented leave", DefaultDays = 12, RequiresAttachment = true, IsProrated = false };
        db.AddRange(applicant, localManager, otherManager, role, type);
        db.Set<LeavePeriod>().Add(new LeavePeriod
        {
            CompanyId = company.Id, Label = 2027, StartDate = new DateTime(2026, 7, 1), EndDate = new DateTime(2027, 6, 30)
        });
        await db.SaveChangesAsync();

        async Task<long> AddAccount(Employee employee, bool isApprover)
        {
            var id = await fixture.AddUserAsync($"leave-{Guid.NewGuid():N}@example.invalid");
            var account = await db.Users.SingleAsync(account => account.Id == id);
            account.EmployeeId = employee.Id;
            if (isApprover)
                db.UserRoles.Add(new UserRole { UserId = id, RoleId = role.Id, ValidFrom = new DateOnly(2024, 1, 1) });
            await db.SaveChangesAsync();
            return id;
        }

        var otherApprover = await AddAccount(otherManager, true);
        var approver = await AddAccount(localManager, true);
        var applicantId = await AddAccount(applicant, false);
        var http = Context("EMPLOYEE");
        ((ClaimsIdentity)http.User.Identity!).AddClaim(new Claim(ClaimTypes.NameIdentifier, applicantId.ToString()));
        var scope = new CompanyScope(company.Id);
        var years = new LeaveYearService(db);
        var balances = new LeaveBalanceService(db, years);
        var calendar = new WorkingCalendarService(db);
        var audit = new HrmsAuditWriter(db, new HttpContextAccessor { HttpContext = http });
        var outcome = new LeaveApprovalOutcomeHandler(db, calendar, years, scope);
        var approvals = new ApprovalFlowService(db, [outcome], audit, TestApprovalNotifier(db));
        var temp = Directory.CreateTempSubdirectory("hrms-leave-test-");
        try
        {
            var environment = new TestEnvironment { ContentRootPath = temp.FullName };
            using var services = new ServiceCollection().AddSingleton<IWebHostEnvironment>(environment).BuildServiceProvider();
            http.RequestServices = services;
            var pdf = "%PDF-1.4 synthetic test document"u8.ToArray();
            using var attachment = new MemoryStream(pdf);
            var day = new DateTime(2026, 7, 6);
            var submit = new HrmsLogin.Pages.Leave.MyLeave.LeaveModel(
                db, calendar, balances, scope, approvals, new LeaveCarryElectionService(db, years, balances, audit), years)
            {
                PageContext = new PageContext { HttpContext = http },
                TempData = new TempDataDictionary(http, new EmptyTempData()),
                LeaveType = type.Name, FromDate = day, ToDate = day, Reason = "Synthetic test",
                Attachment = new FormFile(attachment, 0, pdf.Length, "Attachment", "test.pdf")
            };
            var submitted = await submit.OnPostAsync();
            Assert.True(submitted is RedirectToPageResult, string.Join(", ", submit.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
            var request = await db.LeaveApplications.SingleAsync(row => row.UserId == applicantId.ToString());
            Assert.Equal(approver.ToString(), request.ApproverUserId);
            Assert.Equal(company.Id, request.CompanyId);
            Assert.Null(await db.LeaveBalances.SingleOrDefaultAsync(b => b.EmployeeID == applicant.Id && b.Year == day.Year));

            LeaveApprovalsModel Review(long companyId, long userId, string roleName)
            {
                var reviewHttp = Context(roleName);
                ((ClaimsIdentity)reviewHttp.User.Identity!).AddClaim(new Claim(ClaimTypes.NameIdentifier, userId.ToString()));
                return new LeaveApprovalsModel(db, balances, calendar, new CompanyScope(companyId), approvals, years)
                {
                    PageContext = new PageContext { HttpContext = reviewHttp },
                    TempData = new TempDataDictionary(reviewHttp, new EmptyTempData())
                };
            }

            var foreign = Review(other.Id, otherApprover, "HR_MANAGER");
            Assert.IsType<NotFoundResult>(await foreign.OnGetAttachmentAsync(request.Id, environment));
            Assert.IsType<NotFoundResult>(await foreign.OnPostApproveAsync(request.Id));
            var employee = Review(company.Id, applicantId, "EMPLOYEE");
            Assert.IsType<ForbidResult>(await employee.OnGetAttachmentAsync(request.Id, environment));
            var reviewer = Review(company.Id, approver, "HR_MANAGER");
            var download = Assert.IsType<PhysicalFileResult>(await reviewer.OnGetAttachmentAsync(request.Id, environment));
            Assert.Equal(pdf, await File.ReadAllBytesAsync(download.FileName));
            Assert.Equal("application/pdf", download.ContentType);

            Assert.IsType<RedirectToPageResult>(await reviewer.OnPostApproveAsync(request.Id));
            Assert.False(reviewer.TempData.ContainsKey("Error"), reviewer.TempData["Error"]?.ToString());
            Assert.Equal("Approved", (await db.LeaveApplications.AsNoTracking().SingleAsync(a => a.Id == request.Id)).Status);
            Assert.Equal(1m, (await db.LeaveBalances.AsNoTracking()
                .SingleAsync(b => b.EmployeeID == applicant.Id && b.LeaveTypeID == type.LeaveTypeID && b.Year == 2027)).UsedDays);

            // Some installed readers omit schedule metadata. My Leave still needs to load the actual balance.
            await db.Database.ExecuteSqlRawAsync(
                """
                DECLARE @reader nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(N'dbo.usp_GetLeaveBalances'));
                SET @reader = N'ALTER ' + SUBSTRING(@reader, CHARINDEX(N'PROCEDURE dbo.usp_GetLeaveBalances', @reader), LEN(@reader));
                SET @reader = REPLACE(@reader, N'LT.AccrualSchedule,', N'');
                EXEC sys.sp_executesql @reader;
                """);
            await submit.OnGetAsync();
            Assert.Contains(submit.MyLeaveApplications, item => item.Id == request.Id && item.Status == "Approved");
            var balance = Assert.Single(await balances.GetBalancesAsync(applicant.Id, 2027),
                item => item.LeaveTypeId == type.LeaveTypeID);
            Assert.Equal(1m, balance.UsedDays);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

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
        Assert.IsType<PageResult>(await model.OnGetAsync(2026, 10, other.Id, "calendar"));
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
        var model = new HistoryModel(db, new TestEnvironment { EnvironmentName = environment }, new CompanyScope(company.Id))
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
        var company = Company(); db.Add(company); await db.SaveChangesAsync();
        var run = new PayrollRun { CompanyId = company.Id, PayPeriod = "DISPOSABLE-TEST", Status = "Paid" };
        db.PayrollRuns.Add(run);
        await db.SaveChangesAsync();
        var http = Context();
        var model = new HistoryModel(db, new TestEnvironment(), new CompanyScope(company.Id))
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
        var mine = new MyClaimsModel(db, scope, new ApprovalFlowService(db, [], new HrmsAuditWriter(db,new HttpContextAccessor{HttpContext=http}), TestApprovalNotifier(db))) { PageContext = new PageContext { HttpContext = http }, TempData = new TempDataDictionary(http, new EmptyTempData()) };
        await mine.OnGetAsync();
        Assert.Empty(mine.Claims);
        await mine.OnPostCancelAsync(foreignClaim.Id);
        Assert.Equal("Pending", foreignClaim.Status);
        Assert.IsType<ForbidResult>(await mine.OnPostSubmitAsync("Travel", DateTime.Today, 10, "Wrong company", null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Approved_leave_updates_calendar_and_payroll_only_for_the_current_company(bool paid)
    {
        await using var db = fixture.NewContext();
        var company = Company();
        var priorCompany = Company();
        db.AddRange(company, priorCompany);
        await db.SaveChangesAsync();
        var today = DateTime.Today;
        var start = new DateTime(today.Year, today.Month, 1);
        var end = start.AddMonths(1).AddDays(-1);
        var day = Enumerable.Range(0, 7).Select(offset => start.AddDays(offset)).First(d => d.DayOfWeek == DayOfWeek.Tuesday);
        var employee = new Employee { CompanyId = company.Id, EmployeeNo = "LEAVE-SMOKE", FullName = "Sample employee", DateOfJoining = new DateOnly(today.Year - 1, 1, 1), IsActive = true };
        var type = new LeaveType { CompanyId = company.Id, Name = paid ? "Test paid leave" : "Test unpaid leave", IsPaid = paid, IsActive = true };
        db.AddRange(employee, type);
        db.Add(new LeavePeriod { CompanyId = company.Id, Label = today.Year, StartDate = new DateTime(today.Year, 1, 1), EndDate = new DateTime(today.Year, 12, 31) });
        await db.SaveChangesAsync();
        var user = new UserAccount { EmployeeId = employee.Id, Email = $"leave-{Guid.NewGuid():N}@example.invalid", IsActive = true };
        var balance = new LeaveBalance { EmployeeID = employee.Id, LeaveTypeID = type.LeaveTypeID, Year = today.Year, TotalDays = 10 };
        db.AddRange(user, balance, new EmployeeSalaryHistory { EmployeeId = employee.Id, EffectiveFrom = employee.DateOfJoining, BasicSalary = 2600m });
        await db.SaveChangesAsync();
        var request = new LeaveApplication { CompanyId = company.Id, UserId = user.Id.ToString(), EmployeeName = employee.FullName, LeaveType = type.Name, FromDate = day, ToDate = day, Status = "Pending", Days = 1, Reason = "Test only" };
        db.Add(request);
        await db.SaveChangesAsync();
        var calendar = new WorkingCalendarService(db);
        var payroll = new PayrollCalculationService(db, calendar, new EpfScheduleService(db));
        var setup = new PayrollSetup { UnpaidLeaveBasis = "Fixed", UnpaidLeaveFixedDays = 26 };
        Task<PayrollBreakdown> Breakdown() => payroll.GetBreakdownAsync(employee.Id, start, end, setup);
        Task<List<DateTime>> Coverage() => LeaveCoverage.ReadAsync(db, calendar, company.Id, db.Employees.Where(e => e.Id == employee.Id), (date, _) => date, default);
        Assert.Empty(await Coverage());
        Assert.Equal(0m, (await Breakdown()).UnpaidLeaveDays);
        var outcome = new LeaveApprovalOutcomeHandler(db, calendar, new LeaveYearService(db), new CompanyScope(company.Id));
        Assert.Null(await outcome.ApplyAsync(new ApprovalFlowRequest { CompanyId = company.Id, ApplicantEmployeeId = employee.Id, ApplicantUserId = user.Id, EntityId = request.Id }, true, user.Id, null, default));
        await db.SaveChangesAsync();
        Assert.Equal(1m, balance.UsedDays);
        Assert.Equal(day, Assert.Single(await Coverage()));
        var applied = await Breakdown();
        Assert.Equal(paid ? 0m : 1m, applied.UnpaidLeaveDays);
        Assert.Equal(paid ? 0m : 100m, applied.UnpaidLeaveTotal);
        if (!paid)
        {
            // Seed a retained application from the employee's previous company.
            db.Add(new LeaveApplication { CompanyId = priorCompany.Id, UserId = user.Id.ToString(), EmployeeName = employee.FullName, LeaveType = type.Name, FromDate = day.AddDays(1), ToDate = day.AddDays(1), Status = "Approved", Days = 1, Reason = "Previous company" });
            await db.SaveChangesAsync();
            Assert.Equal(day, Assert.Single(await Coverage()));
            Assert.Equal(1m, (await Breakdown()).UnpaidLeaveDays);
        }

        var http = Context("EMPLOYEE");
        ((ClaimsIdentity)http.User.Identity!).AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        var scope = new CompanyScope(company.Id);
        var years = new LeaveYearService(db);
        var balances = new LeaveBalanceService(db, years);
        var audit = new HrmsAuditWriter(db, new HttpContextAccessor { HttpContext = http });
        var page = new HrmsLogin.Pages.Leave.MyLeave.LeaveModel(db, calendar, balances, scope,
            new ApprovalFlowService(db, [], audit, TestApprovalNotifier(db)),
            new LeaveCarryElectionService(db, years, balances, audit), years)
        {
            PageContext = new PageContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new EmptyTempData())
        };
        Assert.IsType<RedirectToPageResult>(await page.OnPostCancelAsync(request.Id, audit, default));
        Assert.Equal("Cancelled", (await db.LeaveApplications.AsNoTracking().SingleAsync(a => a.Id == request.Id)).Status);
        Assert.Equal(0m, (await db.LeaveBalances.AsNoTracking().SingleAsync(b => b.BalanceID == balance.BalanceID)).UsedDays);
        Assert.Empty(await Coverage());
        Assert.Equal(0m, (await Breakdown()).UnpaidLeaveTotal);
        Assert.IsType<RedirectToPageResult>(await page.OnPostCancelAsync(request.Id, audit, default));
        Assert.Equal(0m, (await db.LeaveBalances.AsNoTracking().SingleAsync(b => b.BalanceID == balance.BalanceID)).UsedDays);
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
        var sunday = Enumerable.Range(0, 7).Select(offset => monthStart.AddDays(offset)).First(d => d.DayOfWeek == DayOfWeek.Sunday);
        var holiday = sunday.AddDays(1);
        var lastDay = sunday.AddDays(2);
        db.PublicHolidays.Add(new PublicHoliday { CompanyId = company.Id, Date = holiday, Name = "Test public holiday" });
        db.LeaveApplications.AddRange(
            new LeaveApplication
            {
                CompanyId = company.Id, UserId = userId.ToString(), EmployeeName = "Spanning",
                Status = "Approved", FromDate = monthStart.AddDays(-2), ToDate = lastDay,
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
                Status = "Approved", FromDate = monthStart, ToDate = lastDay,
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
        var expected = Enumerable.Range(0, (lastDay - monthStart).Days + 1)
            .Select(offset => monthStart.AddDays(offset))
            .Where(day => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && day != holiday)
            .ToArray();
        Assert.Equal(expected, page.LeaveEntries.Select(row => row.Date));
        Assert.All(page.LeaveEntries, row => Assert.Equal("Spanning", row.EmployeeName));
        Assert.Equal(31.5m, page.Summary.AverageApprovalTime);

        ((ClaimsIdentity)http.User.Identity!).AddClaim(new Claim(ClaimTypes.NameIdentifier, userId.ToString()));
        var team = new HrmsLogin.Pages.Leave.TeamLeaveModel(db, new CompanyScope(company.Id), new WorkingCalendarService(db))
        {
            PageContext = new PageContext { HttpContext = http }
        };
        await team.OnGetAsync();
        Assert.Equal(expected, team.LeaveEntries.Select(row => row.Date));
        Assert.All(team.LeaveEntries, row => Assert.Equal("Spanning", row.EmployeeName));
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
        var navigation = new MergeNavigation(Grant("company-calendar"), Grant("leave-approval"),
            Grant("payroll-carry-over"), Grant("employee-epf"));
        var calendar = CalendarModel(db, company.Id, http, navigation);
        await InitializePermissions(calendar);
        Assert.False(calendar.CanChangeShifts);
        Assert.IsType<ForbidResult>(
            await calendar.OnPostSaveShiftsAsync(company.Id, 2026, 10, [], [], [], [], []));
        var scope = new CompanyScope(company.Id);
        using var services = new ServiceCollection().AddSingleton<INavigationPermissionService>(navigation).BuildServiceProvider();
        http.RequestServices = services;
        var years = new LeaveYearService(db);
        var leave = new LeaveApprovalsModel(db, new LeaveBalanceService(db, years), new WorkingCalendarService(db),
            scope, new ApprovalFlowService(db, [], new HrmsAuditWriter(db, new HttpContextAccessor()), TestApprovalNotifier(db)), years)
        { PageContext = new PageContext { HttpContext = http } };
        Assert.IsType<ForbidResult>(await leave.OnPostApproveAsync(1));
        Assert.IsType<ForbidResult>(await leave.OnPostRejectAsync(1, "denied"));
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
