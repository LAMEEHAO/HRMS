using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using HrmsLogin.Pages.Dashboard;
using System.Net;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.DataProtection;
using Xunit;
namespace HRMS.Tests;
public sealed class CompensationRuleTests
{
 private static readonly DateOnly Today=new(2026,11,4);
 private static CompensationInput Input()=>new(1,2,null,3500,500,new(2026,12,1),"2026-12","Performance reward");
 [Fact] public void Valid_salary_and_bonus_proposal_is_accepted()=>CompensationReviewService.Validate(Input(),3000,Today);
 [Theory][InlineData(3000)][InlineData(2900)][InlineData(3500.001)] public void Salary_must_increase_and_use_money_precision(decimal value)=>Assert.Throws<AppraisalRuleException>(()=>CompensationReviewService.Validate(Input() with{ProposedSalary=value},3000,Today));
 [Fact] public void Evidence_dates_reason_and_amounts_are_required()
 {
  foreach(var invalid in new[]{Input() with{AppraisalId=null},Input() with{EffectiveDate=new(2026,11,3)},Input() with{EffectiveDate=new(2026,12,2)},Input() with{Reason=" "},Input() with{BonusAmount=-1},Input() with{PayPeriod="2026-99"},Input() with{ProposedSalary=null,BonusAmount=0}})Assert.Throws<AppraisalRuleException>(()=>CompensationReviewService.Validate(invalid,3000,Today));
 }
 [Fact] public void Self_approval_proposer_approval_and_repeated_apply_are_blocked()
 {
  var r=new CompensationReview{EmployeeId=10,CreatedBy=20,ProposerEmployeeId=11,Status="Applied"};var access=new ModuleAccess(1,"COMPENSATION_REVIEWS","Review","compensation-reviews","Payroll",true,true,false,true,false,true,"COMPANY");
  Assert.Throws<AppraisalRuleException>(()=>CompensationReviewService.Independent(new(30,10,1,access),r));Assert.Throws<AppraisalRuleException>(()=>CompensationReviewService.Independent(new(20,11,1,access),r));Assert.Throws<AppraisalRuleException>(()=>CompensationReviewService.Independent(new(30,11,1,access),r));CompensationReviewService.Independent(new(30,12,1,access),r);Assert.Throws<AppraisalRuleException>(()=>CompensationReviewService.RequireState(r,"Approved"));
 }
}
public sealed partial class CompanyScopedAuthorizationTests
{
 private CompensationReviewService Compensation(HrmsDbContext db,long user,long company)
 {
  var http=new KpiFixedHttp{HttpContext=Http(user,company).HttpContext};var time=new CompanyTimeService(db,new CurrentCompanyContext(http));var audit=new HrmsAuditWriter(db,http);
  var settings=new RecruitmentSettings(db,new ConfigurationBuilder().Build());var mail=new RecruitmentMessaging(db,new EphemeralDataProtectionProvider(),settings,templates:EmailTemplateTestSetup.Renderer(db));
  return new(db,new(db,http,new CompanyContextService(db),time),audit,time,new ApprovalFlowService(db,[],audit,new ApprovalNotifier(db,mail,NullLogger<ApprovalNotifier>.Instance)));
 }
 [Fact] public async Task Compensation_company_authorization_approval_salary_apply_and_repeat_protection()
 {
  var s=await KpiSeed();var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);
  if(!await db.Modules.AnyAsync(x=>x.ModuleCode=="PAYROLL")){db.Add(new Module{ModuleCode="PAYROLL",ModuleName="Payroll",ModuleType="GROUP",IsActive=true,WorkspaceScope="COMPANY"});await db.SaveChangesAsync();}
  await db.Database.ExecuteSqlRawAsync("IF DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%' THROW 56699,'Test database required',1; DROP TABLE IF EXISTS dbo.compensation_reviews;");
  await db.Database.OpenConnectionAsync();await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompensationReviews',@value=1;");
  foreach(var file in new[]{"161_CompensationReviews.sql","161_CompensationReviews.sql","162_VerifyCompensationReviews.sql"})await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database",file)));
  var service=Compensation(db,s.HrUser,s.Company);await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>service.ListAsync());
  var module=await db.Modules.SingleAsync(x=>x.ModuleCode=="COMPENSATION_REVIEWS");db.Add(new RoleModulePermission{RoleId=s.Role,ModuleId=module.Id,CompanyId=s.Company,CanView=true,CanCreate=true,CanEdit=true,CanApprove=true,CanViewSensitive=true});
  var salary=new EmployeeSalaryHistory{EmployeeId=s.Employee,EffectiveFrom=Today.AddMonths(-1),BasicSalary=3000,SalaryTypeId=1,CurrencyCode="MYR",CreatedAt=DateTimeOffset.UtcNow};db.Add(salary);await db.SaveChangesAsync();
  await db.Set<Appraisal>().Where(x=>x.Id==ids.Appraisal).ExecuteUpdateAsync(x=>x.SetProperty(p=>p.WorkflowState,"FINALIZED").SetProperty(p=>p.TotalScore,90).SetProperty(p=>p.ReleasedAt,DateTimeOffset.UtcNow));
  var date=new DateOnly(Today.Year,Today.Month,1).AddMonths(2);var input=new CompensationInput(s.Employee,ids.Appraisal,null,3300,0,date,"","Fictional performance reward");
  await service.ExecuteAsync("create",0,null,input,null);var row=Assert.Single(await service.ListAsync());Assert.Equal(3000,row.PreviousSalary);Assert.Contains("90",row.Evidence);
  await Assert.ThrowsAsync<AppraisalRuleException>(()=>service.ExecuteAsync("create",0,null,input,null));
  async Task<CompensationReview> Fresh()=>await db.Set<CompensationReview>().AsNoTracking().SingleAsync(x=>x.Id==row.Id);
  async Task Act(CompensationReviewService target,string op){var current=await Fresh();await target.ExecuteAsync(op,row.Id,Convert.ToBase64String(current.RowVersion),input,"Reviewed evidence");}
  await Act(service,"submit");await Assert.ThrowsAsync<AppraisalRuleException>(()=>Act(service,"approve"));
  var recipient=Compensation(db,s.EmployeeUser,s.Company);await Assert.ThrowsAsync<AppraisalRuleException>(()=>Act(recipient,"approve"));
  var approver=Compensation(db,s.ManagerUser,s.Company);await Act(approver,"approve");
  await Assert.ThrowsAsync<AppraisalRuleException>(()=>approver.ExecuteAsync("apply",row.Id,"stale",input,null));
  var foreign=Compensation(db,s.ManagerUser,s.OtherCompany);await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>foreign.ListAsync());
  await Act(approver,"apply");var applied=await Fresh();Assert.Equal("Applied",applied.Status);Assert.NotNull(applied.AppliedSalaryId);
  var history=await db.Set<EmployeeSalaryHistory>().AsNoTracking().Where(x=>x.EmployeeId==s.Employee).OrderBy(x=>x.EffectiveFrom).ToListAsync();Assert.Equal(2,history.Count);Assert.Equal(date.AddDays(-1),history[0].EffectiveTo);Assert.Equal(3300,history[1].BasicSalary);
  await Assert.ThrowsAsync<AppraisalRuleException>(()=>Act(approver,"apply"));Assert.Equal(2,await db.Set<EmployeeSalaryHistory>().CountAsync(x=>x.EmployeeId==s.Employee));
  await CompensationHttp(s);
  Assert.True(await db.AuditLogs.AnyAsync(x=>x.EntityType=="CompensationReview"&&x.EntityId==row.Id&&x.CompanyId==s.Company));
  // LMS evidence, cancellation, and payroll bonus handoff use the same review boundary.
  var course=new Course{CompanyId=s.Company,Title="Fictional professional skill",Status="Published"};db.Add(course);await db.SaveChangesAsync();
  var enrollment=new CourseEnrollment{CompanyId=s.Company,EmployeeId=s.Employee,CourseId=course.Id,Status="Completed",EnrolledAt=DateTimeOffset.UtcNow,CreatedAt=DateTimeOffset.UtcNow};db.Add(enrollment);await db.SaveChangesAsync();
  var cert=new CourseCertificate{EnrollmentId=enrollment.Id,EmployeeId=s.Employee,CourseId=course.Id,CertificateCode="QA-"+Guid.NewGuid().ToString("N"),ExpiryDate=DateTimeOffset.UtcNow.AddDays(-1)};db.Add(cert);await db.SaveChangesAsync();
  var bonusInput=new CompensationInput(s.Employee,null,cert.Id,null,500,date.AddMonths(1),date.AddMonths(1).ToString("yyyy-MM"),"Verified skill reward");
  await Assert.ThrowsAsync<AppraisalRuleException>(()=>service.ExecuteAsync("create",0,null,bonusInput,null));
  await db.Set<CourseCertificate>().Where(x=>x.Id==cert.Id).ExecuteUpdateAsync(x=>x.SetProperty(p=>p.ExpiryDate,DateTimeOffset.UtcNow.AddYears(1)));
  await service.ExecuteAsync("create",0,null,bonusInput,null);var bonusReview=(await service.ListAsync()).First(x=>x.CertificateId==cert.Id);
  async Task BonusAct(CompensationReviewService target,string op){var current=await db.Set<CompensationReview>().AsNoTracking().SingleAsync(x=>x.Id==bonusReview.Id);await target.ExecuteAsync(op,bonusReview.Id,Convert.ToBase64String(current.RowVersion),bonusInput,"Reviewed skill relevance");}
  await BonusAct(service,"cancel");await service.ExecuteAsync("create",0,null,bonusInput,null);bonusReview=(await service.ListAsync()).First(x=>x.CertificateId==cert.Id&&x.Status=="Draft");
  await BonusAct(service,"submit");await BonusAct(approver,"approve");
  var setup=await db.PayrollSetup.FirstOrDefaultAsync();if(setup==null){setup=new PayrollSetup();db.Add(setup);}setup.BonusEnabled=true;setup.BonusRequireApproval=true;await db.SaveChangesAsync();
  await Assert.ThrowsAsync<AppraisalRuleException>(()=>BonusAct(approver,"apply"));
  Assert.False(await db.EmployeeBonuses.AnyAsync(x=>x.EmployeeId==s.Employee));
  setup=await db.PayrollSetup.FirstAsync();setup.BonusRequireApproval=false;await db.SaveChangesAsync();
  await BonusAct(approver,"apply");var handed=await db.Set<CompensationReview>().AsNoTracking().SingleAsync(x=>x.Id==bonusReview.Id);
  var bonus=await db.EmployeeBonuses.AsNoTracking().SingleAsync(x=>x.Id==handed.AppliedBonusId);Assert.Equal(500,bonus.Amount);Assert.NotNull(bonus.ApprovedAt);
  await Assert.ThrowsAsync<AppraisalRuleException>(()=>BonusAct(approver,"apply"));Assert.Single(await db.EmployeeBonuses.Where(x=>x.Id==handed.AppliedBonusId).ToListAsync());

 }
 private async Task CompensationHttp(KpiScenario s)
 {
  var root=ModuleAuditNavigationMigrationTests.Root();Environment.SetEnvironmentVariable("DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE","false");
  var b=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(AppraisalsModel).Assembly.GetName().Name,ContentRootPath=root,WebRootPath=Path.Combine(root,"wwwroot"),EnvironmentName="Development"});b.Logging.ClearProviders();b.WebHost.UseUrls("http://127.0.0.1:0");
  b.Services.AddSingleton(new KpiWebIdentity(s));b.Services.AddAuthentication("KpiTest").AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions,KpiAuthentication>("KpiTest",_=>{});b.Services.AddAuthorization();b.Services.AddHttpContextAccessor();b.Services.AddSignalR();b.Services.AddScoped<NotificationAccess>();b.Services.AddScoped<NotificationInbox>();
  b.Services.AddTestLocalization();
        b.Services.AddRazorPages().AddApplicationPart(typeof(AppraisalsModel).Assembly);b.Services.AddScoped(sp=>fixture.NewScopedContext(s.Company,sp.GetRequiredService<IHttpContextAccessor>()));
  b.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();b.Services.AddSingleton<IRoleDashboardResolver,RoleDashboardResolver>();b.Services.AddSingleton<ISystemThemeService,KpiTheme>();
  b.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();b.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();b.Services.AddScoped<ICompanyContextService,CompanyContextService>();b.Services.AddScoped<ISystemParameterService,SystemParameterService>();
  b.Services.AddScoped<INavigationPermissionService>(sp=>Navigation(sp.GetRequiredService<HrmsDbContext>(),sp.GetRequiredService<IHttpContextAccessor>()));b.Services.AddScoped<CompensationReviewService>(sp=>Compensation(sp.GetRequiredService<HrmsDbContext>(),s.HrUser,s.Company));
  await using var host=b.Build();host.UseStaticFiles();host.UseRouting();host.UseAuthentication();host.UseAuthorization();host.MapRazorPages();host.MapHub<NotificationHub>("/notifications/hub");await host.StartAsync();
  try{
   using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};var path="/Dashboard/kpi-tester/payroll/compensation-reviews";
   var response=await client.GetAsync(path);var html=await response.Content.ReadAsStringAsync();Assert.True(response.StatusCode==HttpStatusCode.OK,html);Assert.Contains("Recommend a reward",html);Assert.Contains("Review register",html);Assert.Contains("__RequestVerificationToken",html);
   var token=WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
   await using(var ctx=fixture.NewScopedContext(s.Company)){var applied=await ctx.Set<CompensationReview>().AsNoTracking().FirstAsync(x=>x.CompanyId==s.Company);var action=await client.PostAsync(path,new FormUrlEncodedContent(new Dictionary<string,string>{{"operation","cancel"},{"id",applied.Id.ToString()},{"version",Convert.ToBase64String(applied.RowVersion)},{"decision","Cannot cancel applied reward"},{"__RequestVerificationToken",token}}));var body=await action.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,action.StatusCode);Assert.Contains("This review cannot be cancelled",body);}
   Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync(path,new FormUrlEncodedContent(new Dictionary<string,string>{{"operation","create"}}))).StatusCode);
  }finally{await host.StopAsync();}
 }

}
