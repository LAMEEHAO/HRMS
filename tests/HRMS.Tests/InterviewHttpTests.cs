using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class InterviewWorkflowTests
{
    // Only this loopback test host accepts these fictional identities. Never registered in HRMS.
    private sealed class TestIdentity(long company,long first,long second,long hr)
    {
        public long Company=>company;public long First=>first;public long Second=>second;public long Hr=>hr;
    }
    private sealed class TestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory log,UrlEncoder encoder,TestIdentity identity)
        :AuthenticationHandler<AuthenticationSchemeOptions>(options,log,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            Context.Items[typeof(RecruitmentLegacyView)]=true;
            var supplied=Request.Headers["X-Interview-Test-User"].FirstOrDefault()??Request.Query["testUser"].FirstOrDefault()??Request.Cookies["InterviewTestUser"];
            var id=long.TryParse(supplied,out var value)&&new[]{identity.First,identity.Second,identity.Hr}.Contains(value)?value:identity.Second;
            if(Request.Query.ContainsKey("testUser"))Response.Cookies.Append("InterviewTestUser",id.ToString(),new CookieOptions{HttpOnly=true,SameSite=SameSiteMode.Strict});
            var claims=new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,id.ToString()),new Claim(CompanyClaims.CompanyId,identity.Company.ToString()),new Claim(ClaimTypes.Role,"HR_MANAGER"),new Claim(ClaimTypes.Email,"fictional@invalid.test")],Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(claims),Scheme.Name)));
        }
    }
    private sealed class TestTheme:ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct=default)=>Task.FromResult("brown");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct=default)=>Task.FromResult(new SystemThemeState("brown",SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme,string? color,long? user,CancellationToken ct=default)=>throw new NotSupportedException();
    }
    private sealed class TestFiles:IRecruitmentFileStorage
    {
        public byte[] Bytes=System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 fictional test CV");
        public bool Clean=true;public bool Present=true;
        public int StoreCalls;
        public Task<StoredRecruitmentFile> StoreAsync(IFormFile file,CancellationToken ct)
        {
            StoreCalls++;
            return Task.FromResult(new StoredRecruitmentFile("fictional-upload-"+StoreCalls,file.FileName,file.ContentType,Convert.ToHexString(SHA256.HashData(Bytes)),"CLEAN"));
        }
        public Stream Read(string key)=>new MemoryStream(Bytes);
        public Task<bool> ScanAsync(string key,CancellationToken ct)=>Task.FromResult(Clean);
        public void RemoveUncommitted(string key)=>throw new NotSupportedException();
        public bool Exists(string key)=>Present;
    }
    [Fact]
    public async Task Real_Razor_HTTP_enforces_blind_scores_CSRF_validation_and_protected_CV()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var id=await Create(db,s);await Submit(db,s,id,s.First);
        if(!await db.Modules.AnyAsync(m=>m.Id==1))
        {
            db.Modules.Add(new(){Id=1,ModuleCode="INTERVIEW_HTTP_TEST",ModuleName="Recruitment test",DataScope="COMPANY",IsActive=true});
            await db.SaveChangesAsync();
        }
        var files=new TestFiles();
        var cv=new ApplicantDocument{ApplicationId=s.Application,FileObjectKey="fictional-cv",Checksum=Convert.ToHexString(SHA256.HashData(files.Bytes)),Metadata="{\"kind\":\"CV\",\"fileName\":\"fictional.pdf\",\"contentType\":\"application/pdf\"}"};
        db.Add(cv);
        db.Add(new ApplicantFillUpSubmission{ApplicationId=s.Application,FillUpFormId=1,VersionNo=1,SubmittedAt=DateTimeOffset.UtcNow,ProtectedPayload=protection.CreateProtector("Recruitment.FillUpSubmission.v1").Protect(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new RecruitmentInput{PreInterview=new(){Motivation="Candidate authored factual answer"}}))});
        await db.SaveChangesAsync();
        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null&&!File.Exists(Path.Combine(root.FullName,"HRMS.Login.csproj")))root=root.Parent;Assert.NotNull(root);
        Environment.SetEnvironmentVariable("DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE","false");
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(InterviewsModel).Assembly.GetName().Name,ContentRootPath=root.FullName,WebRootPath=Path.Combine(root.FullName,"wwwroot"),EnvironmentName="Development"});
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("HRMS_INTERVIEW_BROWSER_HOLD")=="1"?"http://127.0.0.1:5197":"http://127.0.0.1:0");
        builder.Services.AddSingleton(new TestIdentity(s.Company,s.First,s.Second,s.Hr));
        builder.Services.AddAuthentication("InterviewTest").AddScheme<AuthenticationSchemeOptions,TestAuthentication>("InterviewTest",_=>{});
        builder.Services.AddAuthorization();builder.Services.AddHttpContextAccessor();
        builder.Services.AddRateLimiter(options=>options.AddPolicy("recruitment-public",_=>RateLimitPartition.GetNoLimiter("isolated-public-form-test")));
        builder.Services.AddRateLimiter(options=>options.AddPolicy("careers-browse",_=>RateLimitPartition.GetNoLimiter("isolated-careers-test")));
        builder.Services.AddRazorPages().AddApplicationPart(typeof(InterviewsModel).Assembly);
        var translationCatalog=new HrmsLogin.Services.Localization.TranslationCatalog(Path.Combine(root.FullName,"Resources","i18n"));
        HrmsLogin.Services.Localization.Loc.Initialize(translationCatalog);
        builder.Services.AddSingleton(translationCatalog);
        builder.Services.AddSingleton<Microsoft.Extensions.Localization.IStringLocalizerFactory,HrmsLogin.Services.Localization.JsonStringLocalizerFactory>();
        builder.Services.AddTransient(typeof(Microsoft.Extensions.Localization.IStringLocalizer<>),typeof(Microsoft.Extensions.Localization.StringLocalizer<>));
        builder.Services.AddTransient<Microsoft.Extensions.Localization.IStringLocalizer>(sp=>sp.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizerFactory>().Create(typeof(HrmsLogin.SharedResource)));
        builder.Services.AddScoped<HrmsLogin.Services.Localization.UserLanguagePreferenceService>();
        builder.Services.AddScoped(_=>fixture.NewContext());builder.Services.AddSingleton(protection);
        builder.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();builder.Services.AddScoped<ICompanyContextService,CompanyContextService>();
        builder.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();builder.Services.AddScoped<IHrmsAuditWriter,HrmsAuditWriter>();
        builder.Services.AddScoped<INavigationPermissionService>(sp=>{var context=sp.GetRequiredService<IHttpContextAccessor>().HttpContext!;var actor=context.User.FindFirstValue(ClaimTypes.NameIdentifier);var recruitmentForms=context.Request.Path.Value?.Contains("/recruitment-workflow/")==true||context.Request.Path.Value?.Contains("/recruitment/job-vacancies")==true;return new Navigation(actor==s.Hr.ToString()||recruitmentForms,actor==s.Hr.ToString()||recruitmentForms,true,context.Request.Headers.ContainsKey("X-Test-Stage-Only"));});
        builder.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();builder.Services.AddScoped<ISystemParameterService,SystemParameterService>();builder.Services.AddSingleton<ISystemThemeService,TestTheme>();
        builder.Services.AddScoped<EmployeeLifecycleService>();builder.Services.AddScoped<RecruitmentSecurity>();builder.Services.AddScoped<RecruitmentSettings>();builder.Services.AddScoped<RecruitmentMessaging>();builder.Services.AddScoped<UserGroupGrantService>();
        builder.Services.AddSingleton(files);builder.Services.AddSingleton<IRecruitmentFileStorage>(files);
        builder.Services.AddSingleton(PersonalDataProtector.CreateForStandaloneVerifier(protection,new HostEnvironment()));
        builder.Services.AddScoped<RecruitmentService>(sp=>new(sp.GetRequiredService<HrmsDbContext>(),sp.GetRequiredService<EmployeeLifecycleService>(),sp.GetRequiredService<IHrmsAuditWriter>(),sp.GetRequiredService<PersonalDataProtector>(),null!,sp.GetRequiredService<RecruitmentSecurity>(),sp.GetRequiredService<RecruitmentMessaging>(),sp.GetRequiredService<RecruitmentSettings>(),sp.GetRequiredService<ICompanyTimeService>()));
        builder.Services.AddScoped<RecruitmentArchiveService>();
        builder.Services.AddScoped<RecruitmentPipelineService>();
        builder.Services.AddScoped<CareerPortalService>();
        builder.Services.AddMemoryCache();
        builder.Services.AddScoped<IRecruitmentFormConfigService, RecruitmentFormConfigService>();
        await using var host=builder.Build();host.UseStaticFiles();host.UseRouting();host.UseRateLimiter();host.UseAuthentication();host.UseMiddleware<DatabaseNavigationAccessMiddleware>();host.UseAuthorization();host.MapRazorPages();await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(45));
        try
        {
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};
            var path=$"/Dashboard/hr-manager/interviews?id={id}&Mine=true";
            var response=await client.GetAsync(path);var html=await response.Content.ReadAsStringAsync();Assert.True(response.StatusCode==HttpStatusCode.OK,html);
            Assert.DoesNotContain("SECRET independent",html);Assert.Contains("Candidate authored factual answer",html);Assert.DoesNotContain("candidate"+s.Company+"@invalid.test",html);
            Assert.Contains("questionnaire-answer-grid",html);
            Assert.Contains("<dt>Motivation for this role</dt>",html);
            Assert.DoesNotContain("<h2>Interview schedule</h2>",html);
            Assert.Contains("class=\"interview-stats\"",html);
            Assert.DoesNotContain(">History / archive</a>",html);
            Assert.DoesNotContain(">Schedule interview</a>",html);
            var schedules=await client.GetAsync("/Dashboard/hr-manager/interviews");
            var schedulesHtml=await schedules.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,schedules.StatusCode);
            Assert.Contains("<h2>Interview schedule</h2>",schedulesHtml);Assert.Contains("My interviews",schedulesHtml);Assert.DoesNotContain("<h2>Candidate dossier</h2>",schedulesHtml);
            Assert.DoesNotContain("class=\"interview-stats\"",schedulesHtml);
            var menu=Regex.Match(schedulesHtml,"<details class=\"nav-group\"[^>]*>(.*?)</details>",RegexOptions.Singleline).Value;
            Assert.True(menu.IndexOf("Recruitment Management",StringComparison.Ordinal)<menu.IndexOf("Interview Schedules",StringComparison.Ordinal));
            Assert.True(menu.IndexOf("Interview Schedules",StringComparison.Ordinal)<menu.IndexOf("Recruitment Tools",StringComparison.Ordinal));
            Assert.Contains("href=\"/Dashboard/hr-manager/interviews\"",menu);
            string Hidden(string name)=>WebUtility.HtmlDecode(Regex.Match(html,$"<input[^>]*name=\"{Regex.Escape(name)}\"[^>]*value=\"([^\"]*)\"").Groups[1].Value);
            var token=Hidden("__RequestVerificationToken");Assert.NotEmpty(token);
            var post="/Dashboard/hr-manager/interviews?handler=Scorecard";
            Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync(post,new FormUrlEncodedContent(new Dictionary<string,string>()))).StatusCode);
            response=await client.PostAsync(post,new FormUrlEncodedContent(new Dictionary<string,string>{{"__RequestVerificationToken",token},{"Scorecard.InterviewId",id.ToString()},{"Scorecard.InterviewVersion",Version((await Round(db,id)).RowVersion)},{"Scorecard.Submit","true"}}));
            var invalid=await response.Content.ReadAsStringAsync();Assert.True(response.StatusCode==HttpStatusCode.OK,invalid);Assert.Contains("validation-summary-errors",invalid);Assert.DoesNotContain("SECRET independent",invalid);
            var round=await Round(db,id);var values=new Dictionary<string,string>{{"__RequestVerificationToken",token},{"Scorecard.InterviewId",id.ToString()},{"Scorecard.InterviewVersion",Version(round.RowVersion)},{"Scorecard.Submit","true"},{"Scorecard.RecommendationId",s.Ref["INTERVIEW_RECOMMENDATION:HIRE"].ToString()}};
            // Include the actual form's shared context, including empty optional filters.
            // These must not bind to another form's non-nullable application/vacancy IDs.
            foreach(var key in new[]{"Id","Mode","Mine","Search","Status","VacancyId","ApplicationId","PageNumber"})values[key]=Hidden(key);
            var criteria=InterviewScorecards.Read<InterviewCriterion>(round.CriteriaJson);for(var n=0;n<criteria.Count;n++){values[$"Scorecard.Ratings[{n}].Key"]=criteria[n].Key;values[$"Scorecard.Ratings[{n}].Score"]="4";values[$"Scorecard.Ratings[{n}].Evidence"]="HTTP independent evidence";}
            response=await client.PostAsync(post,new FormUrlEncodedContent(values));
            var postHtml=await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode==HttpStatusCode.Redirect,string.Join(" | ",Regex.Matches(postHtml,"<li>(.*?)</li>",RegexOptions.Singleline).Select(m=>WebUtility.HtmlDecode(m.Groups[1].Value))));
            Assert.True(await db.Set<InterviewFeedback>().AnyAsync(f=>f.InterviewId==id&&f.InterviewerEmployeeId==s.Second&&f.SubmittedAt!=null));
            // Protected endpoint is still scanned, checksum verified and non-cacheable.
            var cvPath=$"/Dashboard/recruitment-document/{cv.Id}?Inline=true";
            response=await client.GetAsync(cvPath);Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.Contains("no-store",response.Headers.CacheControl!.ToString());
            files.Clean=false;Assert.Equal(HttpStatusCode.ServiceUnavailable,(await client.GetAsync(cvPath)).StatusCode);files.Clean=true;
            files.Bytes=[1,2,3];Assert.Equal(HttpStatusCode.Conflict,(await client.GetAsync(cvPath)).StatusCode);files.Present=false;Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(cvPath)).StatusCode);files.Present=true;
            client.DefaultRequestHeaders.Add("X-Interview-Test-User",s.Hr.ToString());
            response=await client.GetAsync("/Dashboard/hr-manager/recruitment/interviews?RecordView=active");
            var recordsHtml=await response.Content.ReadAsStringAsync();Assert.True(response.StatusCode==HttpStatusCode.OK,recordsHtml);
            Assert.Contains("Recruitment record visibility",recordsHtml);Assert.DoesNotContain("<h2>Candidate dossier</h2>",recordsHtml);
            response=await client.GetAsync($"/Dashboard/hr-manager/recruitment/interviews?mode=view&id={id}");
            Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);Assert.Contains("/interviews",response.Headers.Location!.ToString());
            response=await client.GetAsync($"/Dashboard/hr-manager/interviews?id={id}");Assert.True(response.StatusCode==HttpStatusCode.OK,await response.Content.ReadAsStringAsync());Assert.Contains("SECRET independent",await response.Content.ReadAsStringAsync());
            html=await response.Content.ReadAsStringAsync();token=Hidden("__RequestVerificationToken");
            response=await client.PostAsync("/Dashboard/hr-manager/interviews?handler=Manage",new FormUrlEncodedContent(new Dictionary<string,string>{{"Id",id.ToString()},{"version",Version((await Round(db,id)).RowVersion)},{"action","release"},{"__RequestVerificationToken",token}}));
            Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);Assert.NotNull((await Round(db,id)).EvaluationsReleasedAt);
            await Complete(db,s,id);
            response=await client.GetAsync($"/Dashboard/hr-manager/interviews?id={id}&Mode=edit");Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            response=await client.GetAsync("/Dashboard/hr-manager/recruitment-tools/interview-templates");Assert.True(response.StatusCode==HttpStatusCode.OK,await response.Content.ReadAsStringAsync());
            await CheckQuestionnaireAndUploadValidationAsync(client,db,files);
            var reviewForm=new ApplicantFillUpForm{ApplicationId=s.Application,AssignedRecruiterUserId=s.Hr,Status="FILLUP_SUBMITTED",CurrentSubmissionVersion=1,ProgressPercent=100,SubmittedAt=DateTimeOffset.UtcNow,CreatedAt=DateTimeOffset.UtcNow};
            db.Add(reviewForm);await db.SaveChangesAsync();
            var reviewPayload=new RecruitmentInput
            {
                VacancySource="Others",VacancySourceOther="Campus career portal",
                FullName="Fictional Applicant Full",PreferredName="Fic",PersonalEmail="fic@invalid.test",MobileNo="0123456789",HomePhone="0312345678",
                IdentityNumber="900101-14-1234",OldIdentityCardNo="A9988776",DateOfBirth=new DateOnly(1990,1,1),PlaceOfBirth="Ipoh",Age=36,
                Address="123 Main St",PermanentAddress="456 Perm St",CorrespondencePostcode="50000",
                EpfNo="EPF123456",SocsoNo="SOCSO654",IncomeTaxNo="TAX789",EisNo="EIS321",
                BankName="Maybank",BankAccountNumber="1234567890",BankAccountHolderName="Fictional Applicant Full",
                NoticePeriodDays=30,AvailabilityDate=new DateOnly(2026,12,1),ExpectedSalary=5200m,
                CurrentlyPursuingCourse=true,PursuingCourseDetails="Part-time MSc",AcademicHonors="Dean List",
                FamilyMembers=[new FamilyMemberInput{MemberType="Child",Name="Junior Fic",Gender="Male",Age=7,Occupation="Student",Employer="SK Test"}],
                ProfessionalMemberships=[new ProfessionalMembershipInput{Institution="IEEE",GradeOfMembership="Member",DateJoined="01/2023"}],
                CurrentEmployment=new CurrentEmploymentDetailInput{OrganizationName="Current Test Corp",CurrentPosition="Senior QA",CommencingPosition="QA",BasicSalary=4500m,Allowance=300m,LastBonusMonths="2",IsPermanent=false,ReportingTo="CTO",EmployeesSupervised=4,Responsibilities="Own QA",ReasonForLeaving="Growth",ObjectionToContactPresentEmployer=true,ContactPersonAndNo="Jane 019"},
                Health=new CandidateHealthInput{StateOfHealth="Fair",HasMajorIllness=true,MajorIllnessDetails="Asthma",HasHospitalisation=true,HospitalisationDetails="Appendix 2020",HasPerpetualIllness=true,IsPregnant=false,SportsHobbies="Cycling"},
                LanguagesProficiency=[new CandidateLanguageProficiencyInput{Language="Mandarin",WrittenRating=3,SpokenRating=2}],
                OtherInfo=new CandidateOtherInfoInput{HasIrCases=true,IrCaseDetails="Resolved 2021",AppliedOrWorkedHereBefore=true,PreviousPosition="Intern",PreviousPeriodEmployed="2020",HasRelativesInCompany=true,Relatives=[new CompanyRelativeInput{Name="Rel Fic",Designation="Analyst",Relationship="Cousin"}],Directorships=[new CompanyDirectorshipInput{CompanyName="Side Venture",Occupation="Director",DateOfAppointment="2022",TotalSharesHeld="10%",Remark="Passive"}]},
                InformationDeclaration=true,DataConsent=true
            };
            db.Add(new ApplicantFillUpSubmission{FillUpFormId=reviewForm.Id,ApplicationId=s.Application,VersionNo=2,SubmittedAt=DateTimeOffset.UtcNow,CreatedAt=DateTimeOffset.UtcNow,ProtectedPayload=protection.CreateProtector("Recruitment.FillUpSubmission.v1").Protect(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(reviewPayload))});
            await db.SaveChangesAsync();
            var fillUpReviewResp=await client.GetAsync($"/Dashboard/hr-manager/recruitment/employee-fill-up-forms?mode=view&id={reviewForm.Id}");
            var fillUpReviewHtml=await fillUpReviewResp.Content.ReadAsStringAsync();
            Assert.True(fillUpReviewResp.StatusCode==HttpStatusCode.OK,fillUpReviewHtml);
            Assert.DoesNotContain("fillup-legacy-disclosure",fillUpReviewHtml);
            foreach(var expected in new[]{"900101-14-1234","A9988776","0312345678","Ipoh","36","Campus career portal","EPF123456","SOCSO654","TAX789","EIS321","Maybank","1234567890","5,200.00","Junior Fic","IEEE","Part-time MSc","Dean List","Current Test Corp","Senior QA","Own QA","Fair","Asthma","Appendix 2020","Cycling","Mandarin","Resolved 2021","Rel Fic","Side Venture"})
                Assert.Contains(expected,fillUpReviewHtml);
            var dossierResp=await client.GetAsync($"/Dashboard/hr-manager/interviews?id={id}&Tab=dossier");
            var dossierHtml=await dossierResp.Content.ReadAsStringAsync();
            Assert.True(dossierResp.StatusCode==HttpStatusCode.OK,dossierHtml);
            Assert.Contains("fictional.pdf",dossierHtml);
            Assert.Contains("Download CV",dossierHtml);
            Assert.Contains("Preview CV",dossierHtml);
            foreach(var expected in new[]{"900101-14-1234","A9988776","0312345678","Ipoh","36","Campus career portal","EPF123456","SOCSO654","TAX789","EIS321","Maybank","1234567890","5,200.00","Junior Fic","IEEE","Part-time MSc","Dean List","Current Test Corp","Senior QA","Own QA","Fair","Asthma","Appendix 2020","Cycling","Mandarin","Resolved 2021","Rel Fic","Side Venture"})
                Assert.Contains(expected,dossierHtml);
            // Simulate the deployed permission migration: combined modules no longer grant access.
            client.DefaultRequestHeaders.Add("X-Test-Stage-Only","1");
            await CheckCombinedRequisitionHttpAsync(client,db,s);
            await CheckCandidateDetailsHttpAsync(client,s);
            await CheckConvertDossierHttpAsync(client,db,s,protection);
            foreach(var stage in new[]{"RecruitmentOverview","RecruitmentRequisitions","RecruitmentVacancies","RecruitmentCandidates","RecruitmentInterviews","RecruitmentOffers"})
            {
                response=await client.GetAsync($"/Dashboard/{stage}?roleDashboard=hr-manager");
                html=await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode==HttpStatusCode.OK,$"{stage}: {response.StatusCode} {html}");
                Assert.Contains("recruitment-shared.css",html);
                if(stage=="RecruitmentVacancies")Assert.DoesNotContain("+ New vacancy",html);
            }
            if(Environment.GetEnvironmentVariable("HRMS_INTERVIEW_BROWSER_HOLD")=="1")
            {
                await Services(db,s,s.Hr,true,true).Service.ManageInterviewEvaluationAsync(id,Version((await Round(db,id)).RowVersion),"reopen",s.Second,"Browser fixture reopens this fictional scorecard",default);
                // Explicit opt-in keeps only this fictional loopback fixture alive for UI checks.
                Console.WriteLine($"Interview browser fixture: {host.Urls.Single()}/Dashboard/hr-manager/interviews?id={id}; coordinator header {s.Hr}");
                var seconds=int.TryParse(Environment.GetEnvironmentVariable("HRMS_INTERVIEW_BROWSER_SECONDS"),out var requestedSeconds)?Math.Clamp(requestedSeconds,30,600):480;
                await Task.Delay(TimeSpan.FromSeconds(seconds));
            }
        }
        finally{await host.StopAsync();}
    }
}
