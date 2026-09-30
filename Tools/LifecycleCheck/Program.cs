using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

var root=Path.GetFullPath(args.FirstOrDefault()??Directory.GetCurrentDirectory());
var config=new ConfigurationBuilder().SetBasePath(root).AddJsonFile("appsettings.json").AddUserSecrets("hqhrms-local-development").AddEnvironmentVariables().Build();
await using var db=new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseSqlServer(config.GetConnectionString("HRMS")).Options);
if(args.Length>1){await HttpChecks.Run(db,root,args[1]);return;}
var testKeys=Directory.CreateTempSubdirectory("hrms-lifecycle-check-").FullName;
var env=new TestEnvironment { ContentRootPath=testKeys };
var actor=await db.Users.Where(u=>u.IsActive&&u.DeletedAt==null).Select(u=>u.Id).FirstAsync();
var companyId=await db.Companies.Where(c=>c.IsActive&&c.DeletedAt==null).Select(c=>c.Id).FirstAsync();
var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,actor.ToString()),new Claim("company_id",companyId.ToString())},"test"))}};
var company=new CurrentCompanyContext(http);
var parameters=new SystemParameterService(db,company);
await parameters.GetRuntimeValuesAsync();
var lifecycle=new EmployeeLifecycleService(db,new HrmsAuditWriter(db,http),http,company,parameters);
var protection=new PersonalDataProtector(DataProtectionProvider.Create(new DirectoryInfo(testKeys)),env);
var recruitment=new RecruitmentService(db,lifecycle,new HrmsAuditWriter(db,http),protection,parameters);
var ct=CancellationToken.None;
void Assert(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
async Task Reject(Func<Task> action,string message){try{await action();}catch(EmployeeRuleException){Console.WriteLine("PASS "+message);return;}throw new Exception("Expected rejection: "+message);}
foreach(var type in new[]{typeof(JobVacancy),typeof(JobApplication),typeof(JobOffer),typeof(OnboardingCase),typeof(ApplicantPersonalDetail),typeof(ApplicantStatutoryInfo),typeof(ApplicantDeclaration),typeof(ApplicantEducation),typeof(ApplicantEmploymentHistory),typeof(ApplicantReference),typeof(ApplicationInterview),typeof(EmployeeEducation),typeof(EmployeeEmploymentHistory),typeof(EmployeeSalaryHistory),typeof(EmployeeExit),typeof(EmployeeChangeHistory)})
{
    var table=db.Model.FindEntityType(type)!.GetTableName();
    var cols=db.Model.FindEntityType(type)!.GetProperties().Select(p=>"["+p.GetColumnName()+"]");
#pragma warning disable EF1002 // Identifiers come exclusively from the application's EF model, never user input.
    await db.Database.ExecuteSqlRawAsync($"SELECT TOP(0) {string.Join(',',cols)} FROM dbo.[{table}]");
#pragma warning restore EF1002
    Console.WriteLine("PASS model mapping "+type.Name);
}
var before=await db.Employees.CountAsync();
await using(var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
{
    try
    {
        var position=await db.Positions.Include(p=>p.Department).FirstAsync(p=>p.CompanyId==companyId&&p.IsActive&&p.DeletedAt==null&&p.Department.IsActive);
        var branch=position.Department.BranchId??await db.BranchSites.Where(b=>b.CompanyId==companyId&&b.IsActive&&b.DeletedAt==null).Select(b=>b.Id).FirstAsync();
        var superior=await db.Employees.Where(e=>e.CompanyId==companyId&&e.IsActive&&e.DeletedAt==null).Select(e=>e.Id).FirstAsync();
        var vacancy=await recruitment.SaveAsync("job-vacancies",new(){Title="ROLLBACK TEST VACANCY",PositionId=position.Id,Openings=1,OpeningDate=EmployeeLifecycleService.Today.AddDays(-20),Status="OPEN"},ct);
        var applicationsBefore=await db.Set<JobApplication>().CountAsync();
        await Reject(async()=>{await recruitment.SaveAsync("candidates-applicants",new(){VacancyId=vacancy,FullName="Invalid education",PersonalEmail="test@example.invalid",DataConsent=true,PrivacyNoticeVersion="test",Status="NEW",Education=[new(){Institution="Invalid",EducationLevelId=-1}]},ct);},"failed multi-record application rejected");
        Assert(await db.Set<JobApplication>().CountAsync()==applicationsBefore,"partial application writes rolled back");
        var educationLevel=await db.ReferenceValues.Where(r=>r.ReferenceType.TypeCode=="EDUCATION_LEVEL"&&r.IsActive&&r.DeletedAt==null&&(r.CompanyId==null||r.CompanyId==companyId)).Select(r=>r.Id).FirstAsync();
        var application=await recruitment.SaveAsync("candidates-applicants",new(){VacancyId=vacancy,FullName="Rollback Test Applicant",PersonalEmail="rollback@example.invalid",DataConsent=true,PrivacyNoticeVersion="test",Status="NEW",IdentityNumber="TEST-ROLLBACK-IDENTITY",EpfNo="TEST",Education=[new(){Institution="Test",EducationLevelId=educationLevel}],Employment=[new(){CompanyName="Test",Position="Test"}]},ct);
        var interview=await recruitment.SaveAsync("interviews",new(){ApplicationId=application,Status="SCHEDULED"},ct);
        var offer=await recruitment.SaveAsync("job-offers",new(){ApplicationId=application,PositionId=position.Id,OfferDate=EmployeeLifecycleService.Today.AddDays(-10),ProposedStartDate=EmployeeLifecycleService.Today.AddDays(-5),BasicSalary=3000,Status="ACCEPTED"},ct);
        var offerRow=await db.Set<JobOffer>().AsNoTracking().SingleAsync(o=>o.Id==offer);
        var convert=new RecruitmentInput{Id=offer,RowVersion=Convert.ToBase64String(offerRow.RowVersion),BranchId=branch,SuperiorId=superior,EmploymentTypeId=await lifecycle.ReferenceAsync("EMPLOYMENT_TYPE","FULL_TIME",ct),ProbationMonths=3};
        var converted=await recruitment.ConvertAsync(convert,ct);
        Assert(await db.Employees.CountAsync()==before+1,"conversion creates one employee");
        Assert(await db.EmployeeAssignmentHistories.CountAsync(h=>h.EmployeeId==converted.EmployeeId)==1,"initial assignment created");
        Assert(await db.Set<EmployeeSalaryHistory>().AnyAsync(s=>s.EmployeeId==converted.EmployeeId&&s.BasicSalary==3000),"offer salary copied");
        Assert(await db.Set<EmployeeEducation>().AnyAsync(e=>e.EmployeeId==converted.EmployeeId),"education copied");
        Assert(await db.Set<EmployeeEmploymentHistory>().AnyAsync(e=>e.EmployeeId==converted.EmployeeId),"employment history copied");
        Assert(await db.Set<OnboardingCase>().AnyAsync(o=>o.ApplicationId==application&&o.EmployeeId==converted.EmployeeId),"onboarding linked");
        var source=await db.Set<ApplicantPersonalDetail>().AsNoTracking().SingleAsync(p=>p.ApplicationId==application);
        var copied=await db.EmployeePersonalProfiles.AsNoTracking().SingleAsync(p=>p.EmployeeId==converted.EmployeeId);
        Assert(source.EncryptedNricOrPassport!.SequenceEqual(copied.EncryptedNricOrPassport!),"identity ciphertext copied unchanged");
        await Reject(async()=>{await recruitment.ConvertAsync(convert,ct);},"duplicate conversion blocked");
        async Task<OnboardingInput> Onboarding(string operation)
        {
            db.ChangeTracker.Clear();
            var o=await db.Set<OnboardingCase>().AsNoTracking().SingleAsync(o=>o.EmployeeId==converted.EmployeeId);
            var e=await db.Employees.AsNoTracking().SingleAsync(e=>e.Id==converted.EmployeeId);
            return new(){Id=o.Id,RowVersion=Convert.ToBase64String(o.RowVersion),EmployeeVersion=Convert.ToBase64String(e.RowVersion),Operation=operation};
        }
        var ob=await Onboarding("complete");ob.DependantsReviewed=true;
        await Reject(async()=>{await recruitment.SaveOnboardingAsync(ob,ct);},"incomplete onboarding blocked");
        ob=await Onboarding("bank");ob.BankId=await db.ReferenceValues.Where(r=>r.ReferenceType.TypeCode=="BANK"&&r.IsActive&&r.DeletedAt==null&&(r.CompanyId==null||r.CompanyId==companyId)).Select(r=>r.Id).FirstAsync();ob.AccountHolder="Rollback Test";ob.AccountNumber="1234567890";
        await recruitment.SaveOnboardingAsync(ob,ct);
        Assert(await db.EmployeeBankAccounts.AnyAsync(b=>b.EmployeeId==converted.EmployeeId&&b.AccountNumberLast4=="7890"&&b.EncryptedAccountNumber!=null),"onboarding bank saved encrypted");
        ob=await Onboarding("emergency");ob.ContactName="Rollback Contact";ob.ContactNumber="0123456789";ob.RelationshipId=await db.ReferenceValues.Where(r=>r.ReferenceType.TypeCode=="RELATIONSHIP"&&r.IsActive&&r.DeletedAt==null&&(r.CompanyId==null||r.CompanyId==companyId)).Select(r=>r.Id).FirstAsync();
        await recruitment.SaveOnboardingAsync(ob,ct);
        ob=await Onboarding("complete");ob.DependantsReviewed=true;await recruitment.SaveOnboardingAsync(ob,ct);
        Assert(await db.Set<OnboardingCase>().AnyAsync(o=>o.EmployeeId==converted.EmployeeId&&o.CompletedAt!=null),"onboarding completed with required records");
        var emp=await db.Employees.AsNoTracking().SingleAsync(e=>e.Id==converted.EmployeeId);
        await Reject(async()=>{await lifecycle.EmployeeAsync(emp.Id,Convert.ToBase64String(new byte[8]),ct);},"stale row version blocked");
        await Reject(async()=>{await lifecycle.ValidateAssignmentAsync(emp.Id,new(branch,position.Id,emp.Id),true,ct);},"self supervisor blocked");
        var other=await db.Employees.AsNoTracking().FirstAsync(e=>e.CompanyId!=companyId&&e.DeletedAt==null);
        await Reject(async()=>{await lifecycle.EmployeeAsync(other.Id,Convert.ToBase64String(other.RowVersion),ct);},"cross-company employee blocked");
        await Reject(async()=>{await lifecycle.ValidateAssignmentAsync(emp.Id,new(branch,position.Id,other.Id),true,ct);},"cross-company supervisor blocked");
        Assert((await lifecycle.DownlineAsync(superior,ct)).Contains(emp.Id),"team downline includes hire");
        await Reject(async()=>{await lifecycle.ValidateAssignmentAsync(superior,new(branch,position.Id,emp.Id),true,ct);},"reporting cycle blocked");
        var changeReason=await db.ReferenceValues.Where(r=>r.ReferenceType.TypeCode=="EMPLOYEE_CHANGE_REASON"&&r.IsActive&&r.DeletedAt==null&&(r.CompanyId==null||r.CompanyId==companyId)).Select(r=>r.Id).FirstAsync();
        var alternate=await db.Employees.Where(e=>e.CompanyId==companyId&&e.IsActive&&e.DeletedAt==null&&e.Id!=emp.Id&&e.Id!=superior).Select(e=>e.Id).FirstAsync();
        await lifecycle.ChangeAsync(new(){EmployeeId=emp.Id,RowVersion=Convert.ToBase64String(emp.RowVersion),BranchId=branch,PositionId=position.Id,SuperiorId=alternate,EffectiveDate=EmployeeLifecycleService.Today.AddDays(-2),ReasonId=changeReason,AcknowledgeWarning=true},ct);
        Assert(await db.EmployeeAssignmentHistories.CountAsync(h=>h.EmployeeId==emp.Id)==2&&await db.EmployeeAssignmentHistories.CountAsync(h=>h.EmployeeId==emp.Id&&h.EffectiveTo==null)==1,"assignment change closes prior history and opens one row");
        db.ChangeTracker.Clear();emp=await db.Employees.AsNoTracking().SingleAsync(e=>e.Id==emp.Id);
        var usedPosition=await db.Positions.SingleAsync(p=>p.Id==position.Id);usedPosition.IsActive=false;
        await Reject(async()=>{await new HrSetupWriteService(db,new HrmsAuditWriter(db,http),company).SaveAsync(ct);},"deactivating occupied position blocked");db.ChangeTracker.Clear();
        var exitType=await lifecycle.ReferenceAsync("EXIT_TYPE","RESIGNATION",ct);
        var exitReason=await db.ReferenceValues.Where(r=>r.ReferenceType.TypeCode=="EXIT_REASON"&&r.IsActive&&r.DeletedAt==null&&(r.CompanyId==null||r.CompanyId==companyId)).Select(r=>r.Id).FirstAsync();
        // Temporarily link an existing account inside this rollback-only transaction.
        var linkedUser=await db.Users.FirstAsync(u=>u.EmployeeId==null&&u.IsActive&&u.DeletedAt==null);
        linkedUser.EmployeeId=emp.Id;await db.SaveChangesAsync();
        var linkedUserId=linkedUser.Id;
        var input=new LifecycleInput{EmployeeId=emp.Id,RowVersion=Convert.ToBase64String(emp.RowVersion),NoticeDate=EmployeeLifecycleService.Today.AddDays(-3),LastWorkingDate=EmployeeLifecycleService.Today.AddDays(-1),ExitTypeId=exitType,ReasonId=exitReason};
        await lifecycle.ExitAsync(input,false,ct);
        var exited=await db.Employees.AsNoTracking().SingleAsync(e=>e.Id==emp.Id);
        Assert(!exited.IsActive,"exit derives inactive state");
        Assert(!await db.Users.AnyAsync(u=>u.Id==linkedUserId&&u.IsActive),"final exit disables linked login");
        Assert((await new CompanyContextService(db).GetAllowedAsync(linkedUserId)).Count==0,"disabled login cannot retain company access");
        Assert(!await db.EmployeeAssignmentHistories.AnyAsync(h=>h.EmployeeId==emp.Id&&h.EffectiveTo==null),"exit closes assignment");
        input.RowVersion=Convert.ToBase64String(exited.RowVersion);input.EffectiveDate=EmployeeLifecycleService.Today;input.BranchId=branch;input.PositionId=position.Id;input.SuperiorId=superior;input.AcknowledgeWarning=true;
        input.ReasonId=await db.ReferenceValues.Where(r=>r.ReferenceType.TypeCode=="EMPLOYEE_CHANGE_REASON"&&r.IsActive&&r.DeletedAt==null&&(r.CompanyId==null||r.CompanyId==companyId)).Select(r=>r.Id).FirstAsync();
        await lifecycle.ReactivateAsync(input,ct);
        Assert(await db.EmployeeAssignmentHistories.CountAsync(h=>h.EmployeeId==emp.Id&&h.EffectiveTo==null)==1,"reactivation opens exactly one assignment");
        Assert(!await db.Users.AnyAsync(u=>u.Id==linkedUserId&&u.IsActive),"rehire does not silently re-enable login");
    }
    finally { await tx.RollbackAsync();db.ChangeTracker.Clear(); }
}
Assert(await db.Employees.CountAsync()==before,"test records rolled back");
Console.WriteLine("All integration checks passed. Test transactions were rolled back; SQL sequences may contain normal gaps.");

sealed class TestEnvironment : IWebHostEnvironment
{
    public string ApplicationName {get;set;}="HRMS.Login";
    public string EnvironmentName {get;set;}="Development";
    public string ContentRootPath {get;set;}="";
    public string WebRootPath {get;set;}="";
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider {get;set;}=new Microsoft.Extensions.FileProviders.NullFileProvider();
    public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider {get;set;}=new Microsoft.Extensions.FileProviders.NullFileProvider();
}
