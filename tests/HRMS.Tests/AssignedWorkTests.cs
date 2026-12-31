using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Xunit;

namespace HRMS.Tests;

public sealed class AssignedWorkTests
{
    [Theory]
    [InlineData("review-subordinates", "/Dashboard/Appraisals", "Id")]
    [InlineData("assigned-360-reviews", "/Dashboard/Feedback", "Review")]
    [InlineData("assigned-peer-reviews", "/Dashboard/Feedback", "Review")]
    public void Single_task_opens_the_authorized_destination(string section, string page, string key)
    {
        var task = new AssignedWorkItem(17, section, "Sample", "Test round", null, "Review");
        var redirect = Assert.IsType<RedirectToPageResult>(AssignedWorkModel.OpenPending("employee", [task]));
        Assert.Equal(page, redirect.PageName);
        Assert.Equal(section, redirect.RouteValues!["section"]);
        Assert.Equal(17L, redirect.RouteValues[key]);
    }

    [Fact]
    public void Mixed_tasks_stay_in_the_queue_and_sort_by_deadline()
    {
        var appraisal = new AssignedWorkItem(1, "team-appraisals", "Sample", "Test cycle", new DateOnly(2026, 12, 31), "Review goals");
        var feedback = new AssignedWorkItem(1, "assigned-360-reviews", null, "Test round", new DateOnly(2026, 12, 28), "360° Feedback");
        var undated = appraisal with { Id = 2, Due = null };

        var sorted = AssignedWorkService.Order([undated, appraisal, feedback]);
        Assert.Equal(new[] { feedback, appraisal, undated }, sorted);
        Assert.IsType<PageResult>(AssignedWorkModel.OpenPending("employee", sorted));
        Assert.IsType<PageResult>(AssignedWorkModel.OpenPending("employee", []));
    }
}
