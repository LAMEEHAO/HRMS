using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class AssetExitClearanceTests
{
    private sealed record ClearanceIdentity(ClaimsPrincipal Admin,ClaimsPrincipal Denied);
    private sealed class ClearanceAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder,ClearanceIdentity identity)
        :AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()=>Task.FromResult(Request.Headers.ContainsKey("X-Anonymous")?AuthenticateResult.NoResult():
            AuthenticateResult.Success(new AuthenticationTicket(Request.Headers.ContainsKey("X-Denied")?identity.Denied:identity.Admin,Scheme.Name)));
    }
    private sealed class ClearanceTheme:ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct=default)=>Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct=default)=>Task.FromResult(new SystemThemeState("blue",SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme,string? color,long? user,CancellationToken ct=default)=>throw new NotSupportedException();
    }
    [Fact]
    public async Task Real_Razor_sidebar_list_detail_and_CSRF_protected_POST_enforce_permissions()
    {
        var s=await SetupAsync();await using var db=s.Db;var denied=await ModuleAuditTestSetup.CreateAsync(db,s.Company);
        var actorEmployee=await db.Users.Where(u=>u.Id==s.Admin.UserId).Select(u=>u.EmployeeId).SingleAsync();
        ((ClaimsIdentity)s.Admin.User.Identity!).AddClaim(new Claim("employee_id",actorEmployee!.Value.ToString()));
        var parent=await db.Modules.SingleAsync(m=>m.ModuleCode=="ASSET_MANAGEMENT");
        foreach(var section in AssetService.Sections)
            if(!await db.Modules.AnyAsync(m=>m.RouteSlug==section.Key))
                db.Add(new Module{ModuleCode=section.Key.Replace('-','_').ToUpperInvariant(),ModuleName=section.Value,RouteSlug=section.Key,
                    ParentModuleId=parent.Id,ModuleType="PAGE",WorkspaceScope="COMPANY",
                    DataScope=section.Key=="my-assets"?"SELF":section.Key=="team-assets"?"TEAM":"COMPANY",
                    SupportsCreate=true,SupportsEdit=true,SupportsDelete=true,IsActive=true});
        await db.SaveChangesAsync();
        var registerCategory=await db.Set<AssetCategory>().SingleAsync(c=>c.CompanyId==s.Company);
        var serviceAsset=new CompanyAsset{CompanyId=s.Company,CategoryId=registerCategory.Id,Code="SERVICE-REGISTER",Name="Service register printer",Status="UNDER_MAINTENANCE",CreatedBy=s.Admin.UserId,CreatedAt=DateTimeOffset.UtcNow};
        var availableAsset=new CompanyAsset{CompanyId=s.Company,CategoryId=registerCategory.Id,Code="AVAILABLE-DETAIL",Name="Unassigned fixture equipment",Status="AVAILABLE",CreatedBy=s.Admin.UserId,CreatedAt=DateTimeOffset.UtcNow};
        var returnedAsset=new CompanyAsset{CompanyId=s.Company,CategoryId=registerCategory.Id,Code="RETURNED-FIXTURE",Name="Returned fixture monitor",Status="AVAILABLE",CreatedBy=s.Admin.UserId,CreatedAt=DateTimeOffset.UtcNow};
        var foreignCompany=ModuleAuditTestSetup.Company();db.Add(foreignCompany);await db.SaveChangesAsync();
        var foreignAsset=new CompanyAsset{CompanyId=foreignCompany.Id,CategoryId=registerCategory.Id,Code="FOREIGN-REGISTER",Name="FOREIGN_REGISTER_NEVER_SHOW",Status="UNDER_MAINTENANCE",CreatedBy=s.Admin.UserId,CreatedAt=DateTimeOffset.UtcNow};
        db.AddRange(serviceAsset,foreignAsset,availableAsset,returnedAsset);await db.SaveChangesAsync();
        var registerToday=DateOnly.FromDateTime(DateTime.UtcNow);
        db.AddRange(
            new AssetMaintenance{AssetId=serviceAsset.Id,Description="Scheduled register repair",ReportedDate=registerToday.AddDays(-5),ServiceDate=registerToday.AddDays(-1),Status="SCHEDULED",Provider="Register provider",Cost=99.95m,CreatedBy=s.Admin.UserId},
            new AssetMaintenance{AssetId=serviceAsset.Id,Description="Completed register repair",ReportedDate=registerToday.AddDays(-10),CompletionDate=registerToday.AddDays(-5),Status="COMPLETED",CreatedBy=s.Admin.UserId},
            new AssetMaintenance{AssetId=foreignAsset.Id,Description="FOREIGN_JOB_NEVER_SHOW",ReportedDate=registerToday,Status="SCHEDULED",CreatedBy=s.Admin.UserId},
            new AssetAssignment{AssetId=s.Asset,EmployeeId=s.Employee,AssignedDate=registerToday.AddDays(-30),ReturnDate=registerToday.AddDays(-20),IssueCondition="Historic issue",AssignedBy=s.Admin.UserId},
            new AssetAssignment{AssetId=returnedAsset.Id,EmployeeId=s.Employee,AssignedDate=registerToday.AddDays(-12),ReturnDate=registerToday.AddDays(-6),IssueCondition="Returned fixture asset",AssignedBy=s.Admin.UserId});
        (await db.Set<AssetAssignment>().SingleAsync(x=>x.Id==s.Assignment)).ExpectedReturnDate=registerToday.AddDays(-1);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID(N'dbo.seq_asset_codes', N'SO') IS NULL
                EXEC(N'CREATE SEQUENCE dbo.seq_asset_codes AS bigint START WITH 1 INCREMENT BY 1');
            """);
        var root=ModuleAuditNavigationMigrationTests.Root();
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(AssetExitClearanceModel).Assembly.GetName().Name,ContentRootPath=root,WebRootPath=Path.Combine(root,"wwwroot"),EnvironmentName="Development"});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new ClearanceIdentity(s.Admin.User,denied.User));
        builder.Services.AddAuthentication("ClearanceFixture").AddScheme<AuthenticationSchemeOptions,ClearanceAuthentication>("ClearanceFixture",_=>{});builder.Services.AddAuthorization();
        builder.Services.AddHttpContextAccessor();builder.Services.AddTestLocalization();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(AssetExitClearanceModel).Assembly);
        builder.Services.AddScoped(_=>fixture.NewContext());builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();builder.Services.AddSingleton<IRoleDashboardResolver,RoleDashboardResolver>();builder.Services.AddSingleton<ISystemThemeService,ClearanceTheme>();
        builder.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();builder.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();builder.Services.AddScoped<ICompanyContextService,CompanyContextService>();
        builder.Services.AddScoped<ISystemParameterService,SystemParameterService>();builder.Services.AddScoped<IHrmsAuditWriter,HrmsAuditWriter>();builder.Services.AddScoped<AssetExitClearanceService>();
        builder.Services.AddScoped<AssetService>();builder.Services.AddScoped<AuditTrailReadService>();
        builder.Services.AddScoped<INavigationPermissionService>(sp=>ModuleAuditTestSetup.Services(sp.GetRequiredService<HrmsLogin.Data.HrmsDbContext>(),s.Admin.UserId,s.Admin.RoleId,
            s.Admin.User.FindFirstValue(ClaimTypes.Role)!,s.Company,sp.GetRequiredService<IHttpContextAccessor>()).Navigation);
        await using var host=builder.Build();host.UseStaticFiles();host.UseRouting();host.UseAuthentication();host.UseAuthorization();host.UseMiddleware<DatabaseNavigationAccessMiddleware>();host.MapRazorPages();
        await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};
            var role=(await s.Admin.Navigation.GetDefinitionAsync(s.Admin.User))!.Slug;
            // Every inventory menu shares Assets.cshtml. Losing its stylesheet breaks all seven pages.
            foreach(var section in AssetService.Sections)
            {
                var assetPath=$"/Dashboard/{role}/asset-management/{section.Key}";
                var response=await client.GetAsync(assetPath);var assetHtml=await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode==HttpStatusCode.OK,$"{section.Key}: {response.StatusCode} -> {response.Headers.Location}\n{assetHtml}");
                Assert.Matches("href=\"/css/assets\\.css\\?v=[^\"]+\"",assetHtml);
                Assert.Contains("company-page setup-page asset-page",assetHtml);
                Assert.Contains(section.Value,WebUtility.HtmlDecode(assetHtml));
                using var deniedRequest=new HttpRequestMessage(HttpMethod.Get,assetPath);
                deniedRequest.Headers.Add("X-Denied","true");
                Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(deniedRequest)).StatusCode);
            }
            foreach(var editorPath in new[]{$"assets?mode=edit&id={s.Asset}","asset-setup?mode=category"})
            {
                var editor=await client.GetStringAsync($"/Dashboard/{role}/asset-management/{editorPath}");
                Assert.Contains("/css/assets.css?v=",editor);Assert.Contains("company-form-grid",editor);
                Assert.Contains("__RequestVerificationToken",editor);
            }
            var registers=$"/Dashboard/{role}/asset-management/";
            var legacyCreate = await client.GetAsync(registers + "assets?mode=create");
            Assert.Equal(HttpStatusCode.Redirect, legacyCreate.StatusCode);
            Assert.Equal(registers + "assets", legacyCreate.Headers.Location?.OriginalString);
            var redirectedRegister = await client.GetStringAsync(legacyCreate.Headers.Location);
            Assert.DoesNotContain("data-asset-create-auto-open", redirectedRegister);
            Assert.DoesNotContain("data-asset-create-form", redirectedRegister);
            var emptyRegister = await client.GetStringAsync(registers + "assets?Search=NO_MATCH_ADD_ASSET");
            var emptyState = emptyRegister[emptyRegister.IndexOf("No assets match your filters", StringComparison.Ordinal)..];
            Assert.Contains("data-asset-new", emptyState);
            Assert.Contains("data-asset-create-open", emptyState);
            var createPath = registers + "assets?mode=create&AssetModal=true";
            var createForm = await client.GetStringAsync(createPath);
            Assert.Contains("data-asset-create-form", createForm);
            Assert.DoesNotContain("data-dashboard-shell", createForm);
            var createToken = WebUtility.HtmlDecode(Regex.Match(createForm,
                "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);
            Assert.NotEmpty(createToken);
            using (var forbidden = new HttpRequestMessage(HttpMethod.Get, createPath))
            {
                forbidden.Headers.Add("X-Denied", "true");
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(forbidden)).StatusCode);
            }
            var createValues = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = createToken,
                ["Input.Name"] = "Modal test laptop",
                ["Input.CategoryId"] = long.MaxValue.ToString()
            };
            var invalidCreate = await client.PostAsync(createPath, new FormUrlEncodedContent(createValues));
            Assert.Equal(HttpStatusCode.OK, invalidCreate.StatusCode);
            var invalidForm = await invalidCreate.Content.ReadAsStringAsync();
            Assert.Contains("data-asset-create-form", invalidForm);
            Assert.Contains("validation-summary-errors", invalidForm);
            Assert.Contains("Modal test laptop", invalidForm);

            createValues["Input.CategoryId"] = registerCategory.Id.ToString();
            var savedCreate = await client.PostAsync(createPath, new FormUrlEncodedContent(createValues));
            Assert.Equal(HttpStatusCode.OK, savedCreate.StatusCode);
            using var createdJson = System.Text.Json.JsonDocument.Parse(await savedCreate.Content.ReadAsStringAsync());
            var assetUrl = createdJson.RootElement.GetProperty("url").GetString();
            Assert.Contains("mode=view", assetUrl);
            Assert.Contains("Modal test laptop", await client.GetStringAsync(assetUrl));
            foreach(var assetId in new[]{s.Asset,serviceAsset.Id,availableAsset.Id})
            {
                var details=await client.GetStringAsync(registers+$"assets?mode=view&id={assetId}");
                var panel=Regex.Match(details,"<section class=\"content-card asset-panel asset-details\">([\\s\\S]*?)</section>").Groups[1].Value;
                Assert.NotEmpty(panel);
                Assert.Contains(">Edit asset</a>",panel);Assert.Contains(">Back to list</a>",panel);
                Assert.Equal(2,Regex.Matches(panel,"<a\\s").Count);
                Assert.DoesNotContain("Change condition / retire",panel);Assert.DoesNotContain("Remove asset",panel);
                Assert.DoesNotContain("mode=assign",panel);Assert.DoesNotContain("mode=maintain",panel);
                Assert.DoesNotContain("mode=return",panel);Assert.DoesNotContain("mode=complete",panel);
            }
            var lifecycleEditor=await client.GetStringAsync(registers+$"assets?mode=edit&id={availableAsset.Id}");
            Assert.Contains("Asset status", lifecycleEditor);
            Assert.Contains("data-asset-create-dialog", lifecycleEditor);
            Assert.Contains("data-asset-create-open=\"Change status\"", lifecycleEditor);
            Assert.Contains("mode=status",lifecycleEditor);Assert.Contains("Remove unused asset",lifecycleEditor);
            var serviceDetails=await client.GetStringAsync(registers+$"asset-maintenance?mode=view&id={serviceAsset.Id}");
            Assert.Contains("Start service",serviceDetails);Assert.Contains("Complete maintenance",serviceDetails);Assert.Contains("Cancel maintenance",serviceDetails);
            Assert.DoesNotContain(">Assign asset</a>",serviceDetails);Assert.DoesNotContain(">Edit asset</a>",serviceDetails);
            var custodyDetails=await client.GetStringAsync(registers+$"asset-assignments?mode=view&id={availableAsset.Id}");
            Assert.Contains(">Assign asset</a>",custodyDetails);Assert.DoesNotContain("Send for maintenance",custodyDetails);
            Assert.DoesNotContain(">Edit asset</a>",custodyDetails);
            Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(registers+$"assets?mode=assign&id={availableAsset.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(registers+$"assets?mode=complete&id={serviceAsset.Id}")).StatusCode);
            var inventoryHtml=await client.GetStringAsync(registers+"assets");
            Assert.Contains("Identification / Warranty",inventoryHtml);
            Assert.DoesNotContain("Assignment &amp; return register",inventoryHtml);
            Assert.DoesNotContain("Maintenance register</h2>",inventoryHtml);
            foreach (var (section, mode) in new[] { ("assets", "view"), ("assets", "edit"),
                ("asset-assignments", "assign"), ("assets", "status") })
            {
                var actionPath = registers + $"{section}?mode={mode}&id={availableAsset.Id}&AssetModal=true";
                var panel = await client.GetStringAsync(actionPath);
                Assert.Contains("data-asset-action-panel", panel);
                Assert.DoesNotContain("data-dashboard-shell", panel);
                if (mode == "edit")
                    Assert.Contains("data-asset-dialog-step=\"Change status\"", panel);
                if (mode == "view")
                {
                    Assert.Contains("Unassigned fixture equipment", panel);
                    Assert.Contains("data-asset-detail-panel", panel);
                    Assert.Contains("data-asset-copy=", panel);
                    Assert.Contains("asset-detail-footer", panel);
                    Assert.Contains("returnToDetails=True", panel, StringComparison.OrdinalIgnoreCase);
                }
                else
                {
                    Assert.Contains("data-asset-create-form", panel);
                    Assert.Contains("__RequestVerificationToken", panel);
                    var target = WebUtility.HtmlDecode(Regex.Match(panel, @"<form[^>]*action=""([^""]+)""").Groups[1].Value);
                    Assert.Contains($"/{section}?", target);
                    Assert.Contains($"mode={mode}", target);
                    Assert.Contains($"id={availableAsset.Id}", target);
                }
                using var deniedModal = new HttpRequestMessage(HttpMethod.Get, actionPath);
                deniedModal.Headers.Add("X-Denied", "true");
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(deniedModal)).StatusCode);
            }
            var editFromDetails = await client.GetStringAsync(registers + $"assets?mode=edit&id={availableAsset.Id}&AssetModal=true&returnToDetails=true");
            Assert.Contains("Back to asset details", editFromDetails);
            Assert.Contains("data-asset-detail-open", editFromDetails);
            var assignmentsHtml=await client.GetStringAsync(registers+"asset-assignments?WorkStatus=OVERDUE");
            Assert.Contains("aria-label=\"Assignment records\"",assignmentsHtml);Assert.Contains("Return asset",assignmentsHtml);
            Assert.Contains("Overdue",assignmentsHtml);Assert.DoesNotContain("Historic issue",assignmentsHtml);
            Assert.DoesNotContain("Filter assets",assignmentsHtml);
            var returnedHtml=await client.GetStringAsync(registers+"asset-assignments?WorkStatus=RETURNED");
            Assert.Contains("Returned",returnedHtml);Assert.DoesNotContain("mode=return",returnedHtml);
            Assert.Contains("Reassign", returnedHtml);
            Assert.Contains("data-asset-create-open=\"Reassign\"", returnedHtml);
            Assert.Contains("data-asset-create-open=\"View details\"", returnedHtml);
            var pickerModalPath = registers + "asset-assignments?ChooseAsset=true&AssetModal=true&Search=AVAILABLE-DETAIL";
            var pickerModal = await client.GetStringAsync(pickerModalPath);
            Assert.Contains("data-asset-dialog-step=\"Assign asset\"", pickerModal);
            Assert.Contains("Unassigned fixture equipment", pickerModal);
            Assert.DoesNotContain("data-dashboard-shell", pickerModal);
            var assignmentDetailsModal = await client.GetStringAsync(registers + $"asset-assignments?mode=view&id={availableAsset.Id}&AssetModal=true");
            Assert.Contains("data-asset-action-panel", assignmentDetailsModal);
            Assert.DoesNotContain("data-dashboard-shell", assignmentDetailsModal);
            Assert.Contains("View assignment history", assignmentDetailsModal);
            var historyModal = await client.GetStringAsync(registers + $"asset-assignments?mode=view&id={s.Asset}&AssetModal=true&ShowAssignmentHistory=true");
            Assert.Contains("Historic issue", historyModal);
            Assert.Contains("Back to asset details", historyModal);
            Assert.DoesNotContain("data-dashboard-shell", historyModal);
            var emptyHistoryModal = await client.GetStringAsync(registers + $"asset-assignments?mode=view&id={availableAsset.Id}&AssetModal=true&ShowAssignmentHistory=true");
            Assert.Contains("No assignment or return history for this asset yet.", emptyHistoryModal);
            using (var deniedPicker = new HttpRequestMessage(HttpMethod.Get, pickerModalPath))
            {
                deniedPicker.Headers.Add("X-Denied", "true");
                Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(deniedPicker)).StatusCode);
            }
            var sortedAssignments = await client.GetStringAsync(registers + "asset-assignments?AssignmentSort=issued&PageSize=10");
            Assert.Contains("aria-sort=\"ascending\"", sortedAssignments);
            Assert.Matches("<option[^>]+value=\"10\"[^>]+selected", sortedAssignments);
            Assert.Contains("popover", sortedAssignments);
            var emptyAssignments = await client.GetStringAsync(registers + "asset-assignments?Search=NO_MATCH_ASSIGNMENT");
            Assert.Contains("No assignments match your filters", emptyAssignments);
            Assert.Contains("All returned on time", emptyAssignments);
            var maintenanceHtml=await client.GetStringAsync(registers+"asset-maintenance?WorkStatus=SCHEDULED&Provider=Register");
            Assert.Contains("Maintenance register",maintenanceHtml);Assert.Contains("Scheduled register repair",maintenanceHtml);
            Assert.Contains("Service register printer",maintenanceHtml);Assert.Contains("Register provider",maintenanceHtml);
            Assert.Contains("Start service",maintenanceHtml);Assert.DoesNotContain("Completed register repair",maintenanceHtml);
            Assert.DoesNotContain("FOREIGN_JOB_NEVER_SHOW",maintenanceHtml);Assert.DoesNotContain("FOREIGN_REGISTER_NEVER_SHOW",maintenanceHtml);
            var noMatch=await client.GetStringAsync(registers+"asset-maintenance?Search=NO_MATCH_REGISTER");
            Assert.Contains("No jobs match your filters",noMatch);
            Assert.Contains("data-asset-create-open=\"Schedule maintenance\"", noMatch);
            var servicePickerPath = registers + "asset-maintenance?ChooseAsset=true&AssetModal=true&Search=AVAILABLE-DETAIL";
            var servicePicker = await client.GetStringAsync(servicePickerPath);
            Assert.Contains("data-asset-dialog-step=\"Schedule maintenance\"", servicePicker);
            Assert.Contains("mode=maintain", servicePicker);
            Assert.DoesNotContain("data-dashboard-shell", servicePicker);
            var serviceForm = await client.GetStringAsync(registers + $"asset-maintenance?mode=maintain&id={availableAsset.Id}&AssetModal=true");
            Assert.Contains("data-asset-create-form", serviceForm);
            Assert.Contains("__RequestVerificationToken", serviceForm);
            Assert.DoesNotContain("data-dashboard-shell", serviceForm);
            Assert.Contains("maintenance-overdue", maintenanceHtml);
            var openMaintenance = await client.GetStringAsync(registers + "asset-maintenance?WorkStatus=OPEN&MaintenanceSort=date&PageSize=10");
            Assert.Contains("Scheduled register repair", openMaintenance);
            Assert.DoesNotContain("Completed register repair", openMaintenance);
            Assert.Contains("aria-sort=\"ascending\"", openMaintenance);
            foreach(var workflow in new[]{"asset-assignments","asset-maintenance"})
            {
                var picker=await client.GetStringAsync(registers+workflow+"?ChooseAsset=true&Status=AVAILABLE");
                Assert.Contains("Choose an asset",picker);Assert.Contains("Back to register",picker);
                Assert.DoesNotContain("asset-workflow-table",picker);
            }
            var assetStyles=await client.GetStringAsync("/css/assets.css");
            Assert.Contains(".asset-stats",assetStyles);Assert.Contains(".asset-filters",assetStyles);
            Assert.Contains(".asset-detail-grid",assetStyles);Assert.Contains(".asset-inline-actions",assetStyles);
            var audit=await client.GetStringAsync($"/Dashboard/{role}/audit-trail/asset-audit-trail");
            Assert.Contains("/css/module-audit-trail.css?v=",audit);Assert.Contains("Recorded events",audit);
            var menu=await client.GetAsync($"/Dashboard/{role}/module/asset-exit-clearance");Assert.Equal(HttpStatusCode.Redirect,menu.StatusCode);
            var path=menu.Headers.Location!.OriginalString;
            var list=await client.GetAsync(path);var html=await list.Content.ReadAsStringAsync();Assert.True(list.StatusCode==HttpStatusCode.OK,html);
            Assert.True(list.Headers.CacheControl!.NoStore);
            Assert.Contains("Clearance register",html);Assert.Contains("Fictional departing employee",html);Assert.Contains("asset-exit-clearance",html);
            Assert.Contains("0 of 1 asset returned", html);
            Assert.Contains("/css/assets.css?v=",html);Assert.Contains("/css/asset-clearance.css?v=",html);
            Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync(path,new FormUrlEncodedContent(new Dictionary<string,string>{{"action","start"},{"Input.ExitId",s.Exit.ToString()}}))).StatusCode);
            var detailPath=path+"?ExitId="+s.Exit;var detail=await client.GetAsync(detailPath);html=await detail.Content.ReadAsStringAsync();Assert.True(detail.StatusCode==HttpStatusCode.OK,html);
            Assert.Contains("Start clearance",html);Assert.Contains("Fixture laptop",html);Assert.Contains("Back to list",html);Assert.DoesNotContain("Clearance register",html);
            var modalPath = detailPath + "&AssetModal=true";
            var modal = await client.GetStringAsync(modalPath);
            Assert.Contains("data-asset-action-panel", modal);
            Assert.Contains("Close review", modal);
            Assert.DoesNotContain("data-dashboard-shell", modal);
            var csrf=WebUtility.HtmlDecode(Regex.Match(modal,"name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);Assert.NotEmpty(csrf);
            var values=new Dictionary<string,string>{{"action","start"},{"Input.ExitId",s.Exit.ToString()},{"Input.ExitVersion",(await Input(s)).ExitVersion!},{"__RequestVerificationToken",csrf}};
            using(var forbidden=new HttpRequestMessage(HttpMethod.Post,detailPath){Content=new FormUrlEncodedContent(values)}){forbidden.Headers.Add("X-Denied","true");Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(forbidden)).StatusCode);}
            var saved=await client.PostAsync(modalPath,new FormUrlEncodedContent(values));Assert.Equal(HttpStatusCode.OK,saved.StatusCode);
            var opened=await saved.Content.ReadAsStringAsync();
            Assert.Contains("data-clearance-saved=\"true\"", opened);Assert.DoesNotContain("data-dashboard-shell", opened);
            Assert.Contains("In progress",opened);Assert.Contains("Update this asset",opened);Assert.Contains("Complete clearance",opened);
            csrf=WebUtility.HtmlDecode(Regex.Match(opened,"name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);
            var returnInput=await Input(s);
            var returned=await client.PostAsync(detailPath,new FormUrlEncodedContent(new Dictionary<string,string>{
                {"action","return"},{"Input.ExitId",s.Exit.ToString()},{"Input.Version",returnInput.Version!},{"Input.ExitVersion",returnInput.ExitVersion!},
                {"Input.AssignmentId",s.Assignment.ToString()},{"Input.AssignmentVersion",returnInput.AssignmentVersion!},{"Input.AssetVersion",returnInput.AssetVersion!},
                {"Input.Date",returnInput.Date.ToString("yyyy-MM-dd")},{"Input.Condition","Good, with charger"},{"Input.Outcome","AVAILABLE"},{"__RequestVerificationToken",csrf}}));
            Assert.Equal(HttpStatusCode.Redirect,returned.StatusCode);
            var completeInput=await Input(s);
            var completed=await client.PostAsync(detailPath,new FormUrlEncodedContent(new Dictionary<string,string>{
                {"action","complete"},{"Input.ExitId",s.Exit.ToString()},{"Input.Version",completeInput.Version!},{"Input.ExitVersion",completeInput.ExitVersion!},
                {"Input.Notes","All equipment received"},{"__RequestVerificationToken",csrf}}));Assert.Equal(HttpStatusCode.Redirect,completed.StatusCode);
            var finalHtml=await client.GetStringAsync(completed.Headers.Location);Assert.Contains("All equipment received",finalHtml);Assert.Contains("Reopen clearance",finalHtml);
            var completedRegister = await client.GetStringAsync(path + "?Status=COMPLETED&Sort=notice&PageSize=10");
            Assert.Contains("1 of 1 asset returned", completedRegister);
            Assert.Contains("aria-sort=\"ascending\"", completedRegister);
            var emptyRegisterResult = await client.GetStringAsync(path + "?Search=NO_MATCH_CLEARANCE");
            Assert.Contains("No exit clearances match your filters", emptyRegisterResult);
            var overdueStaff = new Employee { CompanyId = s.Company, EmployeeNo = "FIX-01", FullName = "Fictional warehouse employee",
                IsActive = true, DateOfJoining = registerToday.AddYears(-1), LastWorkingDate = registerToday.AddDays(-2), CreatedAt = DateTimeOffset.UtcNow };
            var openStaff = new Employee { CompanyId = s.Company, EmployeeNo = "FIX-02", FullName = "Fictional office employee",
                IsActive = true, DateOfJoining = registerToday.AddYears(-1), LastWorkingDate = registerToday.AddDays(2), CreatedAt = DateTimeOffset.UtcNow };
            db.AddRange(overdueStaff, openStaff);
            await db.SaveChangesAsync();
            var openExit = new EmployeeExit { EmployeeId = openStaff.Id, NoticeDate = registerToday.AddDays(-7),
                LastWorkingDate = openStaff.LastWorkingDate, CreatedAt = DateTimeOffset.UtcNow };
            db.AddRange(openExit, new EmployeeExit { EmployeeId = overdueStaff.Id, NoticeDate = registerToday.AddDays(-10),
                LastWorkingDate = overdueStaff.LastWorkingDate, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            db.Add(new AssetExitClearance { CompanyId = s.Company, EmployeeExitId = openExit.Id, CreatedBy = s.Admin.UserId,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            var registerPreview = await client.GetStringAsync(path);
            Assert.Contains("clearance-overdue-row", registerPreview);
            using(var forbidden=new HttpRequestMessage(HttpMethod.Get,detailPath)){forbidden.Headers.Add("X-Denied","true");Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(forbidden)).StatusCode);}
            using(var anonymous=new HttpRequestMessage(HttpMethod.Get,path)){anonymous.Headers.Add("X-Anonymous","true");Assert.Equal(HttpStatusCode.Unauthorized,(await client.SendAsync(anonymous)).StatusCode);}
            Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(path+"?ExitId=9223372036854775807")).StatusCode);
            Assert.Equal(HttpStatusCode.OK,(await client.GetAsync(path+"?Search=Fictional&Status=OPEN&PageNumber=999")).StatusCode);
        }
        finally{await host.StopAsync();}
    }
}
