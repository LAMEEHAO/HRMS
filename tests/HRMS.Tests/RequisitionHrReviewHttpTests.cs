using System.Net;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class InterviewWorkflowTests
{
    private async Task CheckHrReviewHttpAsync(HttpClient client,HrmsDbContext db,Scenario s)
    {
        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null&&!File.Exists(Path.Combine(root.FullName,"Database","099_RequisitionHrReview.sql")))root=root.Parent;
        Assert.NotNull(root);
        var sql="EXEC sys.sp_set_session_context @key=N'HRMS_HrReviewApproved',@value=1;\n"+await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","099_RequisitionHrReview.sql"));
        await db.Database.ExecuteSqlRawAsync(sql);
        try
        {
            db.Add(new RequisitionHrRule{CompanyId=s.Company,ReviewerUserId=s.Hr,CreatedAt=DateTimeOffset.UtcNow});await db.SaveChangesAsync();
            static string Hidden(string html,string name)=>WebUtility.HtmlDecode(Regex.Match(html,$"<input[^>]*name=\"{Regex.Escape(name)}\"[^>]*value=\"([^\"]*)\"").Groups[1].Value);
            static string Element(string html,string name)=>Regex.Match(html,$"<(?:input|select|textarea)[^>]*name=\"{Regex.Escape(name)}\"[^>]*>").Value;
            void Actor(long id){client.DefaultRequestHeaders.Remove("X-Interview-Test-User");client.DefaultRequestHeaders.Add("X-Interview-Test-User",id.ToString());}
            const string path="/Dashboard/hr-manager/recruitment-workflow/requisitions";
            Actor(s.Hr);var listResponse=await client.GetAsync(path);var listHtml=await listResponse.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK,listResponse.StatusCode);Assert.Contains("data-recruitment-list",listHtml);Assert.Contains("aria-label=\"Recruitment record visibility\"",listHtml);
            Actor(s.Hr);var hrDraft=await client.GetAsync(path+"?mode=add");var hrDraftHtml=await hrDraft.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK,hrDraft.StatusCode);Assert.DoesNotContain("Input.Vacancy.SalaryMinimum",hrDraftHtml);Assert.DoesNotContain("Input.Vacancy.SalaryMaximum",hrDraftHtml);
            Actor(s.First);var response=await client.GetAsync(path+"?mode=add");var html=await response.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            Assert.DoesNotContain("data-recruitment-list",html);Assert.Contains("← Back to list",WebUtility.HtmlDecode(html));
            Assert.DoesNotContain("recruitment-back-navigation",html);
            var backLink=WebUtility.HtmlDecode(Regex.Match(html,"<a[^>]*class=\"[^\"]*recruitment-return-link\"[^>]*href=\"([^\"]+)\"").Groups[1].Value);
            Assert.DoesNotContain("mode=",backLink,StringComparison.OrdinalIgnoreCase);Assert.DoesNotContain("id=",backLink,StringComparison.OrdinalIgnoreCase);
            var backResponse=await client.GetAsync(backLink);Assert.Equal(HttpStatusCode.OK,backResponse.StatusCode);Assert.Contains("data-recruitment-list",await backResponse.Content.ReadAsStringAsync());
            Assert.Contains("data-hr-assignment",html);Assert.DoesNotContain("name=\"Input.FirstApproverId\"",html);Assert.DoesNotContain("Input.Vacancy.SalaryMinimum",html);
            response=await client.GetAsync(path+"?handler=HrAssignment&positionId="+s.Position);var assignment=await response.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.Contains("Test member",assignment);
            var values=new Dictionary<string,string>{["__RequestVerificationToken"]=Hidden(html,"__RequestVerificationToken"),["Input.CreationKey"]=Hidden(html,"Input.CreationKey"),["Input.Action"]="submit",
                ["Input.PositionId"]=s.Position.ToString(),["Input.Headcount"]="2",["Input.ReasonId"]=s.Ref["REQUISITION_REASON:NEW_POSITION"].ToString(),["Input.TargetDate"]="2027-01-01",["Input.Notes"]="HR HTTP test",
                ["Input.FirstApproverId"]=s.First.ToString(),["Input.Vacancy.Title"]="HR reviewed HTTP vacancy",["Input.Vacancy.Description"]="HTTP description",["Input.Vacancy.Requirements"]="HTTP qualifications",["Input.Vacancy.OpeningDate"]="2020-01-01"};
            response=await client.PostAsync(path,new FormUrlEncodedContent(values));Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);var location=response.Headers.Location!.ToString();
            var id=long.Parse(Regex.Match(location,"[?&]id=(\\d+)").Groups[1].Value);Assert.Equal(s.Hr,(await Request(db,id)).FirstApproverId);
            response=await client.GetAsync(location);html=await response.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            Assert.DoesNotContain("data-recruitment-list",html);Assert.DoesNotContain("id=\"recruitment-bulk-archive\"",html);
            Assert.DoesNotContain("Input.ApprovalComment",html);Assert.DoesNotContain("Input.NewReviewerId",html);Assert.DoesNotContain("Administrator actions",html);
            Actor(s.Second);response=await client.GetAsync(location);html=await response.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            Assert.Contains("Administrator actions",html);Assert.DoesNotContain("open",Regex.Match(html,"<details[^>]*class=\"recruitment-admin-actions\"[^>]*>").Value);
            Assert.Contains("Input.ReassignmentReason",html);Assert.DoesNotContain("Input.ApprovalComment",html);
            response=await client.PostAsync(path,new FormUrlEncodedContent(new Dictionary<string,string>{
                ["__RequestVerificationToken"]=Hidden(html,"__RequestVerificationToken"),["Input.Id"]=id.ToString(),
                ["Input.RowVersion"]=Hidden(html,"Input.RowVersion"),["Input.Action"]="reassign",["Input.NewReviewerId"]=s.Hr.ToString(),["Input.ReassignmentReason"]=""}));
            html=await response.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            Assert.Contains("Enter a reassignment reason",html);Assert.Contains("open",Regex.Match(html,"<details[^>]*class=\"recruitment-admin-actions\"[^>]*>").Value);
            Assert.Contains("value=\"HR reviewed HTTP vacancy\"",Element(html,"Input.Vacancy.Title"));
            Actor(s.Hr);response=await client.GetAsync(location);html=await response.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            Assert.Contains("Complete HR review &amp; send for approval",html);Assert.Contains("Return for changes",html);Assert.DoesNotContain("disabled",Element(html,"Input.Vacancy.SalaryMinimum"));Assert.Contains("disabled",Element(html,"Input.Vacancy.Title"));
            async Task<HttpResponseMessage> Post(string action,string? reason=null,string? min=null,string? max=null)
            {
                var form=new Dictionary<string,string>{["__RequestVerificationToken"]=Hidden(html,"__RequestVerificationToken"),["Input.Id"]=id.ToString(),["Input.RowVersion"]=Hidden(html,"Input.RowVersion"),["Input.Action"]=action};
                if(reason!=null)form["Input.ApprovalComment"]=reason;if(min!=null)form["Input.Vacancy.SalaryMinimum"]=min;if(max!=null)form["Input.Vacancy.SalaryMaximum"]=max;
                return await client.PostAsync(path,new FormUrlEncodedContent(form));
            }
            response=await Post("hr-complete");html=await response.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.Contains("Complete both proposed salary",html);Assert.Contains("input-validation-error",Element(html,"Input.Vacancy.SalaryMinimum"));
            response=await Post("hr-return","Please clarify job requirements");Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
            Actor(s.First);response=await client.GetAsync(location);html=await response.Content.ReadAsStringAsync();Assert.Contains("Please clarify job requirements",html);Assert.DoesNotContain("disabled",Element(html,"Input.Vacancy.Title"));Assert.DoesNotContain("Input.Vacancy.SalaryMinimum",html);
            values["__RequestVerificationToken"]=Hidden(html,"__RequestVerificationToken");values["Input.Id"]=id.ToString();values["Input.RowVersion"]=Hidden(html,"Input.RowVersion");
            response=await client.PostAsync(path,new FormUrlEncodedContent(values));Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
            Actor(s.Hr);response=await client.GetAsync(location);html=await response.Content.ReadAsStringAsync();response=await Post("hr-complete",min:"3000",max:"6000");Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
            response=await client.GetAsync(location);html=await response.Content.ReadAsStringAsync();Assert.Contains("disabled",Element(html,"Input.Vacancy.SalaryMinimum"));Assert.DoesNotContain("value=\"hr-complete\"",html);Assert.Contains("pending management approval",html);
            Assert.False(await db.Set<JobVacancy>().AnyAsync(v=>v.RequisitionId==id));
        }
        finally
        {
            db.ChangeTracker.Clear();await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_dropextendedproperty @name=N'HRMS_WorkflowVersion',@level0type=N'SCHEMA',@level0name=N'dbo',@level1type=N'TABLE',@level1name=N'requisition_hr_routes'");
        }
    }
}
