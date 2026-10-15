using System.Net;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class InterviewWorkflowTests
{
    private async Task CheckCombinedRequisitionHttpAsync(HttpClient client,HrmsDbContext db,Scenario scenario)
    {
        var s = await SeedCombinedRequisition(db,scenario);
        static string Hidden(string html,string name) => WebUtility.HtmlDecode(Regex.Match(html,$"<input[^>]*name=\"{Regex.Escape(name)}\"[^>]*value=\"([^\"]*)\"").Groups[1].Value);
        static string Element(string html,string name) => Regex.Match(html,$"<(?:input|select|textarea)[^>]*name=\"{Regex.Escape(name)}\"[^>]*>").Value;
        void Actor(long actor) { client.DefaultRequestHeaders.Remove("X-Interview-Test-User"); client.DefaultRequestHeaders.Add("X-Interview-Test-User",actor.ToString()); }
        const string path = "/Dashboard/hr-manager/recruitment-workflow/requisitions";
        Actor(s.First);
        var response = await client.GetAsync(path + "?mode=add"); var html = await response.Content.ReadAsStringAsync(); Assert.True(response.StatusCode == HttpStatusCode.OK,html);
        Assert.Contains("Vacancy details",html); Assert.Contains("Job information",html);
        Assert.DoesNotContain("data-recruitment-list",html);
        Assert.DoesNotContain("id=\"recruitment-bulk-archive\"",html);
        Assert.Contains("← Back to list",WebUtility.HtmlDecode(html));
        Assert.True(html.IndexOf("name=\"Input.Notes\"",StringComparison.Ordinal) < html.IndexOf("Vacancy details",StringComparison.Ordinal));
        Assert.True(html.IndexOf("Vacancy details",StringComparison.Ordinal) < html.IndexOf("Submit request",StringComparison.Ordinal));
        Assert.DoesNotContain("Select an approved requisition",html);
        Assert.DoesNotContain("Input.Vacancy.SalaryMinimum",html); // HR-looking cookie claim is not HR membership.
        Assert.DoesNotContain("Input.Vacancy.SalaryMaximum",html);
        var values = new Dictionary<string,string> {
            ["__RequestVerificationToken"] = Hidden(html,"__RequestVerificationToken"), ["Input.CreationKey"] = Hidden(html,"Input.CreationKey"),
            ["Input.Action"] = "submit", ["Input.PositionId"] = s.Position.ToString(), ["Input.Headcount"] = "2",
            ["Input.ReasonId"] = s.Ref["REQUISITION_REASON:NEW_POSITION"].ToString(), ["Input.TargetDate"] = "2027-01-01",
            ["Input.Notes"] = "HTTP justification preserved", ["Input.FirstApproverId"] = s.Hr.ToString(),
            ["Input.Vacancy.Title"] = "Combined HTTP vacancy", ["Input.Vacancy.Description"] = "HTTP job description preserved",
            ["Input.Vacancy.Requirements"] = "", ["Input.Vacancy.OpeningDate"] = "2020-01-01" };
        response = await client.PostAsync(path,new FormUrlEncodedContent(values)); html = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK,html);
        Assert.DoesNotContain("data-recruitment-list",html); // Invalid submissions stay in the editor.
        Assert.Contains("Enter the job requirements before submitting",html);
        Assert.Contains("input-validation-error",Element(html,"Input.Vacancy.Requirements"));
        Assert.Contains("HTTP job description preserved",html);
        values["__RequestVerificationToken"] = Hidden(html,"__RequestVerificationToken"); values["Input.Vacancy.Requirements"] = "HTTP qualifications";
        response = await client.PostAsync(path,new FormUrlEncodedContent(values)); Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
        var location = response.Headers.Location!.ToString();
        var id = long.Parse(Regex.Match(location,"[?&]id=(\\d+)").Groups[1].Value);
        var replay = await client.PostAsync(path,new FormUrlEncodedContent(values)); Assert.Equal(HttpStatusCode.Redirect,replay.StatusCode);
        Assert.False(await db.Set<JobVacancy>().AnyAsync(v => v.RequisitionId == id));
        Actor(s.Hr);
        response = await client.GetAsync(location); html = await response.Content.ReadAsStringAsync(); Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.Contains("disabled",Element(html,"Input.Vacancy.Title")); Assert.DoesNotContain("Complete HR salary range</button>",html);
        response = await client.PostAsync(path,new FormUrlEncodedContent(new Dictionary<string,string> {
            ["__RequestVerificationToken"] = Hidden(html,"__RequestVerificationToken"), ["Input.Id"] = id.ToString(),
            ["Input.RowVersion"] = Hidden(html,"Input.RowVersion"), ["Input.Action"] = "approve" }));
        Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
        response = await client.GetAsync(response.Headers.Location); html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Complete HR salary range</button>",html); Assert.DoesNotContain("disabled",Element(html,"Input.Vacancy.SalaryMinimum"));
        response = await client.PostAsync(path,new FormUrlEncodedContent(new Dictionary<string,string> {
            ["__RequestVerificationToken"] = Hidden(html,"__RequestVerificationToken"), ["Input.Id"] = id.ToString(),
            ["Input.RowVersion"] = Hidden(html,"Input.RowVersion"), ["Input.Action"] = "salary", ["Input.Vacancy.SalaryMinimum"] = "3000", ["Input.Vacancy.SalaryMaximum"] = "6000" }));
        Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
        await RequestAction(db,s,s.Second,id,"approve");
        var vacancy = await db.Set<JobVacancy>().AsNoTracking().SingleAsync(v => v.RequisitionId == id);
        response = await client.GetAsync("/Dashboard/hr-manager/recruitment/job-vacancies?RecordView=all"); html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK,response.StatusCode); Assert.Contains("Combined HTTP vacancy",html); Assert.DoesNotContain("+ New vacancy",html);
        response = await client.GetAsync("/Dashboard/hr-manager/recruitment/job-vacancies?mode=add"); Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
        Assert.Contains("recruitment-workflow/requisitions",response.Headers.Location!.ToString());
        response = await client.GetAsync($"/Dashboard/hr-manager/recruitment/job-vacancies?mode=edit&id={vacancy.Id}"); html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK,response.StatusCode); Assert.Contains("readonly",Element(html,"Input.Title"));
        Assert.DoesNotContain("data-recruitment-list",html);
        Assert.DoesNotContain("id=\"recruitment-bulk-archive\"",html);
        Assert.Contains("← Back to list",WebUtility.HtmlDecode(html));
        Assert.Contains("disabled",Element(html,"Input.SalaryMinimum"));
        Actor(s.First); // Non-HR user still has sensitive access, but salary fields/values must not render.
        response = await client.GetAsync($"/Dashboard/hr-manager/recruitment/job-vacancies?mode=edit&id={vacancy.Id}"); html = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK,html);
        Assert.DoesNotContain("Input.SalaryMinimum",html); Assert.DoesNotContain("Input.SalaryMaximum",html);
        response = await client.GetAsync(location); html = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK,html);
        Assert.DoesNotContain("Input.Vacancy.SalaryMinimum",html); Assert.DoesNotContain("Input.Vacancy.SalaryMaximum",html);
        Actor(s.Hr);
        response = await client.GetAsync($"/Dashboard/hr-manager/recruitment/job-vacancies?mode=edit&id={vacancy.Id}"); html = await response.Content.ReadAsStringAsync();
        response = await client.PostAsync("/Dashboard/hr-manager/recruitment/job-vacancies",new FormUrlEncodedContent(new Dictionary<string,string> {
            ["__RequestVerificationToken"] = Hidden(html,"__RequestVerificationToken"), ["Input.Title"] = "Forged standalone vacancy", ["Input.Status"] = "OPEN" }));
        Assert.Equal(HttpStatusCode.Forbidden,response.StatusCode);
        Assert.Equal(1,await db.Set<JobVacancy>().CountAsync(v => v.RequisitionId == id));
        Assert.Equal("HTTP job description preserved",vacancy.Description);
        await CheckHrReviewHttpAsync(client,db,s);
    }
}
