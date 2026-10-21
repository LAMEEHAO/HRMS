using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace HRMS.Tests;

public sealed partial class InterviewWorkflowTests
{
    private static async Task CheckCandidateDetailsHttpAsync(HttpClient client,Scenario s)
    {
        client.DefaultRequestHeaders.Remove("X-Interview-Test-User");
        client.DefaultRequestHeaders.Add("X-Interview-Test-User",s.Hr.ToString());
        var careers=await client.GetAsync("/careers");
        Assert.Equal(HttpStatusCode.OK,careers.StatusCode);
        Assert.DoesNotContain("/Recruitment/PrivacyNotice",await careers.Content.ReadAsStringAsync());
        var response=await client.GetAsync($"/Dashboard/hr-manager/recruitment/candidates-applicants?mode=view&id={s.Application}");
        var html=await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.Contains("Privacy consent",html);Assert.Contains("Internal record review",html);
        Assert.Contains("candidate-stage-card",html);Assert.Contains("candidate-document-card",html);
        Assert.Contains("candidate-document-actions",html);
        Assert.Matches("<fieldset[^>]*disabled",html);
        Assert.Contains("name=\"Input.DataConsent\"",html);
        Assert.Contains("name=\"Input.Reopen\"",html);
        Assert.DoesNotContain("data-recruitment-list",html);
        Assert.True(Regex.Matches(html,"/Dashboard/recruitment-document/").Count>=2);
        Assert.Contains("/css/recruitment-ui.css",html);
        Assert.Matches("aria-current=\"page\"[^>]*href=\"[^\"]*/recruitment/candidates-applicants",html);
        foreach(var stage in new[]{"RecruitmentCandidates","RecruitmentOffers","RecruitmentInterviews","RecruitmentRequisitions","RecruitmentVacancies"})
        {
            response=await client.GetAsync($"/Dashboard/{stage}?roleDashboard=hr-manager");
            Assert.True(response.StatusCode==HttpStatusCode.OK,await response.Content.ReadAsStringAsync());
        }
        // Render every tab's empty archive with the real Razor application.
        // Search-query translation has a separate pre-existing backend defect.
        foreach(var section in new[]{"job-vacancies","candidates-applicants","employee-fill-up-forms","interviews","job-offers"})
        {
            response=await client.GetAsync($"/Dashboard/hr-manager/recruitment/{section}?RecordView=archived");
            html=await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode==HttpStatusCode.OK,html);
            Assert.Contains($"data-recruitment-section=\"{section}\"",html);
            Assert.Contains("No records to display",html);
            Assert.Contains("Try adjusting your filters",html);
            Assert.Contains("<span>Search</span>",html);
            Assert.DoesNotContain("<details class=\"recruitment-archive-tools\" open",html);
            Assert.Contains("aria-current=\"page\"",html);
            if(section=="interviews")
            {
                Assert.Contains("Interview records, scroll horizontally for more columns",html);
                Assert.Contains("Scroll horizontally to view all interview details",html);
            }
            if(section=="job-offers")
            {
                Assert.DoesNotContain("offer-workflow-settings",html);
                var setupResponse=await client.GetAsync("/Dashboard/OfferApprovalSetup?roleDashboard=hr-manager");
                Assert.Equal(HttpStatusCode.OK,setupResponse.StatusCode);
                var setupHtml=await setupResponse.Content.ReadAsStringAsync();
                Assert.Contains("offer approval workflow",setupHtml);
                Assert.Contains("name=\"OfferWorkflowInput.Id\"",setupHtml);
            }
        }
    }
}
