using System.Data.Common;
using System.Net;
using HrmsLogin.Data;
using System.Security.Claims;
using System.Text.Encodings.Web;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class EmployeeDirectoryOrganizationTests
{
    // Fictional identities are accepted only by this isolated loopback test host, never HRMS.
    private sealed record DirectoryIdentity(long Company,long Employee);
    private sealed class DirectoryAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder,DirectoryIdentity identity)
        :AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims=new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"987654"),new Claim(ClaimTypes.Role,"HR_MANAGER"),new Claim(ClaimTypes.Email,"directory.qa@example.invalid"),new Claim(CompanyClaims.CompanyId,identity.Company.ToString()),new Claim(CompanyClaims.CompanyName,"Fictional directory preview"),new Claim(CompanyClaims.CompanyCode,"QA"),new Claim("employee_id",identity.Employee.ToString())},Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(claims),Scheme.Name)));
        }
    }
    private sealed class DirectoryTheme:ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct=default)=>Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct=default)=>Task.FromResult(new SystemThemeState("blue",SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme,string? color,long? user,CancellationToken ct=default)=>throw new NotSupportedException();
    }

    private sealed class DirectoryQueryCounter : DbCommandInterceptor
    {
        private int readers;
        public int Readers => Volatile.Read(ref readers);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref readers);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [Fact]
    public Task Real_Razor_directory_HTTP_renders_filters_and_keeps_company_and_export_authorization() =>
        RunDirectoryHttpAsync(reportingOnly: false);

    [Fact]
    public Task Reporting_HTTP_saves_with_optional_warning_omitted_and_returns_field_errors() =>
        RunDirectoryHttpAsync(reportingOnly: true);

    private async Task RunDirectoryHttpAsync(bool reportingOnly)
    {
        await using var db=fixture.NewContext();var s=await Seed(db);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE OR ALTER VIEW dbo.hrms_employee_integrity_issues AS
            SELECT id AS employee_id, company_id, CAST(N'' AS nvarchar(50)) AS issue_code, CAST(N'' AS nvarchar(400)) AS issue
            FROM dbo.employees WHERE 1 = 0
            """);
        var changeType = await db.ReferenceTypes.SingleOrDefaultAsync(type => type.TypeCode == "EMPLOYEE_CHANGE_TYPE");
        if (changeType is null)
        {
            changeType = new HrmsLogin.Models.ReferenceType { TypeCode = "EMPLOYEE_CHANGE_TYPE", Name = "Employee change type", IsActive = true };
            db.Add(changeType);
            await db.SaveChangesAsync();
        }
        if (!await db.ReferenceValues.AnyAsync(value => value.ReferenceTypeId == changeType.Id && value.ValueCode == "EMPLOYMENT_UPDATE"))
        {
            db.Add(new HrmsLogin.Models.ReferenceValue
            {
                ReferenceTypeId = changeType.Id, ValueCode = "EMPLOYMENT_UPDATE", ValueName = "Employment update",
                IsActive = true, CreatedAt = DateTimeOffset.UtcNow
            });
        }
        var employmentType = await db.ReferenceTypes.SingleOrDefaultAsync(type => type.TypeCode == "EMPLOYMENT_TYPE");
        if (employmentType is null)
        {
            employmentType = new HrmsLogin.Models.ReferenceType { TypeCode = "EMPLOYMENT_TYPE", Name = "Employment type", IsActive = true };
            db.Add(employmentType);
            await db.SaveChangesAsync();
        }
        var fullTime = await db.ReferenceValues.SingleOrDefaultAsync(value => value.ReferenceTypeId == employmentType.Id && value.ValueCode == "FULL_TIME");
        if (fullTime is null)
        {
            fullTime = new HrmsLogin.Models.ReferenceValue
            {
                ReferenceTypeId = employmentType.Id, ValueCode = "FULL_TIME", ValueName = "Full time",
                IsActive = true, CreatedAt = DateTimeOffset.UtcNow
            };
            db.Add(fullTime);
            await db.SaveChangesAsync();
        }
        s.Current.EmploymentTypeId = fullTime.Id;
        s.Probation.EmploymentTypeId = fullTime.Id;
        s.Current.ConfirmationDate = s.Current.DateOfJoining.AddMonths(1);
        var historyStart = s.Current.DateOfJoining;
        var previousPosition = new HrmsLogin.Models.Position
        {
            CompanyId = s.Company.Id, DepartmentId = s.Current.DepartmentId,
            PositionCode = "QA-" + s.Company.Id, PositionTitle = "Operations coordinator",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(previousPosition);
        await db.SaveChangesAsync();

        void AddHistory(HrmsLogin.Models.Employee employee, long positionId, DateOnly from, DateOnly? to = null)
        {
            db.Add(new HrmsLogin.Models.EmployeeAssignmentHistory
            {
                EmployeeId = employee.Id, CompanyId = s.Company.Id, BranchId = employee.BranchId,
                DepartmentId = employee.DepartmentId, PositionId = positionId, JobGradeId = employee.JobGradeId,
                EffectiveFrom = from, EffectiveTo = to, CreatedAt = DateTimeOffset.UtcNow
            });
        }
        AddHistory(s.Probation, s.Probation.PositionId, s.Probation.DateOfJoining);
        AddHistory(s.Current, s.Current.PositionId, historyStart.AddDays(40));
        AddHistory(s.Current, previousPosition.Id, historyStart.AddDays(30), historyStart.AddDays(39));
        AddHistory(s.Current, previousPosition.Id, historyStart.AddDays(30), historyStart.AddDays(39));
        AddHistory(s.Current, s.Current.PositionId, historyStart.AddDays(20), historyStart.AddDays(29));
        AddHistory(s.Current, previousPosition.Id, historyStart.AddDays(15), historyStart.AddDays(19));
        AddHistory(s.Current, s.Current.PositionId, historyStart.AddDays(10), historyStart.AddDays(14));
        AddHistory(s.Current, previousPosition.Id, historyStart, historyStart.AddDays(9));
        await db.SaveChangesAsync();
        var dashboardToday = DateOnly.FromDateTime(DateTime.Today);
        var dashboardDay = dashboardToday.ToDateTime(TimeOnly.MinValue);
        var currentLogin = await db.Users.SingleAsync(u => u.EmployeeId == s.Probation.Id && u.IsActive && u.DeletedAt == null);
        var fromLabel = dashboardToday.Year;
        db.Add(new HrmsLogin.Models.LeaveType { CompanyId = s.Company.Id, Name = "Annual Leave", IsActive = true, IsPaid = true, CarryForwardAllowed = true });
        var dashboardPayroll = new HrmsLogin.Models.PayrollRun
        {
            CompanyId = s.Company.Id, PayPeriod = dashboardDay.ToString("yyyy-MM"), PayDate = dashboardDay,
            Status = "Paid", TotalNetPayout = 24800m, EmployeeCount = 4
        };
        db.Add(dashboardPayroll);
        s.Notice.SuperiorId = s.Current.Id;
        await db.SaveChangesAsync();
        var annual = await db.LeaveTypes.SingleAsync(t => t.CompanyId == s.Company.Id && t.Name == "Annual Leave");
        db.Add(new HrmsLogin.Models.LeaveBalance { EmployeeID = s.Current.Id, LeaveTypeID = annual.LeaveTypeID, Year = fromLabel, TotalDays = 18m, UsedDays = 4m });
        db.Add(new HrmsLogin.Models.Payslip { EmployeeID = s.Current.Id, PayrollRunID = dashboardPayroll.PayrollRunID, NetPay = 3900m });
        db.Add(new HrmsLogin.Models.PublicHoliday { CompanyId = s.Company.Id, Name = "Company public holiday", Date = dashboardDay.AddDays(4) });
        db.Add(new HrmsLogin.Models.ClaimApplication { EmployeeId = s.Current.Id, UserId = 987654, ClaimType = "Travel claim", ClaimDate = dashboardDay.AddDays(-2), Amount = 35m });
        db.Add(new HrmsLogin.Models.ApprovalFlowRequest
        {
            CompanyId = s.Company.Id, ApplicantUserId = currentLogin.Id, ApplicantEmployeeId = s.Probation.Id,
            ProcessCode = HrmsLogin.Models.ApprovalProcess.Claim, EntityId = 71001,
            Summary = "Travel claim", SubmittedAt = dashboardDay.AddDays(-2),
            Steps = [new() { LevelOrder = 1, Status = "Pending", AssignedUserId = 987654, AssignedLabel = "Dashboard reviewer" }]
        });
        await db.SaveChangesAsync();

        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null&&!File.Exists(Path.Combine(root.FullName,"HRMS.Login.csproj")))root=root.Parent;
        Assert.NotNull(root);Environment.SetEnvironmentVariable("DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE","false");
        var hold=int.TryParse(Environment.GetEnvironmentVariable("HRMS_DIRECTORY_BROWSER_HOLD_SECONDS"),out var seconds)?Math.Clamp(seconds,0,300):0;
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(HrmsLogin.Pages.Dashboard.EmployeeListModel).Assembly.GetName().Name,ContentRootPath=root.FullName,WebRootPath=Path.Combine(root.FullName,"wwwroot"),EnvironmentName="Development"});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls(hold>0?"http://127.0.0.1:5198":"http://127.0.0.1:0");
        builder.Services.AddSingleton(new DirectoryIdentity(s.Company.Id,s.Current.Id));
        builder.Services.AddAuthentication("DirectoryTest").AddScheme<AuthenticationSchemeOptions,DirectoryAuthentication>("DirectoryTest",_=>{});builder.Services.AddAuthorization();builder.Services.AddHttpContextAccessor();
        builder.Services.AddTestLocalization();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(HrmsLogin.Pages.Dashboard.EmployeeListModel).Assembly);
        var queryCounter = new DirectoryQueryCounter();
        builder.Services.AddScoped(_ => new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseSqlServer(db.Database.GetConnectionString(), sql => sql.EnableRetryOnFailure(3))
            .AddInterceptors(queryCounter).Options));
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();builder.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();builder.Services.AddScoped<ICompanyContextService,CompanyContextService>();
        builder.Services.AddScoped<IHrmsAuditWriter,HrmsAuditWriter>();builder.Services.AddScoped<ISystemParameterService,SystemParameterService>();builder.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();builder.Services.AddSingleton<ISystemThemeService,DirectoryTheme>();
        builder.Services.AddSingleton<IRoleDashboardResolver, RoleDashboardResolver>();
        builder.Services.AddScoped<LeaveYearService>();
        builder.Services.AddScoped<WorkingCalendarService>();
        builder.Services.AddScoped(sp => new ApprovalFlowService(sp.GetRequiredService<HrmsDbContext>(),
            [], sp.GetRequiredService<IHrmsAuditWriter>(), null!));
        builder.Services.AddScoped<INavigationPermissionService>(sp =>
        {
            var request = sp.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>().HttpContext!.Request;
            return new Navigation(!request.Headers.ContainsKey("X-Directory-Deny"), true,
                includeDirectoryLinks: true, edit: true, lifecycle: request.Query["mode"] == "edit" || request.Headers.ContainsKey("X-Assignment-Edit"),
                dashboard: request.Path.Equals("/Dashboard/hr-manager", StringComparison.OrdinalIgnoreCase),
                dashboardSensitive: request.Headers.ContainsKey("X-Workspace-Sensitive"));
        });
        builder.Services.AddScoped<EmployeeLifecycleService>();builder.Services.AddScoped<AddEmployeeAccessService>();builder.Services.AddScoped<AccountAdministrationService>();
        builder.Services.AddSingleton(PersonalDataProtector.CreateForStandaloneVerifier(new EphemeralDataProtectionProvider(),new TestEnvironment()));
        builder.Services.AddScoped<ShiftAssignmentService>();
        await using var host=builder.Build();host.UseStaticFiles();host.UseRouting();host.UseAuthentication();host.UseAuthorization();host.MapRazorPages();await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        try{
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};
            if (reportingOnly)
            {
                await VerifyReportingSaveAsync(client, db, s);
                return;
            }
            const string path="/Dashboard/hr-manager/employee-directory/company";
            var start = System.Diagnostics.Stopwatch.StartNew();
            var response=await client.GetAsync(path);var html=await response.Content.ReadAsStringAsync();Assert.True(response.StatusCode==HttpStatusCode.OK,html);
            // The isolated test uses the real directory view and SQL with a synthetic permission provider.
            // Pin an upper bound so a later change cannot silently reintroduce the separate filter/count reads.
            var reads = queryCounter.Readers;
            Console.WriteLine($"Employee List (isolated): {reads} SQL reader commands, {start.ElapsedMilliseconds} ms");
            Assert.InRange(reads, 1, 12);
            var sidebar = html[html.IndexOf("id=\"hrms-sidebar-navigation\"", StringComparison.Ordinal)..];
            sidebar = sidebar[..sidebar.IndexOf("</nav>", StringComparison.Ordinal)];
            Assert.Contains("href=\"/Dashboard/hr-manager/employee-directory/company\"", sidebar);
            Assert.Contains("href=\"/Dashboard/hr-manager/employee-directory/team\"", sidebar);
            Assert.DoesNotContain("href=\"/Dashboard/hr-manager/module/employee-list\"", sidebar);
            Assert.Contains("Current employees",html);Assert.Contains(s.Current.FullName!,html);Assert.Contains(s.Notice.FullName!,html);Assert.DoesNotContain(s.Resigned.FullName!,html);Assert.DoesNotContain(s.Foreign.FullName!,html);
            var exportLink=System.Text.RegularExpressions.Regex.Match(html,@"<a\b(?=[^>]*\bdata-directory-pdf\b)[^>]*>").Value;
            Assert.NotEmpty(exportLink);Assert.Contains("data-smooth-navigation=\"off\"",exportLink);Assert.Contains("download",exportLink);
            Assert.Contains("Not enabled",html);Assert.Contains("Disabled",html);Assert.Contains("handler=ExportPdf",html);Assert.DoesNotContain("Export CSV",html);
            Assert.Contains("aria-current=\"page\"",html);Assert.Contains("name=\"DirectoryView\"",html);Assert.Contains("value=\"current\"",html);Assert.Contains("directory-filter-toggle",html);
            Assert.Contains("data-directory-filter-panel",html);
            var former=await client.GetStringAsync(path+"?DirectoryView=former&LoginAccess=with-account");
            Assert.Contains(s.Inactive.FullName!,former);Assert.DoesNotContain(s.Current.FullName!,former);Assert.Contains("LoginAccess=with-account",former);Assert.Contains("DirectoryView=former",former);
            var all=await client.GetStringAsync(path+"?DirectoryView=all");Assert.Contains(s.Current.FullName!,all);Assert.Contains(s.Resigned.FullName!,all);Assert.DoesNotContain(s.Foreign.FullName!,all);Assert.DoesNotContain(s.Deleted.FullName!,all);
            var advanced=await client.GetStringAsync(path+"?DirectoryView=current&ConfirmationDue=true");Assert.Contains("data-directory-filter-panel",advanced);Assert.Contains(s.Probation.FullName!,advanced);Assert.DoesNotContain(s.Current.FullName!,advanced);
            var paged = await client.GetStringAsync(path + "?PageSize=10");
            Assert.Contains("data-directory-page-choice", paged);
            Assert.Contains("name=\"PageSize\" value=\"10\"", paged);
            var previewUrl = path + "?mode=details&id=" + s.Current.Id;
            var preview = await client.GetStringAsync(previewUrl);
            Assert.Contains("data-directory-preview", preview);
            foreach (var (employee, tone) in new[] { (s.Current, "confirmed"), (s.Probation, "probation") })
            {
                var edit = await client.GetStringAsync(path + "?mode=edit&popup=1&id=" + employee.Id);
                Assert.Contains($"employee-edit-status {tone}", edit);
                Assert.Contains("employee-edit-form", edit);
                Assert.Contains("name=\"Input.FullName\"", edit);
                Assert.Contains("data-edit-date=\"PROBATION\"", edit);
                Assert.Contains("data-edit-date=\"CONFIRMED\"", edit);
                Assert.Contains("Change picture", edit);
                Assert.Contains("employee-edit-timeline", edit);
                Assert.Contains("employee-edit-assignment-header", edit);
                Assert.Contains("employee-edit-secondary-action", edit);
                Assert.Contains("assignment-form-heading", edit);
                Assert.Contains("Notice / Exit", edit);
                if (tone == "confirmed")
                {
                    Assert.Contains("Showing 1", edit);
                    Assert.Contains("Showing 5", edit);
                    Assert.Contains("Page 2 of 2", edit);
                    Assert.Contains("data-history-pagination", edit);
                    Assert.Contains("matching entries", edit);
                    var lists = System.Text.RegularExpressions.Regex.Matches(edit, """<ol class="employee-edit-timeline"[\s\S]*?</ol>""");
                    Assert.Equal(2, lists.Count);
                    Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(lists[0].Value, "<li").Count);
                    Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(lists[1].Value, "<li").Count);
                    Assert.Contains("is-current", lists[0].Value);
                    Assert.DoesNotContain("is-current", lists[1].Value);
                }
                else
                {
                    Assert.DoesNotContain("data-history-pagination", edit);
                }
                Assert.Contains($"data-directory-copy=\"{employee.EmployeeNo}\"", edit);
                Assert.Contains("Employee ID copied.", edit);
                Assert.Contains("/js/dashboard-toasts.js", edit);
                Assert.Contains("/js/employee-directory-copy.js", edit);
                if (hold > 0) Console.WriteLine($"{tone}: {employee.FullName}");
            }
            var pdf=await client.GetAsync(path+"?handler=ExportPdf&DirectoryView=former&LoginAccess=with-account");Assert.Equal(HttpStatusCode.OK,pdf.StatusCode);Assert.Equal("application/pdf",pdf.Content.Headers.ContentType!.MediaType);
            Assert.Equal("attachment",pdf.Content.Headers.ContentDisposition?.DispositionType);
            Assert.StartsWith("%PDF-",System.Text.Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync()));
            var teamPath="/Dashboard/hr-manager/employee-directory/team";
            var team=await client.GetStringAsync(teamPath);
            var teamExportLink=System.Text.RegularExpressions.Regex.Match(team,@"<a\b(?=[^>]*\bdata-directory-pdf\b)[^>]*>").Value;
            Assert.Contains("data-smooth-navigation=\"off\"",teamExportLink);Assert.Contains("download",teamExportLink);
            var teamPdf=await client.GetAsync(teamPath+"?handler=ExportPdf");
            Assert.Equal(HttpStatusCode.OK,teamPdf.StatusCode);Assert.Equal("application/pdf",teamPdf.Content.Headers.ContentType?.MediaType);
            Assert.Equal("attachment",teamPdf.Content.Headers.ContentDisposition?.DispositionType);
            Assert.StartsWith("%PDF-",System.Text.Encoding.ASCII.GetString(await teamPdf.Content.ReadAsByteArrayAsync()));
            Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(path+"?mode=details&id="+s.Foreign.Id)).StatusCode);
            using var denied=new HttpRequestMessage(HttpMethod.Get,path+"?handler=ExportPdf&DirectoryView=all");denied.Headers.Add("X-Directory-Deny","true");Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(denied)).StatusCode);
            const string reportingPath="/Dashboard/hr-manager/employee-directory/company/reporting-structure";
            var structure=await client.GetAsync(reportingPath);
            var structureHtml=await structure.Content.ReadAsStringAsync();
            Assert.True(structure.StatusCode==HttpStatusCode.OK,structureHtml);
            Assert.Contains("Reporting hierarchy",structureHtml);Assert.Contains(s.Current.FullName!,structureHtml);
            Assert.DoesNotContain(s.Foreign.FullName!,structureHtml);Assert.DoesNotContain(s.Deleted.FullName!,structureHtml);
            var listHtml=await client.GetStringAsync(reportingPath+"?View=list");Assert.Contains("Reporting list",listHtml);Assert.Contains("Reports to",listHtml);
            var emptyHtml=await client.GetStringAsync(reportingPath+"?Search=does-not-exist");Assert.Contains("No employees match your filters",emptyHtml);
            using var reportingDenied=new HttpRequestMessage(HttpMethod.Get,reportingPath);reportingDenied.Headers.Add("X-Directory-Deny","true");
            Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(reportingDenied)).StatusCode);
            const string dashboardPath = "/Dashboard/hr-manager";
            using var dashboardRequest = new HttpRequestMessage(HttpMethod.Get, dashboardPath);
            dashboardRequest.Headers.Add("X-Workspace-Sensitive", "yes");
            using var dashboardResponse = await client.SendAsync(dashboardRequest);
            var dashboardHtml = await dashboardResponse.Content.ReadAsStringAsync();
            Assert.True(dashboardResponse.IsSuccessStatusCode, dashboardHtml);
            foreach (var widget in new[] { "Annual leave available", "Reveal payslip amount", "My approval queue",
                "Team availability", "HR follow-ups", "Workforce movement", "Latest finalized payroll total" })
                Assert.Contains(widget, dashboardHtml);
            Assert.Contains("welcome-carousel", dashboardHtml);
            Assert.DoesNotContain("workspace-role-switch", dashboardHtml);
            Assert.True(dashboardHtml.IndexOf("My approval queue", StringComparison.Ordinal) <
                dashboardHtml.IndexOf("Annual leave available", StringComparison.Ordinal));

            var limitedDashboard = await client.GetStringAsync(dashboardPath + "?view=CEO");
            Assert.Contains("HR follow-ups", limitedDashboard);
            Assert.Contains("Annual leave available", limitedDashboard);
            Assert.DoesNotContain("Latest finalized payroll total", limitedDashboard);
            Assert.DoesNotContain("workspace-role-switch", limitedDashboard);

            if(hold>0){Console.WriteLine("Fictional employee-directory preview: "+host.Urls.Single()+path);await Task.Delay(TimeSpan.FromSeconds(hold));}
            var confirmedEditUrl = path + "?mode=edit&popup=1&id=" + s.Current.Id;
            var confirmedEdit = await client.GetStringAsync(confirmedEditUrl);
            var token = System.Text.RegularExpressions.Regex.Match(confirmedEdit, """name="__RequestVerificationToken" type="hidden" value="([^"]+)" """.TrimEnd()).Groups[1].Value;
            Assert.NotEmpty(token);
            using var editPayload = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token),
                ["Input.Id"] = s.Current.Id.ToString(),
                ["Input.RowVersion"] = Convert.ToBase64String(s.Current.RowVersion),
                ["Input.FullName"] = s.Current.FullName!,
                ["Input.PreferredName"] = "Fictional QA",
                ["Input.EmploymentTypeId"] = fullTime.Id.ToString(),
                ["Input.StatusId"] = s.Current.StatusId!.Value.ToString(),
                ["Input.ConfirmationDate"] = s.Current.ConfirmationDate!.Value.ToString("yyyy-MM-dd")
            });
            using var save = await client.PostAsync(confirmedEditUrl + "&handler=Save", editPayload);
            Assert.Equal(HttpStatusCode.OK, save.StatusCode);
            var savedName = await db.Employees.AsNoTracking().Where(employee => employee.Id == s.Current.Id)
                .Select(employee => employee.PreferredName).SingleAsync();
            var saveHtml = await save.Content.ReadAsStringAsync();
            var errors = System.Text.RegularExpressions.Regex.Match(saveHtml, """validation-summary-errors[^>]*>([\s\S]*?)</div>""").Groups[1].Value;
            Assert.True(savedName == "FICTIONAL QA", WebUtility.HtmlDecode(errors));

        }finally{await host.StopAsync();}
    }

    private static async Task VerifyReportingSaveAsync(HttpClient client, HrmsDbContext db, Scenario s)
    {
        const string reportingPath = "/Dashboard/hr-manager/employee-directory/company/reporting-structure";
        var position = await db.Positions.SingleAsync(p => p.Id == s.Notice.PositionId);
        position.JobGradeId = s.Notice.JobGradeId;
        var grade = await db.JobGrades.SingleAsync(g => g.Id == s.Notice.JobGradeId);
        grade.IsActive = true;
        db.Add(new HrmsLogin.Models.CompanyJobGrade { CompanyId = s.Company.Id, JobGradeId = s.Notice.JobGradeId, IsActive = true });
        var reasonType = await db.ReferenceTypes.SingleOrDefaultAsync(t => t.TypeCode == "EMPLOYEE_CHANGE_REASON");
        if (reasonType is null)
        {
            reasonType = new HrmsLogin.Models.ReferenceType { TypeCode = "EMPLOYEE_CHANGE_REASON", Name = "Assignment reason", IsActive = true };
            db.Add(reasonType);
        }
        var reason = new HrmsLogin.Models.ReferenceValue
        {
            ReferenceType = reasonType, CompanyId = s.Company.Id, IsActive = true, ValueCode = "REPORTING_TEST", ValueName = "Reporting test"
        };
        db.Add(reason);
        await db.SaveChangesAsync();

        client.DefaultRequestHeaders.Add("X-Assignment-Edit", "true");
        var chartUrl = reportingPath + "?popup=1";
        var chart = await client.GetStringAsync(chartUrl);
        var reportToken = System.Text.RegularExpressions.Regex.Match(chart, """name="__RequestVerificationToken" type="hidden" value="([^"]+)" """.TrimEnd()).Groups[1].Value;
        Assert.NotEmpty(reportToken);
        var rowVersion = System.Text.RegularExpressions.Regex.Match(chart,
            $"""data-person-id="{s.Notice.Id}"[^>]*data-assignment-version="([^"]+)" """.TrimEnd()).Groups[1].Value;
        Assert.NotEmpty(rowVersion);
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(reportToken),
            ["employeeId"] = s.Notice.Id.ToString(),
            ["supervisorId"] = s.Probation.Id.ToString(),
            ["rowVersion"] = WebUtility.HtmlDecode(rowVersion),
            ["effectiveDate"] = "invalid",
            ["reasonId"] = reason.Id.ToString()
        };
        async Task<HttpResponseMessage> SaveReportingLineAsync()
        {
            using var payload = new MultipartFormDataContent();
            foreach (var (name, value) in fields)
                payload.Add(new StringContent(value), name);
            return await client.PostAsync(chartUrl + "&handler=ChangeSupervisor", payload);
        }

        using var invalidDate = await SaveReportingLineAsync();
        Assert.Equal(HttpStatusCode.BadRequest, invalidDate.StatusCode);
        Assert.Contains("\"effectiveDate\"", await invalidDate.Content.ReadAsStringAsync());
        var today = System.Text.RegularExpressions.Regex.Match(chart, """name="effectiveDate"[^>]*value="([0-9-]+)" """.TrimEnd()).Groups[1].Value;
        Assert.NotEmpty(today);
        fields["effectiveDate"] = today;
        fields["supervisorId"] = s.Notice.Id.ToString();
        using var selfSupervisor = await SaveReportingLineAsync();
        var selfBody = await selfSupervisor.Content.ReadAsStringAsync();
        Assert.True(selfSupervisor.StatusCode == HttpStatusCode.BadRequest, selfBody);
        Assert.Contains("\"supervisorId\"", selfBody);
        fields["supervisorId"] = s.Probation.Id.ToString();
        using var supervisorSaved = await SaveReportingLineAsync();
        var savedBody = await supervisorSaved.Content.ReadAsStringAsync();
        Assert.True(supervisorSaved.IsSuccessStatusCode, savedBody);
        Assert.Contains("\"saved\":true", savedBody);
        var updated = await db.Employees.AsNoTracking().SingleAsync(employee => employee.Id == s.Notice.Id);
        Assert.Equal(s.Probation.Id, updated.SuperiorId);
        Assert.Equal(s.Notice.PositionId, updated.PositionId);
        Assert.Equal(s.Notice.BranchId, updated.BranchId);

        fields["rowVersion"] = Convert.ToBase64String(updated.RowVersion);
        fields["supervisorId"] = s.Current.Id.ToString();
        using var reversed = await SaveReportingLineAsync();
        Assert.True(reversed.IsSuccessStatusCode, await reversed.Content.ReadAsStringAsync());
        Assert.Equal(s.Current.Id, await db.Employees.AsNoTracking().Where(employee => employee.Id == s.Notice.Id)
            .Select(employee => employee.SuperiorId).SingleAsync());

        var requiredPosition = new HrmsLogin.Models.Position
        {
            CompanyId = s.Company.Id, DepartmentId = position.DepartmentId, JobGradeId = grade.Id,
            PositionCode = "FIN-MGR", PositionTitle = "Finance Manager"
        };
        db.Positions.Add(requiredPosition);
        await db.SaveChangesAsync();
        s.Probation.PositionId = requiredPosition.Id;
        position.ReportsToPositionId = requiredPosition.Id;
        await db.SaveChangesAsync();

        chartUrl += "&Search=" + Uri.EscapeDataString(s.Notice.EmployeeNo!);
        var flaggedChart = await client.GetStringAsync(chartUrl);
        Assert.Contains("Supervisor position mismatch.", flaggedChart);
        Assert.Contains("data-reporting-review-open", flaggedChart);
        Assert.Contains($"data-reporting-review-employee=\"{s.Notice.Id}\"", flaggedChart);
        Assert.Contains("Fix reporting line", flaggedChart);
        Assert.Contains("Required supervisor position</span> Finance Manager", flaggedChart);
        var filteredOut = await client.GetStringAsync(reportingPath + "?Search=does-not-exist");
        Assert.Contains($"data-reporting-review-employee=\"{s.Notice.Id}\"", filteredOut);
        Assert.Contains($"ReviewEmployeeId={s.Notice.Id}", filteredOut);
        var positionChart = await client.GetStringAsync(reportingPath + "?View=position");
        Assert.Contains("Review reporting line", positionChart);
        Assert.DoesNotContain("data-reporting-confirmation", positionChart);
        var eligible = System.Text.RegularExpressions.Regex.Match(flaggedChart,
            $"""data-person-id="{s.Notice.Id}"[^>]*data-eligible-supervisors="([^"]+)" """.TrimEnd()).Groups[1].Value;
        Assert.Equal(s.Probation.Id.ToString(), eligible);

        updated = await db.Employees.AsNoTracking().SingleAsync(employee => employee.Id == s.Notice.Id);
        fields["rowVersion"] = Convert.ToBase64String(updated.RowVersion);
        fields.Remove("supervisorId");
        using var missingSelection = await SaveReportingLineAsync();
        Assert.Equal(HttpStatusCode.BadRequest, missingSelection.StatusCode);
        fields["unassignConfirmed"] = "true";
        using var unassigned = await SaveReportingLineAsync();
        Assert.True(unassigned.IsSuccessStatusCode, await unassigned.Content.ReadAsStringAsync());
        updated = await db.Employees.AsNoTracking().SingleAsync(employee => employee.Id == s.Notice.Id);
        Assert.Null(updated.SuperiorId);
        var unassignedChart = await client.GetStringAsync(chartUrl);
        Assert.Matches($"""data-person-id="{s.Notice.Id}"[^>]*data-unassigned-leaf="true" """.TrimEnd(), unassignedChart);

        fields.Remove("unassignConfirmed");
        fields["rowVersion"] = Convert.ToBase64String(updated.RowVersion);
        fields["supervisorId"] = s.Current.Id.ToString();
        using var wrongPosition = await SaveReportingLineAsync();
        Assert.Equal(HttpStatusCode.BadRequest, wrongPosition.StatusCode);
        Assert.Contains("supervisorId", await wrongPosition.Content.ReadAsStringAsync());
        fields["supervisorId"] = s.Probation.Id.ToString();
        using var reassigned = await SaveReportingLineAsync();
        Assert.True(reassigned.IsSuccessStatusCode, await reassigned.Content.ReadAsStringAsync());
        Assert.Equal(s.Probation.Id, await db.Employees.AsNoTracking().Where(employee => employee.Id == s.Notice.Id)
            .Select(employee => employee.SuperiorId).SingleAsync());
        var correctedChart = await client.GetStringAsync(chartUrl);
        Assert.DoesNotContain($"data-reporting-review-employee=\"{s.Notice.Id}\"", correctedChart);
    }
}
