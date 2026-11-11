using HrmsLogin.Services;
using Xunit;
namespace HRMS.Tests;

public sealed class AppraisalScoringTests
{
    [Theory]
    [InlineData("HIGHER",10,8,80)]
    [InlineData("HIGHER",10,12,100)]
    [InlineData("LOWER",2,4,50)]
    [InlineData("LOWER",2,0,100)]
    [InlineData("LOWER",2,1,100)]
    [InlineData("MILESTONE",1,0,0)]
    [InlineData("MILESTONE",1,1,100)]
    public void Numeric_and_milestone_rules_are_capped_and_zero_safe(string direction,decimal target,decimal actual,decimal expected)
        =>Assert.Equal(expected,AppraisalScoring.Normalize(new(1,100,actual,Direction:direction,Target:target)));
    [Theory]
    [InlineData(86, 95.56, 97.42)]
    [InlineData(87, 96.67, 97.92)]
    public void Corporate_row_and_summary_share_attainment_and_weighted_score(decimal actual, decimal attainment, decimal expectedScore)
    {
        var version = new HrmsLogin.Models.AppraisalGoalVersion { Target = 90, Direction = "HIGHER", Weight = 45 };
        var row = new AppraisalObjectiveRow(new HrmsLogin.Models.AppraisalGoal { ProgressActual = actual }, version, "Owner", null)
            { PublishedDefinition = version };
        var shared = AppraisalScoring.KpiAttainment(actual, "HIGHER", 90);
        Assert.Equal(shared, HrmsLogin.Pages.Dashboard.CorporateKpiDisplay.Attainment(row));
        Assert.Equal(attainment, decimal.Round(shared!.Value, 2));
        var summary = new CorporateKpiSummary([
            new(1, "Service", 55, AppraisalScoring.KpiAttainment(94, "HIGHER", 95), true, false),
            new(2, "Training", 45, shared, true, false)
        ]);
        Assert.Equal(expectedScore, summary.Score);
        Assert.Null(AppraisalScoring.KpiAttainment(null, "HIGHER", 90));
    }

    [Fact]
    public void Configurable_sections_match_approved_worked_example()
    {
        var result=AppraisalScoring.Calculate([new(1,60,[new(1,70,100,Maximum:100),new(2,30,80,Maximum:100)]),new(2,40,[new(3,50,4),new(4,50,3)])]);
        Assert.Equal(84.40m,result.Total);Assert.Equal(result.Total,result.Contributions.Sum(c=>c.StoredContribution));
    }
    [Fact]
    public void Optional_na_is_explicit_and_reweights_only_its_section()
    {
        Assert.Equal(6000m/70m,AppraisalScoring.Section([new(1,50,80,Maximum:100),new(2,30,null,false,true,"Not applicable to assignment"),new(3,20,100,Maximum:100)]));
        Assert.Throws<AppraisalRuleException>(()=>AppraisalScoring.Section([new(1,100,null)]));
        Assert.Throws<AppraisalRuleException>(()=>AppraisalScoring.Section([new(1,100,null,false,true,"Entire section is N/A")]));
        Assert.Throws<AppraisalRuleException>(()=>AppraisalScoring.Normalize(new(1,100,null,true,true,"Required")));
        Assert.Throws<AppraisalRuleException>(()=>AppraisalScoring.Normalize(new(1,100,2,false,true,"Must clear rating")));
    }
    [Fact]
    public void Rejects_invalid_targets_scales_values_weights_and_missing_optional_scores()
    {
        foreach(var item in new AppraisalMeasure[]{new(1,100,1,Direction:"HIGHER",Target:0),new(1,100,1,Direction:"LOWER",Target:-1),new(1,100,-1),new(1,100,6),new(1,100,1,Minimum:5,Maximum:5),new(1,100,2,Direction:"MILESTONE"),new(1,100,null,false)})Assert.Throws<AppraisalRuleException>(()=>AppraisalScoring.Normalize(item));
        Assert.Throws<AppraisalRuleException>(()=>AppraisalScoring.Calculate([new(1,50,[new(1,100,4)])]));
        Assert.Throws<AppraisalRuleException>(()=>AppraisalScoring.Section([new(1,20,4)]));
    }
    [Fact]
    public void Rounding_preserves_total_and_reconciles_residual_deterministically()
    {
        Assert.Equal(84.45m,AppraisalScoring.Round(84.445m));
        var result=AppraisalScoring.Calculate([new(3,33.33m,[new(1,100,1,Maximum:3)]),new(1,33.33m,[new(2,100,1,Maximum:3)]),new(2,33.34m,[new(3,100,1,Maximum:3)])]);
        Assert.Equal(result.Total,result.Contributions.Sum(c=>c.StoredContribution));
        Assert.Equal(AppraisalScoring.Round(result.Contributions.Sum(c=>c.ExactContribution)),result.Total);
    }
}
