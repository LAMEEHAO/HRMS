using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class JobOfferApprovalWorkflowTests
{
    private (RecruitmentOffersModel Offers,RecruitmentCandidatesModel Candidates) ReportPages(HrmsDbContext db,OfferScenario s,bool edit=true)
    {
        var http=new FixedHttpContext{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,s.HrPreparer.ToString()),new Claim(CompanyClaims.CompanyId,s.CompanyA.ToString())},"fixture"))}};
        var nav=new OfferNavigation(true,edit,true,true);var scope=new CurrentCompanyContext(http);
        var security=new RecruitmentSecurity(db,nav,http,scope,new CompanyContextService(db));var pipeline=new RecruitmentPipelineService(db,nav,security);
        var service=CreateService(db,s.CompanyA,s.HrPreparer);
        return (new(db,service,security,nav,pipeline){PageContext=new(){HttpContext=http.HttpContext}},new(db,service,security,nav,pipeline){PageContext=new(){HttpContext=http.HttpContext}});
    }
    private static async Task<JobOffer> ReportOffer(HrmsDbContext db,OfferScenario s,string code)
    {
        var type=await db.ReferenceTypes.SingleAsync(t=>t.TypeCode=="OFFER_STATUS");
        var status=await db.ReferenceValues.FirstOrDefaultAsync(r=>r.ReferenceTypeId==type.Id&&r.ValueCode==code);
        if(status==null){status=new(){ReferenceTypeId=type.Id,ValueCode=code,ValueName=code,IsActive=true};db.Add(status);await db.SaveChangesAsync();}
        var offer=new JobOffer{ApplicationId=s.ApplicationId,PositionId=s.PositionId,OfferNo="OFF-FIX-"+Guid.NewGuid().ToString("N"),StatusId=status.Id,OfferDate=DateOnly.FromDateTime(DateTime.UtcNow),ProposedStartDate=DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),BasicSalary=4000,CreatedBy=s.HrPreparer,CreatedAt=DateTimeOffset.UtcNow};
        db.Add(offer);await db.SaveChangesAsync();return offer;
    }
    [Theory]
    [InlineData("REJECTED","OFFER_REJECTED")][InlineData("EXPIRED","OFFER_EXPIRED")][InlineData("DECLINED","DECLINED")]
    public async Task Closed_offer_states_keep_follow_up_actions_and_do_not_masquerade_as_drafts(string code,string expected)
    {
        await using var db=fixture.NewContext();var s=await SeedScenarioAsync(db);await ReportOffer(db,s,code);
        var pages=ReportPages(db,s);pages.Offers.Filter="needs-action";pages.Candidates.Filter="needs-action";
        Assert.IsType<PageResult>(await pages.Offers.OnGetAsync("hr-manager",default));var offer=Assert.Single(pages.Offers.Offers);
        Assert.Equal(expected,offer.StatusCode);Assert.True(offer.NeedsReplacement);Assert.Contains("replacement",offer.NextStep);Assert.False(offer.CanConvert);
        Assert.IsType<PageResult>(await pages.Candidates.OnGetAsync("hr-manager",default));Assert.Equal(expected,Assert.Single(pages.Candidates.Candidates).StatusCode);
        if(code=="EXPIRED"){pages.Offers.Filter="expired";await pages.Offers.OnGetAsync("hr-manager",default);Assert.Single(pages.Offers.Offers);}
    }
    [Fact]
    public async Task Timestamp_or_identity_alone_never_enables_conversion_and_both_lists_share_full_readiness()
    {
        await using var db=fixture.NewContext();var s=await SeedScenarioAsync(db);var offer=await ReportOffer(db,s,"ACCEPTED");offer.AcceptedAt=DateTimeOffset.UtcNow;
        var p=await db.Set<ApplicantPersonalDetail>().SingleAsync(p=>p.ApplicationId==s.ApplicationId);p.EncryptedNricOrPassport=[1];p.NricOrPassportBlindIndex=[2];p.DateOfBirth=new(1990,1,1);
        var stat=new ApplicantStatutoryInfo{ApplicationId=s.ApplicationId,PrehireSubmittedAt=DateTimeOffset.UtcNow};db.Add(stat);await db.SaveChangesAsync();
        async Task Check(bool ready){var pages=ReportPages(db,s);await pages.Offers.OnGetAsync("hr-manager",default);await pages.Candidates.OnGetAsync("hr-manager",default);Assert.Equal(ready,Assert.Single(pages.Offers.Offers).CanConvert);Assert.Equal(ready,Assert.Single(pages.Candidates.Candidates).CanConvert);
            pages.Offers.Filter="needs-action";await pages.Offers.OnGetAsync("hr-manager",default);Assert.Equal(ready,pages.Offers.Offers.Count>0);
            pages.Candidates.Filter="needs-action";await pages.Candidates.OnGetAsync("hr-manager",default);Assert.Equal(ready,pages.Candidates.Candidates.Count>0);}
        await Check(false);await Assert.ThrowsAsync<EmployeeRuleException>(()=>RecruitmentConversionReadiness.RequireAsync(db,s.ApplicationId,default));
        stat.BankId=123;stat.EncryptedBankAccountNo=[3];stat.BankAccountNoLast4="1234";db.Add(new ApplicantDeclaration{ApplicationId=s.ApplicationId,DataConsent=true});db.Add(new ApplicantEmergencyContact{ApplicationId=s.ApplicationId,ContactName="Fictional contact",ContactNo="123"});await db.SaveChangesAsync();
        await Check(true);await RecruitmentConversionReadiness.RequireAsync(db,s.ApplicationId,default);
        var start=offer.ProposedStartDate;offer.ProposedStartDate=null;await db.SaveChangesAsync();await Check(false);
        offer.ProposedStartDate=start;await db.SaveChangesAsync();await Check(true);
        var denied=ReportPages(db,s,false);await denied.Offers.OnGetAsync("hr-manager",default);Assert.False(Assert.Single(denied.Offers.Offers).CanConvert);
        p.MobileNo=" ";await db.SaveChangesAsync();await Check(false);
    }
    [Theory]
    [InlineData(false,true)][InlineData(true,false)]
    public async Task Conversion_service_requires_employee_creation_and_sensitive_rights_even_with_full_offer_rights(bool create,bool sensitive)
    {
        await using var db=fixture.NewContext();var s=await SeedScenarioAsync(db);
        var service=CreateService(db,s.CompanyA,s.HrPreparer,employeeCreate:create,employeeSensitive:sensitive);
        var error=await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.ConvertAsync(new RecruitmentInput(),default));
        Assert.Contains("Employee List",error.Message);
        Assert.False(await RecruitmentConversionReadiness.CanConvertAsync(new OfferNavigation(true,true,true,true,employeeCreate:create,employeeSensitive:sensitive),new ClaimsPrincipal(),default));
    }
    [Fact]
    public void Client_headers_cannot_enable_the_legacy_test_view()
    {
        var context=new DefaultHttpContext();context.Request.Headers["X-Interview-Test-User"]="1";
        Assert.False(RecruitmentLegacyView.Enabled(context));
        context.Items[typeof(RecruitmentLegacyView)]=true;
        Assert.True(RecruitmentLegacyView.Enabled(context));
    }
    [Fact]
    public async Task Server_paging_reaches_records_after_100_and_counts_mixed_drafts_without_duplicates()
    {
        await using var db=fixture.NewContext();var s=await SeedScenarioAsync(db);
        var draft=await ReportOffer(db,s,"DRAFT");
        for(var n=0;n<104;n++)db.Add(new JobOffer{ApplicationId=s.ApplicationId,PositionId=s.PositionId,OfferNo="PAGE-"+Guid.NewGuid().ToString("N"),StatusId=draft.StatusId,OfferDate=draft.OfferDate});
        // Twenty-six applications without offers exercise paging across the draft/real-offer boundary.
        for(var n=0;n<26;n++)db.Add(new JobApplication{AppliedCompanyId=s.CompanyA,AppliedPositionId=s.PositionId,VacancyId=s.VacancyId,ApplicationNo="DRAFT-"+Guid.NewGuid().ToString("N"),StatusId=s.Ref["APPLICATION_STATUS:OFFER"],ApplicationDate=DateTimeOffset.UtcNow});
        await db.SaveChangesAsync();var pages=ReportPages(db,s);pages.Offers.PageNumber=2;await pages.Offers.OnGetAsync("hr-manager",default);
        Assert.Equal(131,pages.Offers.TotalCount);Assert.Equal(25,pages.Offers.Offers.Count);Assert.Single(pages.Offers.Offers,o=>o.Id==0);
        pages.Offers.PageNumber=6;await pages.Offers.OnGetAsync("hr-manager",default);Assert.Equal(6,pages.Offers.Offers.Count);Assert.Contains(pages.Offers.Offers,o=>o.Id==draft.Id);
        pages.Offers.PageNumber=int.MaxValue;await pages.Offers.OnGetAsync("hr-manager",default);Assert.Equal(6,pages.Offers.PageNumber);
    }
    [Fact]
    public async Task Requisition_pipeline_links_match_the_real_route_template_and_offer_links_open_the_record()
    {
        await using var db=fixture.NewContext();var s=await SeedScenarioAsync(db);var offer=await ReportOffer(db,s,"PENDING_APPROVAL");
        var http=new FixedHttpContext{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,s.HrPreparer.ToString()),new Claim(CompanyClaims.CompanyId,s.CompanyA.ToString())},"fixture"))}};var nav=new OfferNavigation(true,true,true,true);var scope=new CurrentCompanyContext(http);var security=new RecruitmentSecurity(db,nav,http,scope,new CompanyContextService(db));
        var type=new ReferenceType{TypeCode="REQUISITION_FIXTURE",Name="Fixture requisition state",IsActive=true};db.Add(type);await db.SaveChangesAsync();
        var state=new ReferenceValue{ReferenceTypeId=type.Id,ValueCode="PENDING_HR_REVIEW",ValueName="Pending HR review",IsActive=true};db.Add(state);await db.SaveChangesAsync();
        var req=new JobRequisition{CompanyId=s.CompanyA,PositionId=s.PositionId,RequisitionNo="REQ-FIX",StatusId=state.Id};db.Add(req);await db.SaveChangesAsync();
        db.Add(new RequisitionHrRoute{RequisitionId=req.Id,ReviewerUserId=s.HrPreparer,Stage="PENDING_HR"});await db.SaveChangesAsync();
        var links=await new RecruitmentPipelineService(db,nav,security).GetNeedsActionItemsAsync(http.HttpContext.User,s.CompanyA,"hr-manager");
        Assert.Contains(links,l=>l.ActionUrl==$"/Dashboard/hr-manager/recruitment-workflow/requisitions?id={req.Id}");
        Assert.Contains(links,l=>l.ActionUrl==$"/Dashboard/hr-manager/recruitment/job-offers?mode=view&id={offer.Id}");
    }
}
