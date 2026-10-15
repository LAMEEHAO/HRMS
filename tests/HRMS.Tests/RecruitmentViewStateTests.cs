using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class RecruitmentViewStateTests
{
    [Theory]
    [InlineData("job-vacancies")]
    [InlineData("candidates-applicants")]
    [InlineData("employee-fill-up-forms")]
    [InlineData("interviews")]
    [InlineData("job-offers")]
    [InlineData("recruitment-records")]
    public void Recruitment_list_and_record_views_are_mutually_exclusive(string section)
    {
        var page = new RecruitmentModel(null!, null!, null!, null!, null!, null!) { Section = section };
        Assert.False(page.IsRecordOpen);
        foreach (var mode in new[] { "add", "view", "edit", "convert" })
        {
            page.Mode = mode;
            Assert.True(page.IsRecordOpen);
        }
        page.Mode = null;
        page.Input.Id = 42;
        Assert.True(page.IsRecordOpen); // Record-only links must not leak the list below details.
    }

    [Theory]
    [InlineData("requisitions")]
    [InlineData("hiring-requests")]
    [InlineData("job-postings")]
    [InlineData("invitations")]
    public void Workflow_forms_open_explicitly_and_remain_open_after_save(string section)
    {
        var page = new RecruitmentWorkflowModel(null!, null!, null!, null!, null!, null!)
        {
            Section = section,
            Access = new ModuleAccess(1, "TEST", "Test", "recruitment", "Test", true, true, true, true, true, true)
        };
        Assert.False(page.IsRecordOpen);
        page.Mode = "add";
        Assert.True(page.IsRecordOpen);
        page.Mode = null;
        page.Input.Id = 42;
        Assert.True(page.IsRecordOpen);
    }
}
