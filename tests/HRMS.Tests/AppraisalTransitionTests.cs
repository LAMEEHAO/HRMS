using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services;
using Xunit;
namespace HRMS.Tests;
public sealed class AppraisalTransitionTests
{
    [Fact]
    public void Cycle_query_uses_stored_manager_data_without_mapping_the_computed_list()
    {
        using var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>()
            .UseSqlServer("Server=localhost;Database=QueryTranslationOnly;Integrated Security=true").Options);

        var sql = db.Set<AppraisalCycle>().AsNoTracking().ToQueryString();

        Assert.Contains("[cycle_managers_json]", sql);
        Assert.DoesNotContain("[cycle_manager_ids]", sql);
    }

    [Fact]
    public void Explicit_cycle_managers_exclude_the_creator_until_selected()
    {
        var cycle = new AppraisalCycle { CreatedBy = 1, CycleManagersJson = "[2,3]" };
        Assert.False(cycle.CanOpenAs(1));
        Assert.True(cycle.CanOpenAs(2));
        Assert.False(cycle.CanOpenAs(4));
        cycle.CycleManagersJson = "[1,2]";
        Assert.True(cycle.CanOpenAs(1));
    }

    [Theory]
    [InlineData("submit-goals","GOAL_DRAFT",true)]
    [InlineData("agree-goals","GOALS_PENDING",true)]
    [InlineData("return-goals","GOALS_PENDING",true)]
    [InlineData("submit-self","SELF_ASSESSMENT",true)]
    [InlineData("submit-manager","MANAGER_REVIEW",true)]
    [InlineData("finalize","HR_REVIEW",true)]
    [InlineData("release-result","HR_REVIEW",false)]
    [InlineData("release-result","FINALIZED",true)]
    [InlineData("release-result","RELEASED",false)]
    [InlineData("acknowledge","FINALIZED",false)]
    [InlineData("acknowledge","RELEASED",true)]
    [InlineData("reopen","ACKNOWLEDGED",true)]
    [InlineData("return-manager","HR_REVIEW",true)]
    [InlineData("return-self","MANAGER_REVIEW",true)]
    [InlineData("return-self","HR_REVIEW",true)]
    [InlineData("change-goals","SELF_ASSESSMENT",true)]
    [InlineData("finalize","MANAGER_REVIEW",false)]
    [InlineData("finalize","SELF_ASSESSMENT",false)]
    [InlineData("submit-manager","GOALS_PENDING",false)]
    [InlineData("submit-self","MANAGER_REVIEW",false)]
    [InlineData("return-manager","FINALIZED",false)]
    [InlineData("acknowledge","HR_REVIEW",false)]
    [InlineData("acknowledge","ACKNOWLEDGED",false)]
    [InlineData("cancel","FINALIZED",false)]
    [InlineData("change-goals","FINALIZED",false)]
    [InlineData("private-note","ACKNOWLEDGED",false)]
    [InlineData("reassign","CANCELLED",false)]
    [InlineData("reopen","LEGACY",false)]
    [InlineData("unknown","HR_REVIEW",false)]
    public void Stage_gates_reject_skips_and_locked_record_changes(string operation,string state,bool expected)
        =>Assert.Equal(expected,AppraisalTransitions.Allows(operation,state));

    [Fact]
    public void Legacy_finalized_appraisals_with_a_release_timestamp_are_already_released()
    {
        Assert.Equal("RELEASED", AppraisalTransitions.Stage("FINALIZED", DateTimeOffset.UtcNow));
        Assert.Equal("FINALIZED", AppraisalTransitions.Stage("FINALIZED", null));
    }
}
