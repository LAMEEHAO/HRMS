using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact]
    public async Task Kpi_legacy_completed_record_is_read_only_and_never_invents_new_workflow_data()
    {
        var s=await KpiSeed();await using var db=fixture.NewScopedContext(s.Company);
        var statusType=await db.ReferenceTypes.SingleAsync(t=>t.TypeCode=="APPRAISAL_STATUS");var formType=await db.ReferenceTypes.SingleAsync(t=>t.TypeCode=="APPRAISAL_FORM_STATUS");
        var status=await db.ReferenceValues.SingleAsync(v=>v.ValueCode=="COMPLETED"&&v.ReferenceTypeId==statusType.Id);var formStatus=await db.ReferenceValues.SingleAsync(v=>v.ValueCode=="DRAFT"&&v.ReferenceTypeId==formType.Id);
        var form=new AppraisalForm{CompanyId=s.Company,FormCode=Guid.NewGuid().ToString("N"),FormName="Historical template"};db.Add(form);await db.SaveChangesAsync();
        var template=new AppraisalFormVersion{AppraisalFormId=form.Id,VersionNo=1,VersionName="Historical scoring",EffectiveFrom=Today,StatusId=formStatus.Id,ScoringVersion=1};db.Add(template);await db.SaveChangesAsync();
        var criterion=new AppraisalCriterion{FormVersionId=template.Id,CriterionCode="HISTORICAL",CriterionName="Historical criterion",MinScore=0,MaxScore=5,WeightPercentage=100};db.Add(criterion);await db.SaveChangesAsync();template.IsImmutable=true;await db.SaveChangesAsync();
        var cycle=new AppraisalCycle{CompanyId=s.Company,CycleCode=Guid.NewGuid().ToString("N"),CycleName="Historical period",PeriodStart=Today.AddYears(-1),PeriodEnd=Today.AddDays(-1),StatusId=status.Id};db.Add(cycle);await db.SaveChangesAsync();
        var review=new Appraisal{AppraisalCycleId=cycle.Id,EmployeeId=s.Employee,SupervisorId=s.Manager,FormVersionId=template.Id,StatusId=status.Id,TotalScore=80,HrComments="Historical private HR note"};db.Add(review);await db.SaveChangesAsync();
        db.Add(new AppraisalScore{AppraisalId=review.Id,CriterionId=criterion.Id,Score=4,WeightedScore=80});db.Add(new AppraisalStatusHistory{AppraisalId=review.Id,NewStatusId=status.Id,ChangedBy=s.HrUser,Remarks="Historical recorded completion"});await db.SaveChangesAsync();
        var employee=KpiService(db,s.EmployeeUser,s.Company,out _);var detail=await employee.DetailAsync("my-appraisal",review.Id);
        Assert.True(detail.Legacy);Assert.Equal("HISTORICAL",detail.State);Assert.Equal(80,detail.ReleasedScore);Assert.Null(detail.AcknowledgedAt);Assert.Null(detail.SelfComments);Assert.Null(detail.PrivateNote);Assert.Empty(detail.SelfInputs);Assert.Empty(detail.ManagerInputs);Assert.Empty(detail.ReleasedVersions);Assert.Equal(4,Assert.Single(detail.LegacyScores).Score);
        var before=System.Text.Json.JsonSerializer.Serialize(await db.Set<AppraisalScore>().AsNoTracking().Where(x=>x.AppraisalId==review.Id).ToListAsync());var hr=KpiService(db,s.HrUser,s.Company,out _);
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.ExecuteAsync("staff-scorecard","reopen",new(){Id=review.Id,Version=detail.Version,Reason="Must not reinterpret legacy scoring"}));
        Assert.Equal(before,System.Text.Json.JsonSerializer.Serialize(await db.Set<AppraisalScore>().AsNoTracking().Where(x=>x.AppraisalId==review.Id).ToListAsync()));Assert.Single(await db.Set<AppraisalStatusHistory>().Where(x=>x.AppraisalId==review.Id).ToListAsync());
    }
}
