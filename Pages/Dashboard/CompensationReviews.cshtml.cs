using HrmsLogin.Services.Localization;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
namespace HrmsLogin.Pages.Dashboard;
[Authorize,ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class CompensationReviewsModel(CompensationReviewService service,HrmsDbContext db,INavigationPermissionService navigation,ICompanyTimeService time):PageModel
{
 public RoleDashboardDefinition Definition {get;private set;}=null!;
 public AppraisalActor Actor {get;private set;}=null!;
 public bool Ready {get;private set;}
 public List<CompensationReview> Reviews {get;private set;}=[];
 public List<Employee> People {get;private set;}=[];
 public List<SourceOption> Sources {get;private set;}=[];
 public sealed record SourceOption(long EmployeeId,long Id,string Kind,string Label);
 [BindProperty(SupportsGet=true)] public long EmployeeId {get;set;}
 [BindProperty(SupportsGet=true)] public long? AppraisalId {get;set;}
 [BindProperty(SupportsGet=true)] public long? CertificateId {get;set;}
 [BindProperty] public decimal? ProposedSalary {get;set;}
 [BindProperty] public decimal BonusAmount {get;set;}
 [BindProperty] public DateOnly EffectiveDate {get;set;}
 [BindProperty] public string? PayPeriod {get;set;}="";
 [BindProperty] public string? Reason {get;set;}="";
 public string EmployeeName(long id)=>People.FirstOrDefault(x=>x.Id==id)?.FullName??Loc.T("Employee #{0}", id);
 private async Task Load(CancellationToken ct)
 {
  Actor=await service.AccessAsync(ct);Definition=await navigation.GetDefinitionAsync(User,ct)??throw new UnauthorizedAccessException();Ready=await service.ReadyAsync(ct);if(!Ready)return;
  Reviews=await service.ListAsync(ct);
  People=await db.Employees.AsNoTracking().Where(x=>x.CompanyId==Actor.CompanyId&&x.DeletedAt==null).OrderBy(x=>x.FullName).ToListAsync(ct);
  var apps=await(from x in db.Set<Appraisal>() join c in db.Set<AppraisalCycle>() on x.AppraisalCycleId equals c.Id where c.CompanyId==Actor.CompanyId&&c.DeletedAt==null&&x.DeletedAt==null&&(x.WorkflowState=="FINALIZED"||x.WorkflowState=="RELEASED"||x.WorkflowState=="ACKNOWLEDGED")&&x.ReleasedAt!=null select new{x.EmployeeId,x.Id,Name=c.CycleName,x.TotalScore}).ToListAsync(ct);
  Sources.AddRange(apps.Select(x=>new SourceOption(x.EmployeeId,x.Id,"Appraisal",$"{EmployeeName(x.EmployeeId)} · {x.Name} · "+Loc.T("score {0}", x.TotalScore))));
  var certs=await(from x in db.Set<CourseCertificate>() join e in db.Set<CourseEnrollment>() on x.EnrollmentId equals e.Id where e.CompanyId==Actor.CompanyId&&e.Status=="Completed"&&e.DeletedAt==null&&x.DeletedAt==null&&x.SupersededAt==null&&(x.ExpiryDate==null||x.ExpiryDate>DateTimeOffset.UtcNow) select new{x.EmployeeId,x.Id,x.CertificateCode}).ToListAsync(ct);
  Sources.AddRange(certs.Select(x=>new SourceOption(x.EmployeeId,x.Id,"Certificate",$"{EmployeeName(x.EmployeeId)} · {x.CertificateCode}")));
 }
 public async Task<IActionResult> OnGetAsync(CancellationToken ct)
 {
  try{await Load(ct);var today=await time.GetTodayAsync(ct);EffectiveDate=new DateOnly(today.Year,today.Month,1).AddMonths(1);PayPeriod=EffectiveDate.ToString("yyyy-MM");return Page();}catch(UnauthorizedAccessException){return Forbid();}
 }
 public async Task<IActionResult> OnPostAsync(string operation,long id,string? version,string? decision,CancellationToken ct)
 {
  try{
   await service.AccessAsync(ct);
   if(ModelState.IsValid){await service.ExecuteAsync(operation,id,version,new(EmployeeId,AppraisalId,CertificateId,ProposedSalary,BonusAmount,EffectiveDate,PayPeriod??"",Reason??""),decision,ct);TempData["Success"]=Loc.T("Compensation review saved.");return RedirectToPage(new{roleDashboard=RouteData.Values["roleDashboard"]});}
  }catch(UnauthorizedAccessException){return Forbid();}catch(KeyNotFoundException){return NotFound();}catch(AppraisalRuleException e){ModelState.AddModelError("",e.Message);}catch(DbUpdateConcurrencyException){ModelState.AddModelError("",Loc.T("This record changed. Reload before continuing."));}catch(DbUpdateException){ModelState.AddModelError("",Loc.T("The review could not be saved. Reload and check for an existing review for the same evidence."));}
  await Load(ct);return Page();
 }
}
