using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class InterviewScorecardTests
{
    [Fact]
    public void New_scorecards_are_unrated_and_drafts_allow_incomplete_answers()
    {
        var criteria=InterviewScorecards.DefaultCriteria();
        var input=new InterviewScorecardInput{Ratings=criteria.Select(c=>new InterviewRating{Key=c.Key}).ToList()};
        Assert.All(input.Ratings,r=>Assert.Null(r.Score));
        Assert.Empty(InterviewScorecards.Validate(criteria,input));
        Assert.Null(InterviewScorecards.Average(criteria,input.Ratings));
        input.Submit=true;
        Assert.Equal(5,InterviewScorecards.Validate(criteria,input).Count());
    }
    [Fact]
    public void Weighted_decimal_average_excludes_unassessed_and_unrated_criteria()
    {
        var criteria=InterviewScorecards.DefaultCriteria();criteria[0].Weight=3;criteria[2].AllowNotAssessed=true;criteria[3].Required=false;
        var input=new InterviewScorecardInput{Submit=true,RecommendationId=1,Ratings=[
            new(){Key=criteria[0].Key,Score=4,Evidence="Evidence"},new(){Key=criteria[1].Key,Score=3,Evidence="Evidence"},
            new(){Key=criteria[2].Key,NotAssessed=true,Evidence="No relevant exercise in this round"},new(){Key=criteria[3].Key}]};
        Assert.Empty(InterviewScorecards.Validate(criteria,input));Assert.Equal(3.75m,InterviewScorecards.Average(criteria,input.Ratings));
        input.Ratings[2].Evidence=null;Assert.Contains(InterviewScorecards.Validate(criteria,input),e=>e.Field=="Ratings[2].Evidence");
    }
    [Fact]
    public void Entirely_unassessed_is_null_not_zero_and_requires_permission_and_explanation()
    {
        var criteria=InterviewScorecards.DefaultCriteria();criteria.ForEach(c=>c.AllowNotAssessed=true);
        var input=new InterviewScorecardInput{Submit=true,RecommendationId=1,Ratings=criteria.Select(c=>new InterviewRating{Key=c.Key,NotAssessed=true,Evidence="Not covered in this round"}).ToList()};
        Assert.Empty(InterviewScorecards.Validate(criteria,input));Assert.Null(InterviewScorecards.Average(criteria,input.Ratings));
        criteria[0].AllowNotAssessed=false;Assert.NotEmpty(InterviewScorecards.Validate(criteria,input));
    }
    [Theory]
    [InlineData(0)][InlineData(6)][InlineData(-1)]
    public void Out_of_range_ratings_rejected_even_in_drafts(int score)
    {
        var criteria=InterviewScorecards.DefaultCriteria();var input=new InterviewScorecardInput{Ratings=criteria.Select(c=>new InterviewRating{Key=c.Key,Score=score}).ToList()};
        Assert.NotEmpty(InterviewScorecards.Validate(criteria,input));
    }
    [Fact]
    public void Unknown_duplicate_and_missing_criteria_are_rejected()
    {
        var criteria=InterviewScorecards.DefaultCriteria();var input=new InterviewScorecardInput{Ratings=criteria.Select(c=>new InterviewRating{Key=c.Key}).ToList()};
        input.Ratings[0].Key="forged";Assert.NotEmpty(InterviewScorecards.Validate(criteria,input));
        input.Ratings[0].Key=input.Ratings[1].Key;Assert.NotEmpty(InterviewScorecards.Validate(criteria,input));
        input.Ratings.RemoveAt(0);Assert.NotEmpty(InterviewScorecards.Validate(criteria,input));
    }
    [Fact]
    public void Template_requires_positive_weights_and_five_evidence_anchors()
    {
        var input=new InterviewTemplateInput{Name="Engineering"};Assert.Empty(InterviewScorecards.ValidateTemplate(input));
        input.Criteria[0].Weight=0;input.Criteria[1].Anchors.RemoveAt(0);
        Assert.Contains(InterviewScorecards.ValidateTemplate(input),e=>e.Field=="Criteria[0].Weight");
        Assert.Contains(InterviewScorecards.ValidateTemplate(input),e=>e.Field=="Criteria[1].Anchors");
    }
    [Theory]
    [InlineData("STRONG_HIRE","Strong Yes (Hire)")][InlineData("HIRE","Yes (Hire / Proceed)")][InlineData("HOLD","Hold / Neutral")][InlineData("NO_HIRE","No (Reject)")][InlineData("STRONG_NO_HIRE","Strong No (Reject)")][InlineData("FURTHER_INTERVIEW","Further Interview Required")]
    public void Recommendations_preserve_existing_reference_codes(string code,string expected)=>Assert.Equal(expected,InterviewScorecards.Recommendation(code));
}
