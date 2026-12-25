using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class FeedbackRelationshipTests
{
    [Theory]
    [InlineData(2, null, "MANAGER")]
    [InlineData(3, 1, "DIRECT_REPORT")]
    [InlineData(3, 2, "PEER")]
    [InlineData(3, 4, "COLLABORATOR")]
    [InlineData(3, null, "COLLABORATOR")]
    public void Relationship_follows_the_reporting_structure(int reviewerId, int? reviewerManager, string expected)
    {
        var reviewee = new FeedbackPerson(1, "Reviewee", 2);
        var reviewer = new FeedbackPerson(reviewerId, "Reviewer", reviewerManager);
        Assert.Equal(expected, FeedbackService.Relationship(reviewee, reviewer));
    }

    [Fact]
    public void Employees_without_managers_are_not_peers_by_default()
    {
        Assert.Equal("COLLABORATOR", FeedbackService.Relationship(
            new FeedbackPerson(1, "Reviewee", null), new FeedbackPerson(2, "Reviewer", null)));
    }
}
