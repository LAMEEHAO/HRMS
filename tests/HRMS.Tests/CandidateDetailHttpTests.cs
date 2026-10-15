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
    }
}
