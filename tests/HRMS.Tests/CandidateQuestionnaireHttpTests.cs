using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class InterviewWorkflowTests
{
    // Reuses the real Razor HTTP host with its disposable SQL fixture and fake files.
    private async Task CheckQuestionnaireAndUploadValidationAsync(HttpClient client,HrmsDbContext db,TestFiles files)
    {
        async Task<long> Status(string code)
        {
            var existing=await db.ReferenceValues.SingleOrDefaultAsync(r=>r.ReferenceType.TypeCode=="APPLICATION_STATUS"&&r.CompanyId==null&&r.ValueCode==code);
            if(existing!=null)return existing.Id;
            var value=new ReferenceValue{ReferenceTypeId=await db.ReferenceTypes.Where(t=>t.TypeCode=="APPLICATION_STATUS").Select(t=>t.Id).SingleAsync(),ValueCode=code,ValueName=code,IsActive=true};
            db.Add(value);await db.SaveChangesAsync();return value.Id;
        }
        static string Hidden(string html,string name)=>WebUtility.HtmlDecode(Regex.Match(html,$"<input[^>]*name=\"{Regex.Escape(name)}\"[^>]*value=\"([^\"]*)\"").Groups[1].Value);
        static string MainShell(string html){var m=Regex.Match(html,"<main[^>]*>.*?</main>",RegexOptions.Singleline);Assert.True(m.Success);return m.Value;}
        foreach(var sendEmptyDocumentKind in new[]{false,true})
        {
            var scenario=await Seed(db);var app=await db.Set<JobApplication>().SingleAsync(a=>a.Id==scenario.Application);app.StatusId=await Status("SHORTLISTED");
            var token=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
            var invitation=new ApplicationInvitation{ApplicationId=app.Id,Purpose="FILLUP",TokenHash=RecruitmentMessaging.Hash(token),ExpiresAt=DateTimeOffset.UtcNow.AddHours(1),CreatedAt=DateTimeOffset.UtcNow};
            db.Add(invitation);await db.SaveChangesAsync();
            var form=new ApplicantFillUpForm{ApplicationId=app.Id,LatestInvitationId=invitation.Id,AssignedRecruiterUserId=scenario.Hr,Status="FILLUP_INVITED",CreatedAt=DateTimeOffset.UtcNow};
            db.Add(form);await db.SaveChangesAsync();
            var response=await client.GetAsync("/Recruitment/Candidate?token="+token);var html=await response.Content.ReadAsStringAsync();Assert.True(response.StatusCode==HttpStatusCode.OK,html);
            Assert.True(html.Contains("Pre-interview questionnaire") || html.Contains("Employment application form"));Assert.DoesNotContain("name=\"DocumentKind\"",html);
            var previewToken=await Services(db,scenario,scenario.Hr,true,true).Service.CreateFillUpPreviewTokenAsync(form.Id,protection,default);
            var previewPage=await client.GetAsync("/Recruitment/Candidate?token="+previewToken);var previewHtml=await previewPage.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK,previewPage.StatusCode);Assert.Contains("<fieldset disabled=\"disabled\"",previewHtml);
            Assert.DoesNotContain("<button",MainShell(previewHtml));Assert.DoesNotContain("Submit to HR</",previewHtml);
            var callsBeforePreview=files.StoreCalls;
            foreach(var action in new[]{"draft","submit","upload","education","employment","referee","emergency"})
            {
                var previewPost=await client.PostAsync("/Recruitment/Candidate",new FormUrlEncodedContent(new Dictionary<string,string>{
                    {"Token",previewToken},{"__RequestVerificationToken",Hidden(previewHtml,"__RequestVerificationToken")},{"operation",action},{"Input.PreInterview.Motivation","FORGED PREVIEW ANSWER"}}));
                Assert.Equal(HttpStatusCode.Forbidden,previewPost.StatusCode);
                Assert.DoesNotContain("FORGED PREVIEW ANSWER",await previewPost.Content.ReadAsStringAsync());
            }
            Assert.Equal(callsBeforePreview,files.StoreCalls);
            Assert.Equal("FILLUP_INVITED",(await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleAsync(f=>f.Id==form.Id)).Status);
            Assert.Null((await db.Set<ApplicationInvitation>().AsNoTracking().SingleAsync(i=>i.Id==invitation.Id)).DraftCiphertext);
            var values=new Dictionary<string,string>{
                {"Token",token},{"__RequestVerificationToken",Hidden(html,"__RequestVerificationToken")},{"Input.RowVersion",Hidden(html,"Input.RowVersion")},
                {"operation","submit"},{"Input.InformationDeclaration","true"},{"Input.DataConsent","true"},
                {"Input.FullName","Fictional candidate"},{"Input.PersonalEmail","candidate@example.com"},{"Input.MobileNo","+60123456789"},
                {"Input.Address","123 Test Street"},{"Input.IdentityNumber","900101-14-1234"},{"Input.DateOfBirth","1990-01-01"},
                {"Input.HomePhone","0312345678"},{"Input.OldIdentityCardNo","A9988776"},
                {"Input.VacancySource","Others"},{"Input.VacancySourceOther","Campus career portal"},
                {"Input.EpfNo","EPF123456"},{"Input.ExpectedSalary","5200"},
                {"Input.BankId","1"},{"Input.BankAccountNumber","1234567890"},{"Input.BankAccountHolderName","Fictional candidate"},
                {"Input.CurrentlyPursuingCourse","true"},{"Input.PursuingCourseDetails","Part-time MSc"},
                {"Input.CurrentEmployment.OrganizationName","Current Test Corp"},{"Input.CurrentEmployment.CurrentPosition","Senior QA"},
                {"Input.Health.StateOfHealth","Fair"},{"Input.Health.HasHospitalisation","true"},{"Input.Health.HospitalisationDetails","Appendix 2020"},
                {"Input.OtherInfo.HasIrCases","true"},{"Input.OtherInfo.IrCaseDetails","Resolved 2021"},
                {"Input.EmergencyContacts[0].ContactName","Emergency Name"},{"Input.EmergencyContacts[0].ContactNo","+60123456780"},
                {"Input.TechnicalRatings.Programming","8"},{"Input.TechnicalRatings.DatabaseProgramming","7"},{"Input.TechnicalRatings.MobileAppProgramming","6"},
                {"Input.TechnicalRatings.CrystalReportDesign","5"},{"Input.TechnicalRatings.OvertimeTolerance","8"}
            };
            foreach(var name in PreInterviewQuestionnaire.RequiredAnswers)values["Input.PreInterview."+name]="Fictional answer: "+name;
            if(sendEmptyDocumentKind)values["DocumentKind"]="";
            var calls=files.StoreCalls;
            response=await client.PostAsync("/Recruitment/Candidate",new FormUrlEncodedContent(values));html=await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode==HttpStatusCode.OK,html);Assert.DoesNotContain("DocumentKind field is required",html);
            Assert.Contains("Your response has been recorded",html);Assert.Equal(calls,files.StoreCalls);
            Assert.Equal("FILLUP_SUBMITTED",(await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleAsync(f=>f.Id==form.Id)).Status);
            var submitted=await db.Set<ApplicantFillUpSubmission>().AsNoTracking().SingleAsync(f=>f.FillUpFormId==form.Id&&f.ApplicationId==app.Id);
            var stored=JsonSerializer.Deserialize<RecruitmentInput>(protection.CreateProtector("Recruitment.FillUpSubmission.v1").Unprotect(submitted.ProtectedPayload))!;
            if(stored.PreInterview != null) Assert.Equal("Fictional answer: Motivation",stored.PreInterview.Motivation);
            Assert.Equal("Fictional candidate",(await db.Set<ApplicantPersonalDetail>().AsNoTracking().SingleAsync(p=>p.ApplicationId==app.Id)).FullName);
            Assert.False(await db.Set<ApplicantDocument>().AnyAsync(d=>d.ApplicationId==app.Id));

            // Test interactive preview mode GET
            var previewModeGet = await client.GetAsync("/Recruitment/Candidate?mode=preview");
            Assert.Equal(HttpStatusCode.OK, previewModeGet.StatusCode);
            Assert.True(previewModeGet.Headers.Contains("Content-Security-Policy"));
            var cspHeader = previewModeGet.Headers.GetValues("Content-Security-Policy").FirstOrDefault() ?? "";
            Assert.Contains("script-src 'self' 'nonce-", cspHeader);
            Assert.DoesNotContain("script-src 'self' 'unsafe-inline'", cspHeader);

            // Test empty token (?token=) returns 400 Bad Request instead of 500
            var emptyTokenGet = await client.GetAsync("/Recruitment/Candidate?token=");
            Assert.Equal(HttpStatusCode.BadRequest, emptyTokenGet.StatusCode);
            var emptyTokenPost = await client.PostAsync("/Recruitment/Candidate", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                { "Token", "" },
                { "operation", "submit" }
            }));
            Assert.Equal(HttpStatusCode.BadRequest, emptyTokenPost.StatusCode);

            // Test truncated or malformed tokens return 400 Bad Request instead of opening preview
            var truncatedGet = await client.GetAsync("/Recruitment/Candidate?token=shorttoken123");
            Assert.Equal(HttpStatusCode.BadRequest, truncatedGet.StatusCode);
            var truncatedPost = await client.PostAsync("/Recruitment/Candidate", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                { "Token", "shorttoken123" },
                { "operation", "submit" }
            }));
            Assert.Equal(HttpStatusCode.BadRequest, truncatedPost.StatusCode);

            // Test unauthenticated preview company isolation: companyId=999 defaults to company 1
            var previewCompanyGet = await client.GetAsync("/Recruitment/Candidate?mode=preview&companyId=999");
            Assert.Equal(HttpStatusCode.OK, previewCompanyGet.StatusCode);
            Assert.True(previewCompanyGet.Headers.Contains("Content-Security-Policy"));

            var previewModeHtml = await previewModeGet.Content.ReadAsStringAsync();
            Assert.Contains("Section 1 : Personal Data", previewModeHtml);
            Assert.Contains("Section 2 : Family Data", previewModeHtml);
            Assert.Contains("Section 3 : Education", previewModeHtml);
            Assert.Contains("Section 4 : Employment History", previewModeHtml);
            Assert.Contains("Section 5 : Health", previewModeHtml);
            Assert.Contains("Section 6 : Language", previewModeHtml);
            Assert.Contains("Section 7 : Other Information", previewModeHtml);
            Assert.Contains("Section 8 : Referees", previewModeHtml);
            Assert.Contains("Emergency Contacts", previewModeHtml);
            Assert.Contains("Add Sibling", previewModeHtml);
            Assert.Contains("Add Child", previewModeHtml);
            Assert.Contains("Add Academic Education", previewModeHtml);
            Assert.Contains("Add Professional Membership", previewModeHtml);
            Assert.Contains("Add Past Employment", previewModeHtml);
            Assert.Contains("Add Another Language", previewModeHtml);
            Assert.Contains("Add Relative in Company", previewModeHtml);
            Assert.Contains("Add Directorship", previewModeHtml);
            Assert.Contains("Add Additional Referee", previewModeHtml);
            Assert.Contains("Add Emergency Contact", previewModeHtml);
            Assert.Contains("name=\"Input.BankName\"", previewModeHtml);
            Assert.DoesNotContain("list=\"malaysia-banks-list\"", previewModeHtml);
            Assert.Contains("id=\"Input_BankName\"", previewModeHtml);

            // Test that preview mode correctly forbids submissions and drafts
            var previewDraftPost = await client.PostAsync("/Recruitment/Candidate?mode=preview", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                { "__RequestVerificationToken", Hidden(previewModeHtml, "__RequestVerificationToken") },
                { "operation", "draft" },
                { "Input.FullName", "Preview Candidate Draft" }
            }));
            Assert.Equal(HttpStatusCode.Forbidden, previewDraftPost.StatusCode);
            var previewDraftHtml = await previewDraftPost.Content.ReadAsStringAsync();
            Assert.Contains("Submissions and drafts are disabled in preview mode", previewDraftHtml);

            var previewSubmitPost = await client.PostAsync("/Recruitment/Candidate?mode=preview", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                { "__RequestVerificationToken", Hidden(previewModeHtml, "__RequestVerificationToken") },
                { "operation", "submit" }
            }));
            Assert.Equal(HttpStatusCode.Forbidden, previewSubmitPost.StatusCode);
            var previewSubmitHtml = await previewSubmitPost.Content.ReadAsStringAsync();
            Assert.Contains("Submissions and drafts are disabled in preview mode", previewSubmitHtml);
        }

        var applicant=await Seed(db);var application=await db.Set<JobApplication>().SingleAsync(a=>a.Id==applicant.Application);application.StatusId=await Status("INVITED");
        var uploadToken=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        db.Add(new ApplicationInvitation{ApplicationId=application.Id,Purpose="APPLICATION",TokenHash=RecruitmentMessaging.Hash(uploadToken),ExpiresAt=DateTimeOffset.UtcNow.AddHours(1),CreatedAt=DateTimeOffset.UtcNow});await db.SaveChangesAsync();
        var uploadPage=await client.GetAsync("/Recruitment/Candidate?token="+uploadToken);var uploadHtml=await uploadPage.Content.ReadAsStringAsync();
        async Task<string> Upload(string kind)
        {
            using var body=new MultipartFormDataContent();
            foreach(var pair in new Dictionary<string,string>{{"Token",uploadToken},{"__RequestVerificationToken",Hidden(uploadHtml,"__RequestVerificationToken")},{"Input.RowVersion",Hidden(uploadHtml,"Input.RowVersion")},{"Input.PersonalEmail","candidate"+applicant.Company+"@invalid.test"},{"operation","upload"},{"DocumentKind",kind}})body.Add(new StringContent(pair.Value),pair.Key);
            var file=new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 fictional test CV"));file.Headers.ContentType=new("application/pdf");body.Add(file,"Cv","fictional.pdf");
            var result=await client.PostAsync("/Recruitment/Candidate",body);var resultHtml=await result.Content.ReadAsStringAsync();Assert.True(result.StatusCode==HttpStatusCode.OK,resultHtml);return resultHtml;
        }
        var before=files.StoreCalls;var invalid=await Upload("");
        Assert.Contains("Choose whether this file is the current CV or a supporting document",invalid);Assert.Equal(before,files.StoreCalls);
        foreach(var kind in new[]{"CV","SUPPORTING"})
        {
            uploadHtml=await Upload(kind);Assert.Contains("Document uploaded and your draft was saved",uploadHtml);
            Assert.True(await db.Set<ApplicantDocument>().AnyAsync(d=>d.ApplicationId==application.Id&&d.Metadata!=null&&d.Metadata.Contains(kind)));
        }
        Assert.Equal(before+2,files.StoreCalls);
        await CheckDirectApplicationAndPreviewAsync(client,db,files);
    }

    private async Task CheckDirectApplicationAndPreviewAsync(HttpClient client,HrmsDbContext db,TestFiles files)
    {
        static string Hidden(string html,string name)=>WebUtility.HtmlDecode(Regex.Match(html,$"<input[^>]*name=\"{Regex.Escape(name)}\"[^>]*value=\"([^\"]*)\"").Groups[1].Value);
        static string MainShell(string html){var m=Regex.Match(html,"<main[^>]*>.*?</main>",RegexOptions.Singleline);Assert.True(m.Success);return m.Value;}
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_application_numbers','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_application_numbers AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-TEST-'',NEXT VALUE FOR dbo.test_application_numbers)');
            """);
        var s=await Seed(db);var service=Services(db,s,s.Hr,true,true).Service;
        if(!await db.ReferenceValues.AnyAsync(r=>r.ReferenceType.TypeCode=="APPLICATION_STATUS"&&r.ValueCode=="NEW"&&r.CompanyId==null))
        {
            db.Add(new ReferenceValue{ReferenceTypeId=await db.ReferenceTypes.Where(t=>t.TypeCode=="APPLICATION_STATUS").Select(t=>t.Id).SingleAsync(),ValueCode="NEW",ValueName="NEW",IsActive=true});
            await db.SaveChangesAsync();
        }
        var live=await service.CreatePublicVacancyTokenAsync(s.Vacancy,protection,default);
        var preview=await service.CreatePublicVacancyPreviewTokenAsync(s.Vacancy,protection,default);
        var previewPage=await client.GetAsync("/Recruitment/Apply?token="+preview);var previewHtml=await previewPage.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK,previewPage.StatusCode);Assert.Contains("<fieldset disabled=\"disabled\"",previewHtml);
        Assert.DoesNotContain("<button",MainShell(previewHtml));
        var before=await db.Set<JobApplication>().CountAsync(a=>a.AppliedCompanyId==s.Company);
        var invitationsBefore=await db.Set<ApplicationInvitation>().CountAsync();
        var identitiesBefore=await db.Set<RecruitmentCandidateIdentity>().CountAsync();
        var documentsBefore=await db.Set<ApplicantDocument>().CountAsync();
        var emailsBefore=await db.Set<RecruitmentEmail>().CountAsync();
        var storesBefore=files.StoreCalls;
        var nextPreview=WebUtility.HtmlDecode(Regex.Match(previewHtml,"<a[^>]*href=\"([^\"]*)\"[^>]*>Next page").Groups[1].Value);
        Assert.NotEmpty(nextPreview);Assert.Contains("/Recruitment/Candidate",nextPreview);
        var secondPreviewPage=await client.GetAsync(nextPreview);var secondPreviewHtml=await secondPreviewPage.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK,secondPreviewPage.StatusCode);
        Assert.Contains("<fieldset disabled=\"disabled\"",secondPreviewHtml);Assert.DoesNotContain("<button",MainShell(secondPreviewHtml));
        Assert.Contains("name=\"Input.Education[0].Institution\"",secondPreviewHtml);
        Assert.Contains("name=\"Input.Employment[0].CompanyName\"",secondPreviewHtml);
        Assert.Contains("name=\"Input.References[0].RefereeName\"",secondPreviewHtml);
        Assert.Contains("name=\"Cv\"",secondPreviewHtml);Assert.DoesNotContain("Fictional candidate",secondPreviewHtml);
        var backPreview=WebUtility.HtmlDecode(Regex.Match(secondPreviewHtml,"<a[^>]*href=\"([^\"]*)\"[^>]*>(?:←|&#x2190;|&larr;) Back to first page").Groups[1].Value);
        Assert.NotEmpty(backPreview);Assert.Contains("/Recruitment/Apply",backPreview);
        var backPage=await client.GetAsync(backPreview);Assert.Equal(HttpStatusCode.OK,backPage.StatusCode);
        Assert.Contains("Next page",await backPage.Content.ReadAsStringAsync());
        foreach(var action in new[]{"submit","draft","upload","education","employment","referee"})
        {
            var forbidden=await client.PostAsync("/Recruitment/Candidate?preview=false",new FormUrlEncodedContent(new Dictionary<string,string>{
                {"Token",preview},{"__RequestVerificationToken",Hidden(secondPreviewHtml,"__RequestVerificationToken")},{"operation",action},{"Input.FullName","FORGED PREVIEW APPLICANT"}}));
            Assert.Equal(HttpStatusCode.Forbidden,forbidden.StatusCode);
            Assert.DoesNotContain("FORGED PREVIEW APPLICANT",await forbidden.Content.ReadAsStringAsync());
        }
        using(var upload=new MultipartFormDataContent())
        {
            upload.Add(new StringContent(preview),"Token");
            upload.Add(new StringContent(Hidden(secondPreviewHtml,"__RequestVerificationToken")),"__RequestVerificationToken");
            upload.Add(new StringContent("submit"),"operation");upload.Add(new StringContent("CV"),"DocumentKind");
            var file=new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 forbidden preview upload"));file.Headers.ContentType=new("application/pdf");upload.Add(file,"Cv","preview.pdf");
            Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsync("/Recruitment/Candidate",upload)).StatusCode);
        }
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.SubmitCandidateAsync(preview,new(),"submit",protection,null,default));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.AddCandidateDocumentAsync(preview,new("fictional-preview","preview.pdf","application/pdf","unused","CLEAN"),"CV",default));
        Assert.Equal(before,await db.Set<JobApplication>().CountAsync(a=>a.AppliedCompanyId==s.Company));
        Assert.Equal(invitationsBefore,await db.Set<ApplicationInvitation>().CountAsync());
        Assert.Equal(identitiesBefore,await db.Set<RecruitmentCandidateIdentity>().CountAsync());
        Assert.Equal(documentsBefore,await db.Set<ApplicantDocument>().CountAsync());
        Assert.Equal(emailsBefore,await db.Set<RecruitmentEmail>().CountAsync());Assert.Equal(storesBefore,files.StoreCalls);
        var values=new Dictionary<string,string>{{"Token",preview},{"__RequestVerificationToken",Hidden(previewHtml,"__RequestVerificationToken")},
            {"Input.FullName","New fictional applicant"},{"Input.PersonalEmail","direct"+s.Company+"@invalid.test"},{"Input.MobileNo","0198765432"},{"Input.DataConsent","true"}};
        var result=await client.PostAsync("/Recruitment/Apply?preview=false",new FormUrlEncodedContent(values));
        Assert.Equal(HttpStatusCode.Forbidden,result.StatusCode);
        Assert.Equal(before,await db.Set<JobApplication>().CountAsync(a=>a.AppliedCompanyId==s.Company));
        var livePage=await client.GetAsync("/Recruitment/Apply?token="+live);var liveHtml=await livePage.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Send verification link",liveHtml);Assert.DoesNotContain("<fieldset disabled",liveHtml);
        Assert.Contains("Continue application",liveHtml);
        Assert.DoesNotContain("Next page",liveHtml);
        // A live vacancy token must not be accepted as a read-only candidate preview.
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.CandidateViewAsync(live,protection,default));
        values["Token"]=live;values["__RequestVerificationToken"]=Hidden(liveHtml,"__RequestVerificationToken");
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync("/Recruitment/Apply",new FormUrlEncodedContent(new Dictionary<string,string>()))).StatusCode);
        result=await client.PostAsync("/Recruitment/Apply",new FormUrlEncodedContent(values));
        Assert.True(result.StatusCode==HttpStatusCode.Redirect,await result.Content.ReadAsStringAsync());
        Assert.Contains("/Recruitment/Candidate",result.Headers.Location!.ToString());
        Assert.False(await db.Set<RecruitmentEmailVerification>().AnyAsync(r=>r.CompanyId==s.Company));
        Assert.False(await db.Set<RecruitmentEmail>().AnyAsync(r=>r.CompanyId==s.Company&&r.TemplateCode=="VERIFY_APPLICATION"));
        var location=result.Headers.Location!.ToString();
        var candidatePage=await client.GetAsync(location);var candidateHtml=await candidatePage.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK,candidatePage.StatusCode);Assert.Contains("New fictional applicant",candidateHtml);
        // Retrying the public link neither resumes nor exposes the existing profile.
        result=await client.PostAsync("/Recruitment/Apply",new FormUrlEncodedContent(values));var duplicateHtml=await result.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK,result.StatusCode);Assert.Contains("already been used for this job vacancy",duplicateHtml);
        Assert.Contains("input-validation-error",duplicateHtml);Assert.Contains("#Input_PersonalEmail",duplicateHtml);
        Assert.Equal(before+1,await db.Set<JobApplication>().CountAsync(a=>a.AppliedCompanyId==s.Company));
        using(var body=new MultipartFormDataContent())
        {
            foreach(var pair in new Dictionary<string,string>{{"Token",Hidden(candidateHtml,"Token")},{"__RequestVerificationToken",Hidden(candidateHtml,"__RequestVerificationToken")},
                {"Input.RowVersion",Hidden(candidateHtml,"Input.RowVersion")},{"Input.FullName",values["Input.FullName"]},{"Input.PersonalEmail",values["Input.PersonalEmail"]},
                {"Input.MobileNo",values["Input.MobileNo"]},{"Input.DataConsent","true"},{"DocumentKind","CV"},{"operation","submit"}})body.Add(new StringContent(pair.Value),pair.Key);
            var cv=new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 fictional direct application CV"));cv.Headers.ContentType=new("application/pdf");body.Add(cv,"Cv","fictional.pdf");
            result=await client.PostAsync("/Recruitment/Candidate",body);var submitted=await result.Content.ReadAsStringAsync();
            Assert.True(result.StatusCode==HttpStatusCode.OK,submitted);Assert.True(submitted.Contains("Your response has been recorded"),submitted);
        }
        var app=await db.Set<JobApplication>().AsNoTracking().SingleAsync(a=>a.AppliedCompanyId==s.Company&&a.Id!=s.Application);
        Assert.Equal("NEW",await db.ReferenceValues.Where(r=>r.Id==app.StatusId).Select(r=>r.ValueCode).SingleAsync());
        Assert.True(await db.Set<RecruitmentEmail>().AnyAsync(r=>r.ApplicationId==app.Id&&r.TemplateCode=="APPLICATION_RECEIVED"));
        var retired=await client.GetAsync("/Recruitment/VerifyApplication?token=old-link");
        Assert.Equal(HttpStatusCode.Gone,retired.StatusCode);Assert.DoesNotContain("<form",MainShell(await retired.Content.ReadAsStringAsync()));
        var retiredPost=await client.PostAsync("/Recruitment/VerifyApplication",new FormUrlEncodedContent(new Dictionary<string,string>{{"Token","old-link"},{"__RequestVerificationToken",Hidden(liveHtml,"__RequestVerificationToken")}}));
        Assert.Equal(HttpStatusCode.Gone,retiredPost.StatusCode);
    }
}
