using System.Text;
using System.Text.Json;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using HrmsLogin.Options;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class EmailTemplateTests
{
    [Fact]
    public async Task Production_password_messages_retain_stored_recipient_single_use_token_and_original_lifetimes()
    {
        var b=await Setup();await using var db=b.Db;var sender=new RecordingEmailSender();
        var resets=new PasswordResetService(db,SqlServerFixture.Hasher,Options.Create(new AuthenticationOptions()));
        var settings=new RecruitmentSettings(db,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Recruitment:PublicBaseUrl","https://hrms.example.invalid"}}).Build());
        var links=new PasswordLinkService(db,resets,sender,settings,NullLogger<PasswordLinkService>.Instance,b.Renderer);
        var id=await fixture.AddUserAsync("email-template-auth-"+Guid.NewGuid()+"@example.invalid");var account=await db.Users.AsNoTracking().SingleAsync(u=>u.Id==id);
        await links.SendResetLinkAsync(account.Email,null,default);var mail=Assert.Single(sender.Messages);Assert.Equal(account.Email,mail.To);Assert.Contains("/ResetPassword?email=",mail.Text);Assert.Contains("&amp;token=",mail.Html);
        var resetLink=mail.Text.Split('\n').Single(x=>x.StartsWith("https://",StringComparison.Ordinal));var token=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(resetLink).Query)["token"].ToString();
        Assert.True(await resets.ResetPasswordAsync(account.Email,token,"Template-QA-Passw0rd!",default));Assert.False(await resets.ResetPasswordAsync(account.Email,token,"Template-QA-Passw0rd!",default));
        var setupId=await fixture.AddUserAsync("email-template-setup-"+Guid.NewGuid()+"@example.invalid");
        Assert.Equal(SetupLinkResult.Sent,await links.SendSetupLinkAsync(setupId,default));Assert.Contains("48 hours",sender.Messages.Last().Text);Assert.Empty(sender.Resets);
        var count=sender.Messages.Count;await links.SendResetLinkAsync("unknown@example.invalid",null,default);Assert.Equal(count,sender.Messages.Count);
    }
    [Fact]
    public async Task Recruitment_invitation_and_interview_contracts_preserve_links_calendar_recipients_and_encrypted_snapshots()
    {
        var b=await Setup();await using var db=b.Db;
        var app=new JobApplication{AppliedCompanyId=b.Company,ApplicationNo="EMAIL-CONTRACT-"+b.Company,CreatedAt=DateTimeOffset.UtcNow};db.Add(app);await db.SaveChangesAsync();
        db.Add(new ApplicantPersonalDetail{ApplicationId=app.Id,FullName="<Candidate> & sample",PersonalEmail="candidate-contract@example.invalid",CreatedAt=DateTimeOffset.UtcNow});await db.SaveChangesAsync();
        await b.Messaging.InviteAsync(b.Company,app,"FILLUP",null,default);await db.SaveChangesAsync();
        var invitation=await db.Set<RecruitmentEmail>().AsNoTracking().SingleAsync(m=>m.CompanyId==b.Company);
        var mail=JsonSerializer.Deserialize<RecruitmentMail>(b.Protection.CreateProtector("Recruitment.Email.v1").Unprotect(invitation.Payload))!;
        Assert.Equal("candidate-contract@example.invalid",mail.To);Assert.Contains("{{RECRUITMENT_PUBLIC_URL}}/Recruitment/Candidate?token=",mail.Body);Assert.DoesNotContain("<Candidate>",mail.Html);Assert.Contains("&lt;Candidate&gt;",mail.Html);Assert.Null(mail.TemplateValues);
        var data=EmailTemplateCatalog.Sample(EmailTemplateCatalog.Find("INTERVIEW_APPOINTMENT"));data["MeetingLink"]="https://meeting.example.invalid/room";
        const string calendar="BEGIN:VCALENDAR\r\nVERSION:2.0\r\nEND:VCALENDAR";
        await b.Messaging.QueueAsync(b.Company,app.Id,"INTERVIEW","email-contract-interview:"+Guid.NewGuid(),new("panel@example.invalid","old","old",calendar,TemplateKey:"INTERVIEW_APPOINTMENT",TemplateValues:data),default);await db.SaveChangesAsync();
        var queued=await db.Set<RecruitmentEmail>().AsNoTracking().SingleAsync(m=>m.CompanyId==b.Company&&m.TemplateCode=="INTERVIEW");
        mail=JsonSerializer.Deserialize<RecruitmentMail>(b.Protection.CreateProtector("Recruitment.Email.v1").Unprotect(queued.Payload))!;
        Assert.Equal(calendar,mail.Calendar);Assert.Equal("panel@example.invalid",mail.To);Assert.Contains("https://meeting.example.invalid/room",mail.Body);Assert.Null(mail.TemplateValues);
    }
}
