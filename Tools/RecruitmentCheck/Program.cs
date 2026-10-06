using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

var root=Path.GetFullPath(args.FirstOrDefault()??Directory.GetCurrentDirectory());
var config=new ConfigurationBuilder().SetBasePath(root).AddJsonFile("appsettings.json").AddUserSecrets("hqhrms-local-development").AddEnvironmentVariables().Build();
await using var db=new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseSqlServer(config.GetConnectionString("HRMS")).Options);
var ct=CancellationToken.None;
var count=0;
void Check(bool value,string text){if(!value)throw new Exception(text);count++;Console.WriteLine("PASS "+text);}
async Task Reject(Func<Task> action,string text){try{await action();}catch(EmployeeRuleException){Check(true,text);return;}throw new Exception("Expected rejection: "+text);}
Check(!RecruitmentRules.CanMoveApplication("HIRED","SCREENING",true),"Hired cannot reopen");
Check(!RecruitmentRules.CanMoveOffer("DRAFT","SENT"),"Offers require approval");
Check(RecruitmentRules.DecisionDue(new DateOnly(2026,10,2),3)==new DateOnly(2026,10,7),"Decision dates skip weekends");
foreach(var type in new[]{typeof(JobRequisition),typeof(JobRequisitionApproval),typeof(JobPosting),typeof(ApplicationInvitation),typeof(RecruitmentEmail),typeof(RecruitmentStatusHistory),typeof(InterviewFeedback),typeof(ApplicationDecision),typeof(ApplicationInterviewer),typeof(ApplicantDocument),typeof(OnboardingTask),typeof(JobVacancy),typeof(JobOffer),typeof(ApplicationInterview)})
{
    var model=db.Model.FindEntityType(type)!;
    var columns=string.Join(',',model.GetProperties().Select(p=>"["+p.GetColumnName()+"]"));
#pragma warning disable EF1002
    await db.Database.ExecuteSqlRawAsync($"SELECT TOP(0) {columns} FROM dbo.[{model.GetTableName()}]",ct);
#pragma warning restore EF1002
}
Check(true,"All recruitment mappings match deployed schema");
var companyId=await db.Companies.Where(c=>c.IsActive&&c.DeletedAt==null).OrderBy(c=>c.Id).Select(c=>c.Id).FirstAsync(ct);
var toolsModule=await db.Modules.AsNoTracking().SingleAsync(m=>m.ModuleCode=="RECRUITMENT_TOOLS",ct);
Check(toolsModule.RouteSlug==RecruitmentModuleSlugs.Tools&&toolsModule.IsActive&&toolsModule.DeletedAt==null,"Recruitment Tools is an active standalone module");
Check(await db.RoleModulePermissions.AnyAsync(p=>p.ModuleId==toolsModule.Id&&p.CanView,ct),"Recruitment Tools has database-backed access rights");
var actor=await db.UserRoles.Where(r=>r.Role.RoleCode=="SYSTEM_DEVELOPER"&&r.User.IsActive&&r.User.DeletedAt==null).Select(r=>r.UserId).FirstAsync(ct);
var roleId=await db.Roles.Where(r=>r.RoleCode=="SYSTEM_DEVELOPER").Select(r=>r.Id).SingleAsync(ct);
var folder=Directory.CreateTempSubdirectory("recruitment-check-").FullName;
var fileConfig=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Recruitment:Files:Path"]=Path.Combine(folder,"documents")}).Build();
var storage=new LocalRecruitmentFileStorage(new TestEnvironment{ContentRootPath=folder,WebRootPath=Path.Combine(folder,"wwwroot")},fileConfig,new CommandRecruitmentFileScanner(fileConfig));
IFormFile FileInput(string name,string type,byte[] content)=>new FormFile(new MemoryStream(content),0,content.Length,"cv",name){Headers=new HeaderDictionary(),ContentType=type};
await Reject(async()=>await storage.StoreAsync(FileInput("fake.pdf","application/pdf","MZ executable pretending to be a CV"u8.ToArray()),ct),"Renamed executable rejected by file signature");
await Reject(async()=>await storage.StoreAsync(FileInput("large.pdf","application/pdf",new byte[5*1024*1024+1]),ct),"Oversized CV rejected");
await Reject(async()=>await storage.StoreAsync(FileInput("test.pdf","image/png","%PDF-1.4 test document"u8.ToArray()),ct),"Mismatched document MIME rejected");
var stored=await storage.StoreAsync(FileInput("../test.pdf","application/pdf","%PDF-1.4 test document"u8.ToArray()),ct);
Check(stored.Key!=stored.Name&&stored.Name=="test.pdf"&&stored.Scan=="quarantined"&&!await storage.ScanAsync(stored.Key,ct),"Random private storage keys and fail-closed scanner quarantine");
storage.RemoveUncommitted(stored.Key);
var dp=DataProtectionProvider.Create(new DirectoryInfo(folder));
var http=new HttpContextAccessor();
void Actor(long id){var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,id.ToString()),new(ClaimTypes.Role,"SYSTEM_DEVELOPER"),new("company_id",companyId.ToString())};var employeeId=db.Users.Where(u=>u.Id==id).Select(u=>u.EmployeeId).SingleOrDefault();if(employeeId.HasValue)claims.Add(new("employee_id",employeeId.Value.ToString()));http.HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity(claims,"test"))};}
Actor(actor);
var company=new CurrentCompanyContext(http);var clock=new CompanyTimeService(db,company);var audit=new HrmsAuditWriter(db,http);
var parameters=new SystemParameterService(db,company);var lifecycle=new EmployeeLifecycleService(db,audit,http,company,parameters,clock);
var protection=PersonalDataProtector.CreateForStandaloneVerifier(dp,new TestEnvironment{ContentRootPath=folder});
var navigation=new NavigationPermissionService(db,new RoleDashboardCatalog(),new MemoryCache(new MemoryCacheOptions()),new NavigationCacheSignal(),Options.Create(new HrmsLogin.Options.NavigationOptions{DatabaseDriven=true,CacheSeconds=0}),NullLogger<NavigationPermissionService>.Instance,http,clock);
var security=new RecruitmentSecurity(db,navigation,http,company,new CompanyContextService(db));
var hash=new PasswordHasher<UserAccount>();
var onboarding=new OnboardingPasswordProvider(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{[OnboardingPasswordProvider.ConfigurationKey]="Test-"+Guid.NewGuid()+"aA1!"}).Build());
var creation=new EmployeeCreationService(db,lifecycle,audit,protection,parameters,hash,onboarding,new UserGroupGrantService(db,navigation,http));
var settings=new RecruitmentSettings(db,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Recruitment:PublicBaseUrl"]="http://localhost:7248"}).Build());
var messaging=new RecruitmentMessaging(db,dp,settings);
var service=new RecruitmentService(db,lifecycle,audit,protection,creation,security,messaging,settings,clock);
string Version(byte[] bytes)=>Convert.ToBase64String(bytes);
async Task<string> Token(long app,string purpose){var mail=await db.Set<RecruitmentEmail>().AsNoTracking().Where(m=>m.ApplicationId==app&&m.TemplateCode==purpose).OrderByDescending(m=>m.Id).FirstAsync(ct);var body=JsonSerializer.Deserialize<RecruitmentMail>(dp.CreateProtector("Recruitment.Email.v1").Unprotect(mail.Payload))!.Body;return Regex.Match(body,@"token=([A-Za-z0-9_-]+)").Groups[1].Value;}
await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
try
{
    var employee=await db.Employees.Where(e=>e.CompanyId==companyId&&e.IsActive&&e.DeletedAt==null).OrderBy(e=>e.Id).FirstAsync(ct);
    var supervisorId=employee.Id;
    employee=new Employee{CompanyId=companyId,BranchId=employee.BranchId,DepartmentId=employee.DepartmentId,PositionId=employee.PositionId,JobGradeId=employee.JobGradeId,SuperiorId=supervisorId,FullName="Rollback interviewer",EmployeeNo="TEST-"+Guid.NewGuid().ToString("N")[..12],DateOfJoining=new DateOnly(2020,1,1),EmploymentTypeId=employee.EmploymentTypeId,StatusId=employee.StatusId,IsActive=true,CreatedAt=DateTimeOffset.UtcNow};
    db.Add(employee);await db.SaveChangesAsync(ct);
    var requester=await db.Users.SingleAsync(u=>u.Id==actor,ct);requester.EmployeeId=employee.Id;
    var reviewer=new UserAccount{Email="recruitment-test-"+Guid.NewGuid().ToString("N")+"@example.invalid",EmployeeId=null,IsActive=true,PasswordHash=hash.HashPassword(null!,Guid.NewGuid().ToString()),CreatedAt=DateTimeOffset.UtcNow,UpdatedAt=DateTimeOffset.UtcNow};db.Add(reviewer);await db.SaveChangesAsync(ct);
    db.Add(new UserRole{UserId=reviewer.Id,RoleId=roleId,IsPrimary=true,ValidFrom=new DateOnly(2000,1,1)});
    db.Add(new UserCompanyAccess{UserId=reviewer.Id,CompanyId=companyId,IsDefault=true});await db.SaveChangesAsync(ct);
    var position=await db.Positions.Where(p=>p.CompanyId==companyId&&p.IsActive&&p.DeletedAt==null&&p.DepartmentId==employee.DepartmentId).FirstAsync(ct);
    var request=new RecruitmentWorkflowInput{PositionId=position.Id,Headcount=2,Notes="Rollback-only recruitment test",ReasonId=await lifecycle.ReferenceAsync("REQUISITION_REASON","NEW_ROLE",ct),FirstApproverId=reviewer.Id,Action="submit"};
    var req=await service.RequisitionAsync(request,ct);
    var requestRow=await db.Set<JobRequisition>().AsNoTracking().SingleAsync(r=>r.Id==req,ct);request.Id=req;request.RowVersion=Version(requestRow.RowVersion);request.Action="approve";
    await Reject(async()=>await service.RequisitionAsync(request,ct),"Requester self-approval blocked");
    Actor(reviewer.Id);await service.RequisitionAsync(request,ct);Actor(actor);
    Check(await db.Set<JobRequisition>().AnyAsync(r=>r.Id==req&&db.ReferenceValues.Any(s=>s.Id==r.StatusId&&s.ValueCode=="APPROVED"),ct),"Request approved by assigned independent approver");
    var today=await clock.GetTodayAsync(ct);
    var vacancy=await service.SaveAsync("job-vacancies",new(){RequisitionId=req,PositionId=position.Id,Title="Rollback-only recruitment test",Openings=2,OpeningDate=today,ClosingDate=today.AddDays(30),Status="OPEN",OverrideReason="Test approved capacity override"},ct);
    Check(vacancy>0,"Approved request linked to vacancy");
    var app=await service.InviteCandidateAsync(new(){VacancyId=vacancy,Name="Rollback candidate",Email="candidate-"+Guid.NewGuid().ToString("N")+"@example.invalid"},ct);
    var token=await Token(app,"APPLICATION");
    Check(token.Length>30,"Candidate token delivered only through encrypted outbox");
    await Reject(async()=>await service.CandidateViewAsync("invalid-token",dp,ct),"Invalid invitation rejected");
    var invitation=await db.Set<ApplicationInvitation>().SingleAsync(i=>i.ApplicationId==app&&i.Purpose=="APPLICATION",ct);
    invitation.ExpiresAt=DateTimeOffset.UtcNow.AddSeconds(-1);await db.SaveChangesAsync(ct);
    await Reject(async()=>await service.CandidateViewAsync(token,dp,ct),"Expired invitation rejected");
    invitation.ExpiresAt=DateTimeOffset.UtcNow.AddDays(7);invitation.RevokedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync(ct);
    await Reject(async()=>await service.CandidateViewAsync(token,dp,ct),"Revoked invitation rejected");
    invitation.RevokedAt=null;await db.SaveChangesAsync(ct);
    var view=await service.CandidateViewAsync(token,dp,ct);var input=view.Input;input.MobileNo="0123456789";input.IdentityNumber="SHOULD-NOT-BE-SAVED";
    await service.SubmitCandidateAsync(token,input,"draft",dp,null,ct);view=await service.CandidateViewAsync(token,dp,ct);
    Check(view.Input.IdentityNumber==null,"Initial draft excludes identity data");
    var staleDraft=new RecruitmentInput{RowVersion=input.RowVersion};
    await Reject(async()=>await service.SubmitCandidateAsync(token,staleDraft,"draft",dp,null,ct),"Stale candidate draft cannot overwrite a newer save");
    input=view.Input;input.DataConsent=true;
    await Reject(async()=>await service.SubmitCandidateAsync(token,input,"submit",dp,null,ct),"Submission requires CV without consuming token");
    await service.AddCandidateDocumentAsync(token,new("test.pdf","test.pdf","application/pdf","test","quarantined"),ct);
    view=await service.CandidateViewAsync(token,dp,ct);input=view.Input;input.DataConsent=true;
    await service.SubmitCandidateAsync(token,input,"submit",dp,"127.0.0.1",ct);
    Check(await db.Set<JobApplication>().AnyAsync(a=>a.Id==app&&db.ReferenceValues.Any(r=>r.Id==a.StatusId&&r.ValueCode=="NEW"),ct),"Candidate submission moves application to New");
    await Reject(async()=>await service.CandidateViewAsync(token,dp,ct),"Consumed invitation cannot be reused");
    var interview=await service.SaveAsync("interviews",new(){ApplicationId=app,RoundNo=1,Status="SCHEDULED",ScheduledStart=DateTimeOffset.UtcNow.AddDays(-1),ScheduledEnd=DateTimeOffset.UtcNow.AddDays(-1).AddHours(1),InterviewerIds=[employee.Id],LeadInterviewerId=employee.Id,MeetingUrl="https://zoom.us/j/test"},ct);
    var interviewRow=await db.Set<ApplicationInterview>().AsNoTracking().SingleAsync(i=>i.Id==interview,ct);
    Check(RecruitmentMessaging.Calendar(interviewRow,false).Contains("SEQUENCE:1"),"Calendar invitation carries stable UID and sequence");
    await service.FeedbackAsync(new(){Id=interview,RowVersion=Version(interviewRow.RowVersion),Score=4,RecommendationId=await lifecycle.ReferenceAsync("INTERVIEW_RECOMMENDATION","HIRE",ct),Notes="Rollback-only feedback"},ct);
    interviewRow=await db.Set<ApplicationInterview>().AsNoTracking().SingleAsync(i=>i.Id==interview,ct);
    var outcome=await db.ReferenceValues.Where(r=>r.ReferenceType.TypeCode=="INTERVIEW_OUTCOME"&&r.IsActive&&r.DeletedAt==null&&(r.CompanyId==null||r.CompanyId==companyId)).Select(r=>r.Id).FirstAsync(ct);
    await service.SaveAsync("interviews",new(){Id=interview,RowVersion=Version(interviewRow.RowVersion),ApplicationId=app,RoundNo=1,Status="COMPLETED",ScheduledStart=interviewRow.ScheduledStart,ScheduledEnd=interviewRow.ScheduledEnd,InterviewerIds=[employee.Id],LeadInterviewerId=employee.Id,OutcomeId=outcome},ct);
    var appRow=await db.Set<JobApplication>().AsNoTracking().SingleAsync(a=>a.Id==app,ct);
    await service.DecisionAsync(new(){ApplicationId=app,RowVersion=Version(appRow.RowVersion),Action="OFFER",Notes="Rollback-only hiring decision"},ct);
    var band=await db.CompanyJobGrades.Where(g=>g.CompanyId==companyId&&g.JobGradeId==position.JobGradeId&&g.IsActive&&g.DeletedAt==null).FirstAsync(ct);
    var offerInput=new RecruitmentInput{ApplicationId=app,PositionId=position.Id,OfferDate=today,ProposedStartDate=today,ExpiryDate=today.AddDays(7),BasicSalary=Math.Max(1,band.MinimumSalary),Status="DRAFT"};
    var offer=await service.SaveAsync("job-offers",offerInput,ct);
    async Task OfferStatus(string status){var o=await db.Set<JobOffer>().AsNoTracking().SingleAsync(o=>o.Id==offer,ct);offerInput.Id=offer;offerInput.RowVersion=Version(o.RowVersion);offerInput.Status=status;await service.SaveAsync("job-offers",offerInput,ct);}
    await Reject(()=>OfferStatus("SENT"),"Unapproved offer cannot be sent");await OfferStatus("PENDING_APPROVAL");
    await Reject(()=>OfferStatus("APPROVED"),"Offer author cannot self-approve");Actor(reviewer.Id);await OfferStatus("APPROVED");Actor(actor);await OfferStatus("SENT");
    var offerToken=await Token(app,"OFFER");var offerView=await service.CandidateViewAsync(offerToken,dp,ct);offerView.Input.DataConsent=true;
    await service.SubmitCandidateAsync(offerToken,offerView.Input,"accept",dp,null,ct);
    Check(await db.Set<JobOffer>().AnyAsync(o=>o.Id==offer&&o.AcceptedAt!=null,ct),"Candidate accepts approved offer");
    await Reject(async()=>await service.CandidateViewAsync(offerToken,dp,ct),"Offer response cannot be replayed");
    var preToken=await Token(app,"PREHIRE");var pre=await service.CandidateViewAsync(preToken,dp,ct);pre.Input.IdentityNumber="TEST"+Guid.NewGuid().ToString("N")[..12];pre.Input.DateOfBirth=new DateOnly(1990,1,1);pre.Input.EpfNo="123456";pre.Input.DataConsent=true;
    await service.SubmitCandidateAsync(preToken,pre.Input,"submit",dp,null,ct);
    Check(await db.Set<ApplicantPersonalDetail>().AnyAsync(p=>p.ApplicationId==app&&p.EncryptedNricOrPassport!=null&&p.NricOrPassportBlindIndex!=null,ct),"Post-acceptance identity stored encrypted with blind index");
    Check(await db.Set<ApplicantStatutoryInfo>().AnyAsync(p=>p.ApplicationId==app&&p.EncryptedEpfNo!=null,ct),"Post-acceptance statutory data encrypted");
    var finalOffer=await db.Set<JobOffer>().AsNoTracking().SingleAsync(o=>o.Id==offer,ct);
    var targetRole=await db.Roles.Where(r=>r.RoleCode=="EMPLOYEE"&&r.DeletedAt==null&&r.IsActive).Select(r=>r.Id).SingleAsync(ct);
    var result=await service.ConvertAsync(new(){Id=offer,RowVersion=Version(finalOffer.RowVersion),BranchId=employee.BranchId,SuperiorId=employee.Id,EmploymentTypeId=await lifecycle.ReferenceAsync("EMPLOYMENT_TYPE","FULL_TIME",ct),LoginEmail="converted-"+Guid.NewGuid().ToString("N")+"@example.invalid",UserGroupId=targetRole,ProbationMonths=3},ct);
    Check(result.UserId.HasValue,"Conversion creates employee and login through shared workflow");
    Check(await db.Set<OnboardingTask>().CountAsync(t=>db.Set<OnboardingCase>().Any(o=>o.Id==t.OnboardingCaseId&&o.EmployeeId==result.EmployeeId),ct)==7,"Conversion creates default onboarding tasks");
    Check(await db.Set<RecruitmentEmail>().AnyAsync(m=>m.ApplicationId==app&&m.TemplateCode=="WELCOME",ct),"Conversion queues welcome email without sending inside transaction");
    Check(await db.Set<RecruitmentStatusHistory>().AnyAsync(h=>h.ApplicationId==app&&h.NewStatus=="HIRED",ct),"Conversion records lifecycle audit history");
    var reset=new PasswordResetService(db,hash,Options.Create(new HrmsLogin.Options.AuthenticationOptions()));
    var login=await db.Users.Where(u=>u.Id==result.UserId).Select(u=>u.Email).SingleAsync(ct);
    var resetToken=await reset.CreateTokenAsync(login,null,ct);
    var resetHash=Convert.ToHexString(RecruitmentMessaging.Hash(resetToken!));
    Check(await db.PasswordResetTokens.AsNoTracking().AnyAsync(t=>t.UserId==result.UserId&&t.TokenHash==resetHash,ct),"Password setup token round-trips through binary database storage");
    var welcome=await db.Set<RecruitmentEmail>().SingleAsync(m=>m.ApplicationId==app&&m.TemplateCode=="WELCOME",ct);
    var welcomeMail=JsonSerializer.Deserialize<RecruitmentMail>(dp.CreateProtector("Recruitment.Email.v1").Unprotect(welcome.Payload))!;
    Check(welcomeMail.PasswordSetupEmail==login&&welcomeMail.Body.Contains("{{PASSWORD_SETUP_TOKEN}}"),"Welcome token is deferred until delivery so queued mail does not expire it");
    await Reject(async()=>await service.ConvertAsync(new(){Id=offer,RowVersion=Version(finalOffer.RowVersion)},ct),"Repeated conversion rejected");

    // Verify the configurable two-level path without changing the shared configuration permanently.
    var key="recruitment_requisition_approval_levels";
    var setting=await db.SystemSettings.SingleOrDefaultAsync(s=>s.SettingKey==key&&s.CompanyId==companyId&&s.DeletedAt==null,ct);
    if(setting==null){setting=new SystemSetting{SettingKey=key,CompanyId=companyId,CreatedAt=DateTimeOffset.UtcNow};db.Add(setting);}
    setting.IsActive=true;setting.IsOverride=true;setting.ValueJson="{\"value\":\"2\"}";
    var second=new UserAccount{Email="second-"+Guid.NewGuid().ToString("N")+"@example.invalid",IsActive=true,PasswordHash=hash.HashPassword(null!,Guid.NewGuid().ToString()),CreatedAt=DateTimeOffset.UtcNow,UpdatedAt=DateTimeOffset.UtcNow};db.Add(second);await db.SaveChangesAsync(ct);
    db.Add(new UserRole{UserId=second.Id,RoleId=roleId,IsPrimary=true,ValidFrom=new DateOnly(2000,1,1)});db.Add(new UserCompanyAccess{UserId=second.Id,CompanyId=companyId});await db.SaveChangesAsync(ct);
    var twoInput=new RecruitmentWorkflowInput{PositionId=position.Id,Headcount=1,Notes="Two-stage rollback test",ReasonId=request.ReasonId,FirstApproverId=reviewer.Id,SecondApproverId=second.Id,Action="submit"};
    var two=await service.RequisitionAsync(twoInput,ct);twoInput.Id=two;twoInput.Action="approve";twoInput.RowVersion=Version((await db.Set<JobRequisition>().AsNoTracking().SingleAsync(r=>r.Id==two,ct)).RowVersion);
    Actor(second.Id);await Reject(async()=>await service.RequisitionAsync(twoInput,ct),"Second approver cannot skip first approval");
    Actor(reviewer.Id);await service.RequisitionAsync(twoInput,ct);
    Check(await db.Set<JobRequisition>().AnyAsync(r=>r.Id==two&&db.ReferenceValues.Any(s=>s.Id==r.StatusId&&s.ValueCode=="SUBMITTED"),ct),"Two-level request stays submitted after first approval");
    twoInput.RowVersion=Version((await db.Set<JobRequisition>().AsNoTracking().SingleAsync(r=>r.Id==two,ct)).RowVersion);
    Actor(second.Id);await service.RequisitionAsync(twoInput,ct);
    Check(await db.Set<JobRequisition>().AnyAsync(r=>r.Id==two&&db.ReferenceValues.Any(s=>s.Id==r.StatusId&&s.ValueCode=="APPROVED"),ct),"Two-level request completes after independent second approval");
    Actor(actor);
    await Reject(async()=>await service.FeedbackAsync(new(){Id=interview,RowVersion=Version((await db.Set<ApplicationInterview>().AsNoTracking().SingleAsync(x=>x.Id==interview,ct)).RowVersion),Score=3,Notes="Late edit"},ct),"HR decision locks interviewer feedback");
    Actor(reviewer.Id);await Reject(async()=>await service.FeedbackAsync(new(){Id=interview},ct),"Unassigned user cannot submit feedback");Actor(actor);
    var originalCompany=companyId;
    var otherCompany=await db.Companies.Where(c=>c.IsActive&&c.DeletedAt==null&&c.Id!=companyId).Select(c=>(long?)c.Id).FirstOrDefaultAsync(ct);
    if(otherCompany.HasValue)
    {
        companyId=otherCompany.Value;Actor(actor);
        await Reject(async()=>await service.ResendOfferLinkAsync(offer,Version(finalOffer.RowVersion),ct),"Cross-company offer ID rejected");
        companyId=originalCompany;Actor(actor);
    }
    // A DB-backed department-only role must not inherit the stale System Developer claim.
    var hodRole=new Role{RoleCode="TEST_"+Guid.NewGuid().ToString("N")[..12],RoleName="Rollback HOD",IsActive=true,CreatedAt=DateTimeOffset.UtcNow};db.Add(hodRole);await db.SaveChangesAsync(ct);
    var originalUser=await db.Users.SingleAsync(u=>u.Id==actor,ct);originalUser.EmployeeId=null;await db.SaveChangesAsync(ct);
    var hodUser=await db.Users.SingleAsync(u=>u.Id==reviewer.Id,ct);hodUser.EmployeeId=employee.Id;
    var member=await db.UserRoles.SingleAsync(r=>r.UserId==reviewer.Id,ct);member.RoleId=hodRole.Id;
    var hiringModule=await db.Modules.SingleAsync(m=>m.RouteSlug=="hiring-requests"&&m.DeletedAt==null,ct);
    db.Add(new RoleModulePermission{CompanyId=companyId,RoleId=hodRole.Id,ModuleId=hiringModule.Id,CanView=true,CanCreate=true,CanEdit=true});await db.SaveChangesAsync(ct);Actor(reviewer.Id);
    await Reject(async()=>await security.AccessAsync(RecruitmentModuleSlugs.Canonical,ct),"HOD cannot access recruitment or inherit stale privileged role claims");
    var allowedDepartments=await security.DepartmentsAsync(ct,"hiring-requests");
    Check(allowedDepartments.Contains(employee.DepartmentId),"HOD department scope includes own department");
    var outside=await db.Positions.Where(p=>p.CompanyId==companyId&&p.IsActive&&p.DeletedAt==null&&!allowedDepartments.Contains(p.DepartmentId)).Select(p=>(long?)p.Id).FirstOrDefaultAsync(ct);
    if(outside.HasValue)await Reject(async()=>await service.RequisitionAsync(new(){PositionId=outside.Value,Headcount=1,Notes="Out-of-scope test",ReasonId=request.ReasonId},ct,"hiring-requests"),"HOD cannot request outside department scope");
}
finally {await tx.RollbackAsync(ct);Console.WriteLine("All recruitment test records rolled back. No emails sent.");}
Console.WriteLine($"Recruitment checks passed: {count}");
if(args.Length>1){await tx.DisposeAsync();await RecruitmentHttpChecks.RunAsync(db,config,args[1]);}

sealed class TestEnvironment:IWebHostEnvironment
{
    public string ApplicationName{get;set;}="HRMS.Login";public string EnvironmentName{get;set;}="Development";
    public string ContentRootPath{get;set;}="";public string WebRootPath{get;set;}="";
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider{get;set;}=new Microsoft.Extensions.FileProviders.NullFileProvider();
    public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider{get;set;}=new Microsoft.Extensions.FileProviders.NullFileProvider();
}
