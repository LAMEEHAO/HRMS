using HrmsLogin.Models;
using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class AppraisalTaskTests
{
    [Fact]
    public void Scoring_weights_completion_first_submission_and_approved_quality_separately()
    {
        var items = new TaskScoreItem[]
        {
            new(3, true, false, 4),
            new(1, true, true, 5),
            new(1, false, null, null)
        };
        var result = AppraisalTaskScoring.Calculate(items, new() { Contribution = 20 });
        Assert.Equal(80m, result.Completion);
        Assert.Equal(25m, result.OnTime);
        Assert.Equal(4.25m, result.Quality);
        Assert.Equal(65m, result.Score);
        Assert.Equal(77m, result.Blend(80));
    }

    [Fact]
    public void Missing_signals_are_redistributed_and_unavailable_score_preserves_appraisal()
    {
        var config = new AppraisalTaskPolicy { Contribution = 35 };
        var result = AppraisalTaskScoring.Calculate([new(1, true, true, null)], config);
        Assert.Equal(100m, result.Score);
        Assert.Null(result.Quality);
        result = AppraisalTaskScoring.Calculate([], config);
        Assert.Null(result.Score);
        Assert.Equal(84.82m, result.Blend(84.82m));
    }

    [Fact]
    public void Reporting_scope_follows_direct_and_indirect_links_without_including_self_or_peers()
    {
        TaskPerson[] employees = [new(1, "Manager", null), new(2, "Lead", 1), new(3, "Worker", 2),
            new(4, "Other manager", null), new(5, "Outside employee", 4)];
        Assert.Equal(new long[] { 2, 3 }, AppraisalTaskService.Reports(employees, 1).Order());
        Assert.Empty(AppraisalTaskService.Reports(employees, 3));
        var access = new ModuleAccess(1, "TEAM_TASKS", "Team Tasks", "team-tasks", "My Team",
            false, false, false, false, false, false, "TEAM");
        var actor = new AppraisalActor(1, 1, 1, access);
        Assert.Throws<UnauthorizedAccessException>(() => AppraisalAuthorization.Operation(actor, "create"));
        Assert.Throws<UnauthorizedAccessException>(() => AppraisalAuthorization.Operation(actor, "edit"));
        Assert.Throws<UnauthorizedAccessException>(() => AppraisalAuthorization.Operation(actor, "approve"));
    }

    [Fact]
    public void Reminders_use_company_midnight_instead_of_utc_midnight()
    {
        var deadline = AppraisalTaskReminders.Deadline(new(2026, 11, 20), CompanyTimeService.Resolve("Asia/Kuala_Lumpur"));
        Assert.Equal(new DateTimeOffset(2026, 11, 20, 16, 0, 0, TimeSpan.Zero), deadline);
    }
}
