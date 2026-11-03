using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
 [Fact] public async Task Kpi_hr_finalizer_assignment_is_independent_scoped_audited_and_visible()
 {
  var s=await KpiSeed();var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);var hr=KpiService(db,s.HrUser,s.Company,out _);
  async Task<AppraisalEdit> Input(long? person)=>new(){Id=ids.Appraisal,Version=Convert.ToBase64String((await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==ids.Appraisal)).RowVersion),HrFinalizerId=person,Reason="Assign independent HR"};
  Assert.Contains(s.Hr,await hr.FinalizerIdsAsync("appraisal-cycles"));
  await Assert.ThrowsAsync<AppraisalRuleException>(async()=>await hr.ExecuteAsync("appraisal-cycles","assign-finalizer",await Input(s.Employee)));
  await Assert.ThrowsAsync<AppraisalRuleException>(async()=>await hr.ExecuteAsync("appraisal-cycles","assign-finalizer",await Input(s.Manager)));
  await Assert.ThrowsAsync<AppraisalRuleException>(async()=>await hr.ExecuteAsync("appraisal-cycles","assign-finalizer",await Input(long.MaxValue)));
  await hr.ExecuteAsync("appraisal-cycles","assign-finalizer",await Input(s.Hr));
  var row=Assert.Single(await hr.ParticipantsAsync("appraisal-cycles",ids.Cycle));Assert.Equal(s.Hr,row.AssignedHrId);Assert.Equal("Fictional independent HR",row.HrFinalizer);Assert.Null(row.FinalizedAt);
  var appraisal=await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==ids.Appraisal);
  var access=new ModuleAccess(1,"STAFF_SCORECARD","HR","staff-scorecard","KPI",true,true,false,true,false,true);
  Assert.Throws<AppraisalRuleException>(()=>AppraisalAuthorization.Independent(new(s.EmployeeUser,s.Employee,s.Company,access),appraisal,true));
  Assert.Throws<AppraisalRuleException>(()=>AppraisalAuthorization.Independent(new(s.ManagerUser,s.Manager,s.Company,access),appraisal,true));
  Assert.Throws<AppraisalRuleException>(()=>AppraisalAuthorization.Independent(new(s.HrUser,s.Hr+10000,s.Company,access),appraisal,true));
  AppraisalAuthorization.Independent(new(s.HrUser,s.Hr,s.Company,access),appraisal,true);
  Assert.Contains(await db.AuditLogs.Where(a=>a.EntityType=="Appraisal"&&a.EntityId==ids.Appraisal).ToListAsync(),a=>a.MetadataJson!.Contains("HR finalizer assignment"));
  var actions=await db.ModuleActions.Where(a=>a.ActionCode=="appraisal.finalize").Select(a=>a.Id).ToArrayAsync();
  await db.RoleModuleActionPermissions.Where(p=>p.CompanyId==s.Company&&p.RoleId==s.Role&&actions.Contains(p.ModuleActionId)).ExecuteUpdateAsync(x=>x.SetProperty(p=>p.IsAllowed,false));
  Assert.Empty(await hr.FinalizerIdsAsync("appraisal-cycles"));
  await Assert.ThrowsAsync<AppraisalRuleException>(async()=>await hr.ExecuteAsync("appraisal-cycles","assign-finalizer",await Input(s.Hr)));
 }
 [Fact] public async Task Kpi_hr_assignment_migration_is_repeatable_and_preserves_existing_history()
 {
  var s=await KpiSeed();var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);var before=await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==ids.Appraisal);
  await db.Database.OpenConnectionAsync();await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveAppraisalFinalizer',@value=1;");
  foreach(var file in new[]{"147_AppraisalAssignedHr.sql","147_AppraisalAssignedHr.sql","148_VerifyAppraisalAssignedHr.sql"})await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database",file)));
  var after=await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==ids.Appraisal);Assert.Null(after.AssignedHrEmployeeId);Assert.Equal(before.SupervisorId,after.SupervisorId);Assert.Equal(before.WorkflowState,after.WorkflowState);Assert.Equal(before.RowVersion,after.RowVersion);
 }
}
