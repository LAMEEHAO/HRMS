using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using HrmsLogin.Pages.Dashboard;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace HRMS.Tests;

// Every write here targets SqlServerFixture's disposable database. Mail is inspected
// in the encrypted outbox; no SMTP worker or real delivery service is started.
public sealed class RecruitmentArchiveAndReuseTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long seed = 1700000;
    private readonly IDataProtectionProvider protection = new EphemeralDataProtectionProvider();
    private sealed record Scenario(long Company, long User, long Position, Dictionary<string,long> Status);
    private async Task<Scenario> Seed(HrmsDbContext db)
    {
        var id=Interlocked.Add(ref seed,100);var now=DateTimeOffset.UtcNow;
        db.Companies.Add(new Company{Id=id,CompanyCode="A"+id,CompanyName="Archive test "+id,IsActive=true,Timezone="UTC"});
        db.Departments.Add(new Department{Id=id,CompanyId=id,DepartmentCode="TEST",DepartmentName="Test",IsActive=true});
        db.Positions.Add(new Position{Id=id,CompanyId=id,DepartmentId=id,PositionCode="TEST",PositionTitle="Test position",IsActive=true});
        db.Employees.Add(new Employee{Id=id,CompanyId=id,FullName="Test employee",IsActive=true});
        db.Users.Add(new UserAccount{Id=id,EmployeeId=id,Email="hr"+id+"@invalid.test",PasswordHash="unused",IsActive=true,CreatedAt=now});
        var type=await db.ReferenceTypes.SingleOrDefaultAsync(x=>x.TypeCode=="APPLICATION_STATUS");
        if(type==null){type=new(){TypeCode="APPLICATION_STATUS",Name="Application status",IsActive=true};db.Add(type);await db.SaveChangesAsync();}
        var statuses=new Dictionary<string,long>();var n=10;
        foreach(var code in new[]{"DRAFT","OPEN","CLOSED","CANCELLED","SUBMITTED","APPROVED","FULFILLED","REJECTED","WITHDRAWN","HIRED","INVITED","NEW","SCREENING","SHORTLISTED","COMPLETED","SCHEDULED","RESCHEDULED","ACCEPTED","EXPIRED","SENT","PENDING_APPROVAL","READY_FOR_INTERVIEW"})
        {
            var existing=await db.ReferenceValues.SingleOrDefaultAsync(x=>x.ReferenceTypeId==type.Id&&x.ValueCode==code);
            if(existing!=null){statuses[code]=existing.Id;continue;}
            statuses[code]=id+n++;db.ReferenceValues.Add(new ReferenceValue{Id=statuses[code],ReferenceTypeId=type.Id,ValueCode=code,ValueName=code,IsActive=true});
        }
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_application_numbers','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_application_numbers AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-TEST-'',NEXT VALUE FOR dbo.test_application_numbers)');
            """);
        return new(id,id,id,statuses);
    }
    private sealed class Navigation(bool delete=true,bool sensitive=true,string scope="COMPANY") : INavigationPermissionService
    {
        public bool IsDatabaseDriven=>true;
        public IReadOnlyList<string> SystemRoleCodes=>[];
        public bool IsSystemRoleCode(string? code)=>false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user,string? slug,CancellationToken ct=default)=>Task.FromResult<ModuleAccess?>(new(1,"TEST","Test",slug!,"Recruitment",true,true,delete,true,false,sensitive,scope));
        public Task<IReadOnlyDictionary<long,ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult<IReadOnlyDictionary<long,ModuleAccess>?>(null);
    }
    private (RecruitmentService Recruitment,RecruitmentArchiveService Archive) Services(HrmsDbContext db,Scenario s,bool delete=true,bool sensitive=true,string scope="COMPANY",bool reapply=true)
    {
        var http=new FixedContext{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier,s.User.ToString()),new Claim(CompanyClaims.CompanyId,s.Company.ToString()),new Claim(ClaimTypes.Role,"HR_MANAGER")],"test"))}};
        var company=new CurrentCompanyContext(http);var audit=new HrmsAuditWriter(db,http);var parameters=new SystemParameterService(db,company);
        var lifecycle=new EmployeeLifecycleService(db,audit,http,company,parameters);
        var security=new RecruitmentSecurity(db,new Navigation(delete,sensitive,scope),http,company,new CompanyContextService(db));
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["Recruitment:PublicBaseUrl"]="https://hrms.invalid.test",["Recruitment:AllowReapplication"]=reapply.ToString()}).Build();
        var settings=new RecruitmentSettings(db,config);var mail=new RecruitmentMessaging(db,protection,settings,templates:EmailTemplateTestSetup.Renderer(db));
        var personal=PersonalDataProtector.CreateForStandaloneVerifier(protection,new Environment());
        var recruitment=new RecruitmentService(db,lifecycle,audit,personal,null!,security,mail,settings);
        return (recruitment,new(db,security,recruitment,lifecycle,audit));
    }
    private sealed class FixedContext : IHttpContextAccessor { public HttpContext? HttpContext{get;set;} }
    private sealed class Environment : IWebHostEnvironment
    {
        public string EnvironmentName{get;set;}="Development";public string ApplicationName{get;set;}="HRMS.Tests";
        public string ContentRootPath{get;set;}=Path.GetTempPath();public string WebRootPath{get;set;}=Path.GetTempPath();
        public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();public IFileProvider WebRootFileProvider{get;set;}=new NullFileProvider();
    }
    private static string Version(object record)=>Convert.ToBase64String((byte[])record.GetType().GetProperty("RowVersion")!.GetValue(record)!);
    private static long Id(object record)=>(long)record.GetType().GetProperty("Id")!.GetValue(record)!;
    private static JobVacancy Vacancy(Scenario s,string code="OPEN")=>new(){CompanyId=s.Company,PositionId=s.Position,VacancyCode="VAC-"+Guid.NewGuid().ToString("N"),Title="Test vacancy",Openings=10,StatusId=s.Status[code],OpeningDate=DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),IsActive=true};
    private static RecruitmentInput Intake(string email)=>new(){FullName="Fresh candidate",PersonalEmail=email,MobileNo="0123456789",DataConsent=true,PrivacyNoticeVersion="RECRUITMENT_V1"};
    private static async Task<JobApplication> Application(HrmsDbContext db,Scenario s,JobVacancy v,string email,string status="INVITED")
    {
        var app=new JobApplication{AppliedCompanyId=s.Company,AppliedPositionId=s.Position,VacancyId=v.Id,ApplicationNo="APP-"+Guid.NewGuid().ToString("N"),StatusId=s.Status[status],ApplicationDate=DateTimeOffset.UtcNow};
        db.Add(app);await db.SaveChangesAsync();
        db.Add(new ApplicantPersonalDetail{ApplicationId=app.Id,FullName="Historical candidate",PersonalEmail=email,MobileNo="0123456789",Address="OLD PRIVATE ADDRESS"});
        await db.SaveChangesAsync();return app;
    }
    private async Task<string> Request(HrmsDbContext db,RecruitmentService service,JobVacancy v,string email)
    {
        var token=await service.CreatePublicVacancyTokenAsync(v.Id,protection,default);
        var continuation=await service.StartPublicApplicationAsync(token,Intake(email),protection,default);
        Assert.NotEmpty(continuation);
        Assert.False(await db.Set<RecruitmentEmailVerification>().AnyAsync(x=>x.CompanyId==v.CompanyId));
        Assert.False(await db.Set<RecruitmentEmail>().AnyAsync(x=>x.CompanyId==v.CompanyId&&x.TemplateCode=="VERIFY_APPLICATION"));
        return continuation;
    }

    private async Task<string> QuestionnaireToken(HrmsDbContext db,long application)
    {
        var row=await db.Set<RecruitmentEmail>().AsNoTracking().Where(e=>e.ApplicationId==application&&e.TemplateCode=="FILLUP").OrderByDescending(e=>e.Id).FirstAsync();
        var mail=JsonSerializer.Deserialize<RecruitmentMail>(protection.CreateProtector("Recruitment.Email.v1").Unprotect(row.Payload))!;
        return Regex.Match(mail.Body,@"token=([A-Za-z0-9_-]+)").Groups[1].Value;
    }

    [Fact]
    public async Task Questionnaire_preserves_application_and_legacy_draft_through_save_submit_correction_and_review()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);db.Add(v);await db.SaveChangesAsync();
        var app=await Application(db,s,v,"questionnaire"+s.Company+"@invalid.test","SHORTLISTED");
        app.ExpectedSalary=5000;app.NoticePeriodDays=30;
        var eduType=await db.ReferenceTypes.SingleOrDefaultAsync(x=>x.TypeCode=="EDUCATION_LEVEL");
        if(eduType==null){eduType=new(){TypeCode="EDUCATION_LEVEL",Name="Education level",IsActive=true};db.Add(eduType);await db.SaveChangesAsync();}
        var eduVal=await db.ReferenceValues.SingleOrDefaultAsync(x=>x.ReferenceTypeId==eduType.Id);
        if(eduVal==null){eduVal=new(){ReferenceTypeId=eduType.Id,ValueCode="DEGREE",ValueName="Degree",IsActive=true};db.Add(eduVal);await db.SaveChangesAsync();}
        var bankType=await db.ReferenceTypes.SingleOrDefaultAsync(x=>x.TypeCode=="BANK");
        if(bankType==null){bankType=new(){TypeCode="BANK",Name="Bank",IsActive=true};db.Add(bankType);await db.SaveChangesAsync();}
        var bankVal=await db.ReferenceValues.SingleOrDefaultAsync(x=>x.ReferenceTypeId==bankType.Id);
        if(bankVal==null){bankVal=new(){ReferenceTypeId=bankType.Id,ValueCode="MAYBANK",ValueName="Maybank",IsActive=true};db.Add(bankVal);await db.SaveChangesAsync();}
        var originalEducation=new ApplicantEducation{ApplicationId=app.Id,EducationLevelId=eduVal.Id,Institution="Original college"};
        var originalConsent=new ApplicantDeclaration{ApplicationId=app.Id,DataConsent=true,PrivacyNoticeVersion="RECRUITMENT_V1",SubmittedAt=DateTimeOffset.UtcNow.AddDays(-1)};
        var originalCv=new ApplicantDocument{ApplicationId=app.Id,FileObjectKey="original.pdf",Metadata="{\"kind\":\"CV\"}",UploadedAt=DateTimeOffset.UtcNow};
        db.AddRange(originalEducation,originalConsent,originalCv);await db.SaveChangesAsync();
        var consentTime=originalConsent.SubmittedAt;
        var service=Services(db,s).Recruitment;
        var formId=await service.InviteFillUpAsync(app.Id,Version(app),default);
        var token=await QuestionnaireToken(db,app.Id);
        var invitation=await db.Set<ApplicationInvitation>().SingleAsync(x=>x.ApplicationId==app.Id&&x.Purpose=="FILLUP");
        // An outstanding old draft is preserved, but never applied over the application.
        var legacy=new RecruitmentInput{FullName="Legacy draft name",PersonalEmail="questionnaire"+s.Company+"@invalid.test",Skills="Legacy skills preserved",PermanentAddress="Legacy draft address"};
        invitation.DraftCiphertext=protection.CreateProtector("Recruitment.CandidateDraft.v1").Protect(JsonSerializer.SerializeToUtf8Bytes(legacy));await db.SaveChangesAsync();
        var view=await service.CandidateViewAsync(token,protection,default);
        Assert.Equal("Historical candidate",view.ApplicationInput!.FullName);Assert.Equal("Legacy skills preserved",view.Input.Skills);
        Assert.False(view.Input.InformationDeclaration);Assert.NotNull(view.Input.PreInterview);
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>service.SubmitCandidateAsync(token,new(){RowVersion=view.Input.RowVersion},"submit",protection,null,default));
        var posted=new RecruitmentInput{RowVersion=view.Input.RowVersion,PreInterview=PreInterviewQuestionnaireTests.Answers(),InformationDeclaration=true,DataConsent=true,
            FullName="Updated candidate",PersonalEmail="updated"+s.Company+"@invalid.test",MobileNo="+60123456789",
            Address="Updated Address",IdentityNumber="900101-14-1234",DateOfBirth=new DateOnly(1990,1,1),
            BankId=bankVal.Id,BankAccountNumber="1234567890",
            EmergencyContacts=[new(){ContactName="Emerg",ContactNo="+60123456780"}],
            TechnicalRatings=new(){Programming=8,DatabaseProgramming=7,MobileAppProgramming=6,CrystalReportDesign=5,OvertimeTolerance=8},
            Skills="Legacy skills preserved",PermanentAddress="Legacy draft address",ExpectedSalary=5000,
            Education=[new(){Id=originalEducation.Id,EducationLevelId=originalEducation.EducationLevelId,Institution=originalEducation.Institution}]};
        await service.SubmitCandidateAsync(token,posted,"draft",protection,null,default);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.SubmitCandidateAsync(token,posted,"draft",protection,null,default));
        view=await service.CandidateViewAsync(token,protection,default);
        Assert.Equal("Legacy draft address",view.Input.PermanentAddress);
        await service.SubmitCandidateAsync(token,view.Input,"submit",protection,null,default);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.CandidateViewAsync(token,protection,default));
        var personal=await db.Set<ApplicantPersonalDetail>().AsNoTracking().SingleAsync(p=>p.ApplicationId==app.Id);
        Assert.Equal("Updated candidate",personal.FullName);Assert.Equal("Updated Address",personal.Address);
        Assert.Equal(5000,(await db.Set<JobApplication>().AsNoTracking().SingleAsync(a=>a.Id==app.Id)).ExpectedSalary);
        Assert.Null((await db.Set<ApplicantEducation>().AsNoTracking().SingleAsync(e=>e.Id==originalEducation.Id)).DeletedAt);
        Assert.Equal(1,await db.Set<ApplicantDocument>().CountAsync(d=>d.ApplicationId==app.Id));
        var consent=await db.Set<ApplicantDeclaration>().AsNoTracking().SingleAsync(d=>d.ApplicationId==app.Id);
        Assert.Equal("RECRUITMENT_FILLUP_V1",consent.PrivacyNoticeVersion);
        var first=await db.Set<ApplicantFillUpSubmission>().AsNoTracking().SingleAsync(x=>x.FillUpFormId==formId);
        var originalBytes=first.ProtectedPayload.ToArray();
        var snapshot=JsonSerializer.Deserialize<RecruitmentInput>(protection.CreateProtector("Recruitment.FillUpSubmission.v1").Unprotect(first.ProtectedPayload))!;
        Assert.Equal("Legacy skills preserved",snapshot.Skills);Assert.NotNull(snapshot.PreInterview);
        var form=await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleAsync(f=>f.Id==formId);
        await service.UpdateFillUpAsync(new(){FormId=formId,RowVersion=Version(form),Action="CORRECTION",Reason="Give a more specific example."},default);
        token=await QuestionnaireToken(db,app.Id);view=await service.CandidateViewAsync(token,protection,default);
        Assert.Equal("Investigated and resolved a problem",view.Input.PreInterview!.ProblemSolving);
        view.Input.PreInterview.ProblemSolving="Updated example";view.Input.InformationDeclaration=true;
        await service.SubmitCandidateAsync(token,view.Input,"submit",protection,null,default);
        Assert.Equal(2,await db.Set<ApplicantFillUpSubmission>().CountAsync(x=>x.FillUpFormId==formId));
        Assert.Equal(originalBytes,(await db.Set<ApplicantFillUpSubmission>().AsNoTracking().SingleAsync(x=>x.Id==first.Id)).ProtectedPayload);
        form=await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleAsync(f=>f.Id==formId);
        await service.UpdateFillUpAsync(new(){FormId=formId,RowVersion=Version(form),Action="READY"},default);
        Assert.Equal(s.Status["READY_FOR_INTERVIEW"],(await db.Set<JobApplication>().AsNoTracking().SingleAsync(a=>a.Id==app.Id)).StatusId);
    }

    [Theory]
    [InlineData("requisitions")][InlineData("job-vacancies")][InlineData("candidates-applicants")]
    [InlineData("employee-fill-up-forms")][InlineData("interviews")][InlineData("job-offers")]
    public async Task AllSixSectionsArchiveRestoreWithoutDeletionOrStatusChanges(string section)
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s,"CLOSED");db.Add(v);await db.SaveChangesAsync();
        var app=await Application(db,s,v,"archive"+s.Company+"@invalid.test","REJECTED");
        object record=section switch{
            "requisitions"=>new JobRequisition{CompanyId=s.Company,PositionId=s.Position,DepartmentId=s.Company,RequisitionNo="REQ-"+s.Company,StatusId=s.Status["DRAFT"]},
            "job-vacancies"=>v,"candidates-applicants"=>app,
            "employee-fill-up-forms"=>new ApplicantFillUpForm{ApplicationId=app.Id,Status="READY_FOR_INTERVIEW"},
            "interviews"=>new ApplicationInterview{ApplicationId=app.Id,StatusId=s.Status["CANCELLED"],RoundNo=1},
            _=>new JobOffer{ApplicationId=app.Id,OfferNo="OFF-"+s.Company,StatusId=s.Status["DRAFT"]}};
        if(section is not ("job-vacancies" or "candidates-applicants")){db.Add(record);await db.SaveChangesAsync();}
        var status=record.GetType().GetProperty("StatusId")?.GetValue(record);
        var archive=Services(db,s).Archive;
        Assert.Equal(1,await archive.ChangeAsync(section,[new(Id(record),Version(record))],false,"Completed test record",default));
        db.ChangeTracker.Clear();var archived=await archive.GetAsync(section,Id(record),default);
        Assert.NotNull(archived.ArchivedAt);Assert.Equal(s.User,archived.ArchivedBy);Assert.Equal("Completed test record",archived.ArchiveReason);
        Assert.Null(archived.GetType().GetProperty("DeletedAt")!.GetValue(archived));
        Assert.Equal(status,archived.GetType().GetProperty("StatusId")?.GetValue(archived));
        Assert.True(await db.Employees.AnyAsync(e=>e.Id==s.Company&&e.IsActive&&e.DeletedAt==null));
        await archive.ChangeAsync(section,[new(Id(archived),Version(archived))],true,"Restore for review",default);
        db.ChangeTracker.Clear();Assert.Null((await archive.GetAsync(section,Id(record),default)).ArchivedAt);
        Assert.Equal(2,await db.AuditLogs.CountAsync(x=>x.CompanyId==s.Company&&x.EntityType=="Recruitment archive"));
    }

    [Theory]
    [InlineData("SUBMITTED")][InlineData("SCREENING")][InlineData("SCHEDULED")][InlineData("SENT")]
    public async Task LiveApprovalApplicationInterviewOfferCannotBeArchived(string code)
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);db.Add(v);await db.SaveChangesAsync();
        var app=await Application(db,s,v,"block"+s.Company+"@invalid.test","SCREENING");
        IRecruitmentArchivable record=code switch{
            "SUBMITTED"=>new JobRequisition{CompanyId=s.Company,RequisitionNo="REQ-"+s.Company,StatusId=s.Status[code]},
            "SCREENING"=>app,"SCHEDULED"=>new ApplicationInterview{ApplicationId=app.Id,RoundNo=1,StatusId=s.Status[code]},
            _=>new JobOffer{ApplicationId=app.Id,OfferNo="OFF-"+s.Company,StatusId=s.Status[code]}};
        if(code!="SCREENING"){db.Add(record);await db.SaveChangesAsync();}
        Assert.False((await Services(db,s).Archive.EligibilityAsync(record,default)).Allowed);
    }

    [Fact]
    public async Task BulkIsAtomicAndRejectsStaleCrossCompanyAndMissingGrants()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var foreign=await Seed(db);
        var v=Vacancy(s,"CLOSED");var open=Vacancy(s);var other=Vacancy(foreign,"CLOSED");db.AddRange(v,open,other);await db.SaveChangesAsync();
        var archive=Services(db,s).Archive;
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>archive.ChangeAsync("job-vacancies",[new(v.Id,Version(v)),new(open.Id,Version(open))],false,"Bulk test records",default));
        db.ChangeTracker.Clear();Assert.Null((await archive.GetAsync("job-vacancies",v.Id,default)).ArchivedAt);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>archive.ChangeAsync("job-vacancies",[new(other.Id,Version(other))],false,"Cross company",default));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Services(db,s,delete:false).Archive.ChangeAsync("job-vacancies",[new(v.Id,Version(v))],false,"Read only user",default));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Services(db,s,scope:"SELF").Archive.ChangeAsync("job-vacancies",[new(v.Id,Version(v))],false,"Self scope denied",default));
        var stale=Version(v);await archive.ChangeAsync("job-vacancies",[new(v.Id,stale)],false,"Archive once",default);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>archive.ChangeAsync("job-vacancies",[new(v.Id,stale)],true,"Stale restore",default));
    }

    [Fact]
    public async Task ArchiveKeepsDocumentsAndHiredHeadcountAndRevokesPrivateLinks()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s,"CLOSED");db.Add(v);await db.SaveChangesAsync();
        var app=await Application(db,s,v,"hired"+s.Company+"@invalid.test","HIRED");app.ConvertedEmployeeId=s.Company;
        db.Add(new ApplicantDocument{ApplicationId=app.Id,FileObjectKey="private-storage-key",Metadata="CV",UploadedAt=DateTimeOffset.UtcNow});
        var token=new string('a',43);db.Add(new ApplicationInvitation{ApplicationId=app.Id,Purpose="APPLICATION",TokenHash=RecruitmentMessaging.Hash(token),ExpiresAt=DateTimeOffset.UtcNow.AddDays(1)});await db.SaveChangesAsync();
        var services=Services(db,s);await services.Archive.ChangeAsync("candidates-applicants",[new(app.Id,Version(app))],false,"Hiring completed",default);
        Assert.Equal(1,await db.Set<ApplicantDocument>().CountAsync(x=>x.ApplicationId==app.Id&&x.DeletedAt==null));
        Assert.Equal(1,await db.Set<JobApplication>().CountAsync(x=>x.VacancyId==v.Id&&x.ConvertedEmployeeId!=null&&x.DeletedAt==null));
        Assert.NotNull((await db.Set<ApplicationInvitation>().SingleAsync(x=>x.ApplicationId==app.Id)).RevokedAt);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>services.Recruitment.CandidateViewAsync(token,protection,default));
        db.ChangeTracker.Clear();app=await db.Set<JobApplication>().SingleAsync(x=>x.Id==app.Id);
        await services.Archive.ChangeAsync("candidates-applicants",[new(app.Id,Version(app))],true,"Read retained records",default);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>services.Recruitment.CandidateViewAsync(token,protection,default));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Services(db,s,sensitive:false).Archive.ChangeAsync("candidates-applicants",[new(app.Id,Version(app))],false,"No sensitive grant",default));
    }

    [Fact]
    public async Task PublicApplicationContinuesDirectlyWithoutVerificationOrOldProfileExposure()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);db.Add(v);await db.SaveChangesAsync();
        var service=Services(db,s).Recruitment;var token=await Request(db,service,v,"new"+s.Company+"@invalid.test");
        var app=await db.Set<JobApplication>().SingleAsync(x=>x.AppliedCompanyId==s.Company);
        Assert.NotNull(app.CandidateIdentityId);
        Assert.Null((await db.Set<RecruitmentCandidateIdentity>().SingleAsync(x=>x.Id==app.CandidateIdentityId)).EmailVerifiedAt);
        var view=await service.CandidateViewAsync(token,protection,default);
        Assert.Equal("Fresh candidate",view.Input.FullName);Assert.Equal("APPLICATION",view.Purpose);
        Assert.Equal(s.Status["INVITED"],app.StatusId);
        Assert.Equal(1,await db.Set<ApplicationInvitation>().CountAsync(x=>x.ApplicationId==app.Id));
    }

    [Theory]
    [InlineData("INVITED",false)][InlineData("NEW",false)][InlineData("SCREENING",false)]
    [InlineData("REJECTED",false)][InlineData("WITHDRAWN",true)][InlineData("HIRED",true)]
    public async Task SameVacancyEmailIsBlockedForEveryStatusIncludingArchivedRecords(string status,bool archived)
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);db.Add(v);await db.SaveChangesAsync();
        var email="duplicate"+s.Company+"@invalid.test";var old=await Application(db,s,v,email,status);
        if(archived){old.ArchivedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync();}
        var service=Services(db,s).Recruitment;var publicToken=await service.CreatePublicVacancyTokenAsync(v.Id,protection,default);
        var input=Intake("  "+email.ToUpperInvariant()+"  ");input.MobileNo="0198765432";
        var error=await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>service.StartPublicApplicationAsync(publicToken,input,protection,default));
        Assert.Equal("Input.PersonalEmail",error.Field);Assert.Contains("already been used",error.Message);
        Assert.Equal(1,await db.Set<JobApplication>().CountAsync(x=>x.AppliedCompanyId==s.Company));
        Assert.Equal("OLD PRIVATE ADDRESS",(await db.Set<ApplicantPersonalDetail>().SingleAsync(x=>x.ApplicationId==old.Id)).Address);
        Assert.False(await db.Set<ApplicationInvitation>().AnyAsync(x=>x.ApplicationId==old.Id));
    }

    [Fact]
    public async Task HeadcountAllowsDifferentApplicantsNotDuplicateEmails()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);v.Openings=1;db.Add(v);await db.SaveChangesAsync();
        var service=Services(db,s).Recruitment;var publicToken=await service.CreatePublicVacancyTokenAsync(v.Id,protection,default);
        await service.StartPublicApplicationAsync(publicToken,Intake("first"+s.Company+"@invalid.test"),protection,default);
        var second=Intake("second"+s.Company+"@invalid.test");second.MobileNo="0198765432";
        await service.StartPublicApplicationAsync(publicToken,second,protection,default);
        Assert.Equal(2,await db.Set<JobApplication>().CountAsync(x=>x.AppliedCompanyId==s.Company));
        v=await db.Set<JobVacancy>().SingleAsync(x=>x.Id==v.Id);v.Openings=20;await db.SaveChangesAsync();
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>service.StartPublicApplicationAsync(publicToken,second,protection,default));
        Assert.Equal(2,await db.Set<JobApplication>().CountAsync(x=>x.AppliedCompanyId==s.Company));
    }

    [Fact]
    public async Task OriginalPrivateLinkResumesDraftButPublicDuplicateCannotRecoverIt()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);db.Add(v);await db.SaveChangesAsync();
        var service=Services(db,s).Recruitment;var email="draft"+s.Company+"@invalid.test";
        var token=await Request(db,service,v,email);var view=await service.CandidateViewAsync(token,protection,default);
        view.Input.CoverNote="Saved private draft";await service.SubmitCandidateAsync(token,view.Input,"draft",protection,null,default);
        Assert.Equal("Saved private draft",(await service.CandidateViewAsync(token,protection,default)).Input.CoverNote);
        var publicToken=await service.CreatePublicVacancyTokenAsync(v.Id,protection,default);
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>service.StartPublicApplicationAsync(publicToken,Intake(email),protection,default));
        view=await service.CandidateViewAsync(token,protection,default);view.Input.PersonalEmail="attacker@invalid.test";
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.SubmitCandidateAsync(token,view.Input,"draft",protection,null,default));
    }

    [Fact]
    public async Task DifferentVacanciesAndCompaniesReuseEmailWithoutSharingProfiles()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var other=await Seed(db);var v=Vacancy(s);var second=Vacancy(s);var foreign=Vacancy(other);
        db.AddRange(v,second,foreign);await db.SaveChangesAsync();
        var email="shared"+s.Company+"@invalid.test";var first=await Application(db,s,v,email,"SCREENING");
        var service=Services(db,s).Recruitment;var next=await Request(db,service,second,email);
        Assert.Null((await service.CandidateViewAsync(next,protection,default)).Input.Address);
        // The signed vacancy decides the company, never the signed-in HR cookie.
        var foreignToken=await Services(db,other).Recruitment.CreatePublicVacancyTokenAsync(foreign.Id,protection,default);
        next=await service.StartPublicApplicationAsync(foreignToken,Intake(email),protection,default);
        Assert.NotEmpty(next);
        Assert.Equal(other.Company,(await db.Set<JobApplication>().SingleAsync(x=>x.AppliedCompanyId==other.Company)).AppliedCompanyId);
        Assert.Equal(2,await db.Set<JobApplication>().CountAsync(x=>x.AppliedCompanyId==s.Company));
        Assert.Equal(2,await db.Set<RecruitmentCandidateIdentity>().CountAsync(x=>x.NormalizedEmail==RecruitmentRules.Email(email)));
        Assert.Null((await db.Set<JobApplication>().SingleAsync(x=>x.Id==first.Id)).CandidateIdentityId);
        Assert.Equal("OLD PRIVATE ADDRESS",(await db.Set<ApplicantPersonalDetail>().SingleAsync(x=>x.ApplicationId==first.Id)).Address);
    }

    [Theory]
    [InlineData("CLOSED")][InlineData("CANCELLED")][InlineData("archived")][InlineData("future")][InlineData("expired")]
    public async Task UnavailableVacancyCreatesNothing(string mode)
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);db.Add(v);await db.SaveChangesAsync();
        var service=Services(db,s).Recruitment;var token=await service.CreatePublicVacancyTokenAsync(v.Id,protection,default);
        if(mode=="archived")v.ArchivedAt=DateTimeOffset.UtcNow;
        else if(mode=="future")v.OpeningDate=DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));
        else if(mode=="expired")v.ClosingDate=DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        else v.StatusId=s.Status[mode];
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.StartPublicApplicationAsync(token,Intake("closed"+s.Company+"@invalid.test"),protection,default));
        Assert.False(await db.Set<JobApplication>().AnyAsync(x=>x.AppliedCompanyId==s.Company));
    }

    [Fact]
    public async Task AmbiguousLegacyApplicationsAreNotExposedMergedOrOverwritten()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);db.Add(v);await db.SaveChangesAsync();var email="legacy"+s.Company+"@invalid.test";
        await Application(db,s,v,email);await Application(db,s,v,email);
        var service=Services(db,s).Recruitment;var token=await service.CreatePublicVacancyTokenAsync(v.Id,protection,default);
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>service.StartPublicApplicationAsync(token,Intake(email),protection,default));
        Assert.Equal(2,await db.Set<JobApplication>().CountAsync(x=>x.AppliedCompanyId==s.Company));
        Assert.False(await db.Set<JobApplication>().AnyAsync(x=>x.AppliedCompanyId==s.Company&&x.CandidateIdentityId!=null));
    }

    [Fact]
    public async Task ConcurrentDirectApplicationsAllowOnlyOneForSameVacancyEmail()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);db.Add(v);await db.SaveChangesAsync();
        var service=Services(db,s).Recruitment;var token=await service.CreatePublicVacancyTokenAsync(v.Id,protection,default);var email="race"+s.Company+"@invalid.test";
        async Task<bool> Start()
        {
            await using var context=fixture.NewContext();
            try{await Services(context,s).Recruitment.StartPublicApplicationAsync(token,Intake(email),protection,default);return true;}
            catch(RecruitmentFieldRuleException){return false;}
        }
        var results=await Task.WhenAll(Start(),Start());
        Assert.Single(results,x=>x);Assert.Single(results,x=>!x);
        Assert.Equal(1,await db.Set<JobApplication>().CountAsync(x=>x.AppliedCompanyId==s.Company));
        Assert.Equal(1,await db.Set<ApplicationInvitation>().CountAsync(x=>db.Set<JobApplication>().Any(a=>a.Id==x.ApplicationId&&a.AppliedCompanyId==s.Company)));
    }

    [Fact]
    public async Task DirectCandidateWithCvCanSubmitOnceAndEnterScreeningQueue()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);db.Add(v);await db.SaveChangesAsync();
        var service=Services(db,s).Recruitment;var token=await Request(db,service,v,"submit"+s.Company+"@invalid.test");
        var view=await service.CandidateViewAsync(token,protection,default);var app=await db.Set<JobApplication>().SingleAsync(x=>x.AppliedCompanyId==s.Company);
        db.Add(new ApplicantDocument{ApplicationId=app.Id,FileObjectKey="isolated-test-cv",Metadata="CV"});await db.SaveChangesAsync();
        Assert.True(await service.SubmitCandidateAsync(token,view.Input,"submit",protection,null,default));
        db.ChangeTracker.Clear();app=await db.Set<JobApplication>().SingleAsync(x=>x.Id==app.Id);Assert.Equal(s.Status["NEW"],app.StatusId);
        Assert.True(await db.Set<RecruitmentEmail>().AnyAsync(x=>x.ApplicationId==app.Id&&x.TemplateCode=="APPLICATION_RECEIVED"));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.SubmitCandidateAsync(token,view.Input,"submit",protection,null,default));
    }

    [Fact]
    public async Task ApplicationPreviewUsesSeparateProtectedTokenAndCannotStartApplication()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);db.Add(v);await db.SaveChangesAsync();
        var service=Services(db,s).Recruitment;
        var preview=await service.CreatePublicVacancyPreviewTokenAsync(v.Id,protection,default);
        var live=await service.CreatePublicVacancyTokenAsync(v.Id,protection,default);
        Assert.NotEqual(live,preview);Assert.True((await service.PublicVacancyAsync(preview,protection,default)).IsPreview);
        Assert.False((await service.PublicVacancyAsync(live,protection,default)).IsPreview);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.StartPublicApplicationAsync(preview,Intake("preview"+s.Company+"@invalid.test"),protection,default));
        Assert.False(await db.Set<JobApplication>().AnyAsync(x=>x.AppliedCompanyId==s.Company));
    }

    [Fact]
    public async Task MissingInterviewerFeedbackBlocksArchiveEvenAfterApplicationClosure()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s);db.Add(v);await db.SaveChangesAsync();var app=await Application(db,s,v,"feedback"+s.Company+"@invalid.test","REJECTED");
        var interview=new ApplicationInterview{ApplicationId=app.Id,RoundNo=1,StatusId=s.Status["COMPLETED"]};db.Add(interview);await db.SaveChangesAsync();
        db.Add(new ApplicationInterviewer{InterviewId=interview.Id,InterviewerEmployeeId=s.Company,InterviewerUserId=s.User});await db.SaveChangesAsync();
        Assert.False((await Services(db,s).Archive.EligibilityAsync(interview,default)).Allowed);
        v.StatusId=s.Status["CLOSED"];await db.SaveChangesAsync();
        Assert.False((await Services(db,s).Archive.EligibilityAsync(app,default)).Allowed);
        Assert.False((await Services(db,s).Archive.EligibilityAsync(v,default)).Allowed);
    }

    [Fact]
    public async Task RestoreRetainsAnEncryptedAuditReasonAndArchivedRecordsCannotBeEdited()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s,"CLOSED");db.Add(v);await db.SaveChangesAsync();var services=Services(db,s);
        await services.Archive.ChangeAsync("job-vacancies",[new(v.Id,Version(v))],false,"Archive explanation",default);
        db.ChangeTracker.Clear();v=await db.Set<JobVacancy>().SingleAsync(x=>x.Id==v.Id);
        Assert.Throws<EmployeeRuleException>(()=>services.Recruitment.Version(v,Version(v)));
        await services.Archive.ChangeAsync("job-vacancies",[new(v.Id,Version(v))],true,"Restore explanation",default);
        var audit=await db.AuditLogs.Where(x=>x.CompanyId==s.Company&&x.EntityType=="Recruitment archive").OrderByDescending(x=>x.Id).FirstAsync();
        Assert.DoesNotContain("Restore explanation",audit.MetadataJson!);
        using var json=JsonDocument.Parse(audit.MetadataJson!);var bytes=Convert.FromBase64String(json.RootElement.GetProperty("protectedReason").GetString()!);
        Assert.Equal("Restore explanation",PersonalDataProtector.CreateForStandaloneVerifier(protection,new Environment()).DecryptForAuthorizedView(bytes));
    }

    private sealed class Documents(byte[] bytes) : IRecruitmentFileStorage
    {
        public Task<StoredRecruitmentFile> StoreAsync(IFormFile file,CancellationToken ct)=>throw new NotSupportedException();
        public Stream Read(string key)=>new MemoryStream(bytes);
        public Task<bool> ScanAsync(string key,CancellationToken ct)=>Task.FromResult(true);
        public void RemoveUncommitted(string key)=>throw new NotSupportedException();
        public bool Exists(string key)=>true;
    }
    [Fact]
    public async Task ArchivedApplicationDocumentsRemainDownloadableOnlyWithExistingPermissions()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s,"CLOSED");v.ArchivedAt=DateTimeOffset.UtcNow;db.Add(v);await db.SaveChangesAsync();
        var app=await Application(db,s,v,"document"+s.Company+"@invalid.test","REJECTED");app.ArchivedAt=DateTimeOffset.UtcNow;
        var bytes="%PDF-1.4 isolated archive test"u8.ToArray();
        var doc=new ApplicantDocument{ApplicationId=app.Id,FileObjectKey="archived-file",Checksum=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),
            Metadata=JsonSerializer.Serialize(new{kind="CV",fileName="cv.pdf",contentType="application/pdf"})};db.Add(doc);await db.SaveChangesAsync();
        var http=new FixedContext{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier,s.User.ToString()),new Claim(CompanyClaims.CompanyId,s.Company.ToString())],"test"))}};
        var company=new CurrentCompanyContext(http);var audit=new HrmsAuditWriter(db,http);var lifecycle=new EmployeeLifecycleService(db,audit,http,company,new SystemParameterService(db,company));
        RecruitmentDocumentModel Page(bool sensitive)
        {
            var nav=new Navigation(sensitive:sensitive);var security=new RecruitmentSecurity(db,nav,http,company,new CompanyContextService(db));
            return new(db,security,nav,new Documents(bytes),audit,lifecycle){PageContext=new PageContext{HttpContext=http.HttpContext}};
        }
        var download=Assert.IsType<FileContentResult>(await Page(true).OnGetAsync(doc.Id,default));
        Assert.Equal(bytes,download.FileContents);Assert.Equal("cv.pdf",download.FileDownloadName);Assert.Equal("application/pdf",download.ContentType);
        Assert.IsType<ForbidResult>(await Page(false).OnGetAsync(doc.Id,default));
        Assert.NotNull((await db.Set<JobApplication>().SingleAsync(x=>x.Id==app.Id)).ArchivedAt);
    }

    [Fact]
    public async Task EmployeeFillUpPreviewToken_GeneratesPreviewAndBlocksCandidateSubmission()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var v=Vacancy(s,"OPEN");db.Add(v);await db.SaveChangesAsync();
        var app=await Application(db,s,v,"preview"+s.Company+"@invalid.test","SHORTLISTED");
        var services=Services(db,s);

        // 1. Preview for candidate/applicant before invitation has been sent
        var appToken=await services.Recruitment.CreateFillUpPreviewTokenForApplicationAsync(app.Id,protection,default);
        Assert.NotNull(appToken);
        var previewView=await services.Recruitment.CandidateViewAsync(appToken,protection,default);
        Assert.True(previewView.IsPreview);
        Assert.Equal("FILLUP",previewView.Purpose);
        Assert.Equal("Historical candidate",previewView.Name);

        // Submissions through preview token must be blocked
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>services.Recruitment.SubmitCandidateAsync(appToken,previewView.Input,"submit",protection,null,default));

        // 2. Preview after invitation has been issued (with ApplicantFillUpForm)
        var formId=await services.Recruitment.InviteFillUpAsync(app.Id,Version(app),default);
        var formToken=await services.Recruitment.CreateFillUpPreviewTokenAsync(formId,protection,default);
        Assert.NotNull(formToken);
        var formView=await services.Recruitment.CandidateViewAsync(formToken,protection,default);
        Assert.True(formView.IsPreview);
        Assert.Equal("FILLUP",formView.Purpose);
        Assert.Equal("FILLUP_INVITED",formView.WorkflowStatus);

        // Also test creating token by application id when form exists
        var appTokenAfterInvite=await services.Recruitment.CreateFillUpPreviewTokenForApplicationAsync(app.Id,protection,default);
        var appViewAfterInvite=await services.Recruitment.CandidateViewAsync(appTokenAfterInvite,protection,default);
        Assert.True(appViewAfterInvite.IsPreview);
        Assert.Equal("FILLUP_INVITED",appViewAfterInvite.WorkflowStatus);

        // Sensitive access required
        var nonSensitiveServices=Services(db,s,sensitive:false);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>nonSensitiveServices.Recruitment.CreateFillUpPreviewTokenAsync(formId,protection,default));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>nonSensitiveServices.Recruitment.CreateFillUpPreviewTokenForApplicationAsync(app.Id,protection,default));
    }

    [Fact]
    public async Task ResendInterviewBookingInvitation_PersistsEmailAndSupportsResend()
    {
        await using var db = fixture.NewContext();
        var s = await Seed(db);
        var v = Vacancy(s, "OPEN"); db.Add(v); await db.SaveChangesAsync();
        var candidateEmail = "booking" + s.Company + "@invalid.test";
        var app = await Application(db, s, v, candidateEmail, "READY_FOR_INTERVIEW");
        var intType = await db.ReferenceTypes.SingleOrDefaultAsync(x => x.TypeCode == "INTERVIEW_STATUS");
        if (intType == null) { intType = new() { TypeCode = "INTERVIEW_STATUS", Name = "Interview status", IsActive = true }; db.Add(intType); await db.SaveChangesAsync(); }
        var pendingStatus = await db.ReferenceValues.SingleOrDefaultAsync(x => x.ReferenceTypeId == intType.Id && x.ValueCode == "PENDING_SLOT_SELECTION");
        if (pendingStatus == null) { pendingStatus = new() { ReferenceTypeId = intType.Id, ValueCode = "PENDING_SLOT_SELECTION", ValueName = "Pending Slot Selection", IsActive = true }; db.Add(pendingStatus); await db.SaveChangesAsync(); }

        var interview = new ApplicationInterview
        {
            ApplicationId = app.Id,
            RoundNo = 1,
            StatusId = pendingStatus.Id,
            ScheduledStart = DateTimeOffset.UtcNow.AddDays(7),
            ScheduledEnd = DateTimeOffset.UtcNow.AddDays(7).AddMinutes(30)
        };
        db.Add(interview);
        await db.SaveChangesAsync();

        var services = Services(db, s);
        var token = await services.Recruitment.CreateInterviewBookingTokenAsync(interview.Id, protection, default);
        var bookingUrl = "https://hrms.invalid.test/Recruitment/InterviewSchedule?token=" + token;

        // 1. First send: email should be persisted in email_outbox table
        await services.Recruitment.ResendInterviewBookingInvitationAsync(interview.Id, bookingUrl, default);

        var queuedList = await db.Set<RecruitmentEmail>()
            .Where(e => e.ApplicationId == app.Id && e.TemplateCode == "INTERVIEW_INVITATION")
            .ToListAsync();
        Assert.Single(queuedList);
        Assert.Equal("PENDING", queuedList[0].Status);

        // 2. Resend: previous pending email is cancelled and a new one is queued
        await services.Recruitment.ResendInterviewBookingInvitationAsync(interview.Id, bookingUrl, default);

        var updatedList = await db.Set<RecruitmentEmail>()
            .Where(e => e.ApplicationId == app.Id && e.TemplateCode == "INTERVIEW_INVITATION")
            .OrderBy(e => e.Id)
            .ToListAsync();
        Assert.Equal(2, updatedList.Count);
        Assert.Equal("CANCELLED", updatedList[0].Status);
        Assert.Equal("PENDING", updatedList[1].Status);
    }
}
