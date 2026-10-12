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
        foreach(var sendEmptyDocumentKind in new[]{false,true})
        {
            var scenario=await Seed(db);var app=await db.Set<JobApplication>().SingleAsync(a=>a.Id==scenario.Application);app.StatusId=await Status("SHORTLISTED");
            var token=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
            var invitation=new ApplicationInvitation{ApplicationId=app.Id,Purpose="FILLUP",TokenHash=RecruitmentMessaging.Hash(token),ExpiresAt=DateTimeOffset.UtcNow.AddHours(1),CreatedAt=DateTimeOffset.UtcNow};
            db.Add(invitation);await db.SaveChangesAsync();
            var form=new ApplicantFillUpForm{ApplicationId=app.Id,LatestInvitationId=invitation.Id,AssignedRecruiterUserId=scenario.Hr,Status="FILLUP_INVITED",CreatedAt=DateTimeOffset.UtcNow};
            db.Add(form);await db.SaveChangesAsync();
            var response=await client.GetAsync("/Recruitment/Candidate?token="+token);var html=await response.Content.ReadAsStringAsync();Assert.True(response.StatusCode==HttpStatusCode.OK,html);
            Assert.Contains("Pre-interview questionnaire",html);Assert.DoesNotContain("name=\"DocumentKind\"",html);
            var values=new Dictionary<string,string>{{"Token",token},{"__RequestVerificationToken",Hidden(html,"__RequestVerificationToken")},{"Input.RowVersion",Hidden(html,"Input.RowVersion")},{"operation","submit"},{"Input.InformationDeclaration","true"}};
            foreach(var name in PreInterviewQuestionnaire.RequiredAnswers)values["Input.PreInterview."+name]="Fictional answer: "+name;
            if(sendEmptyDocumentKind)values["DocumentKind"]="";
            var calls=files.StoreCalls;
            response=await client.PostAsync("/Recruitment/Candidate",new FormUrlEncodedContent(values));html=await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode==HttpStatusCode.OK,html);Assert.DoesNotContain("DocumentKind field is required",html);
            Assert.Contains("Your response has been recorded",html);Assert.Equal(calls,files.StoreCalls);
            Assert.Equal("FILLUP_SUBMITTED",(await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleAsync(f=>f.Id==form.Id)).Status);
            var submitted=await db.Set<ApplicantFillUpSubmission>().AsNoTracking().SingleAsync(f=>f.FillUpFormId==form.Id&&f.ApplicationId==app.Id);
            var stored=JsonSerializer.Deserialize<RecruitmentInput>(protection.CreateProtector("Recruitment.FillUpSubmission.v1").Unprotect(submitted.ProtectedPayload))!;
            Assert.Equal("Fictional answer: Motivation",stored.PreInterview!.Motivation);
            Assert.Equal("Fictional candidate",(await db.Set<ApplicantPersonalDetail>().AsNoTracking().SingleAsync(p=>p.ApplicationId==app.Id)).FullName);
            Assert.False(await db.Set<ApplicantDocument>().AnyAsync(d=>d.ApplicationId==app.Id));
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
    }
}
