using HrmsLogin.Models;
using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class GoalAuditDisplayTests
{
    [Fact]
    public void Goal_update_reports_changed_fields_and_preserves_event_identity()
    {
        var log = GoalLog("""
            {"operation":"Save employee goal","companyId":1,
             "before":{"Title":"Respond to queries","Target":80,"Weight":25,"Unit":"%","SectionId":null},
             "after":{"Title":"Respond to queries on time","Target":90,"Weight":25.00,"Unit":"%","SectionId":null,"reason":"Internal note"}}
            """);

        var row = AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, "Sample reviewer", sensitive: true);

        Assert.Equal("Goal updated", row.Action);
        Assert.Equal("Sample reviewer", row.ActorLabel);
        Assert.Equal(log.CreatedAt, row.When);
        Assert.Equal(log.EntityId, row.EntityId);
        Assert.Equal(log.Id, row.Id);
        Assert.Equal(new[]
        {
            new AuditTrailChange("Goal title", "Respond to queries", "Respond to queries on time"),
            new AuditTrailChange("Target", "80", "90")
        }, row.Changes);
        Assert.Empty(AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, sensitive: false).Changes);
    }

    [Fact]
    public void Existing_entries_only_show_goal_values_that_were_recorded()
    {
        var legacy = GoalLog("""{"operation":"Save employee goal","companyId":1,"after":{"appraisalId":5,"versionId":9}}""");
        Assert.Empty(AuditTrailDisplay.Render(legacy, TimeZoneInfo.Utc, null, sensitive: true).Changes);

        var objective = GoalLog("""{"operation":"Save objective draft","before":{"target":10},"after":{"target":12}}""");
        Assert.Equal(new AuditTrailChange("Target", "10", "12"),
            Assert.Single(AuditTrailDisplay.Render(objective, TimeZoneInfo.Utc, null, sensitive: true).Changes));
    }

    [Fact]
    public void Goal_creation_and_value_removal_show_the_recorded_side()
    {
        var created = GoalLog("""{"operation":"Create employee goal","after":{"Title":"Resolve tickets","Target":80}}""");
        var added = AuditTrailDisplay.Render(created, TimeZoneInfo.Utc, null, sensitive: true);
        Assert.Contains(new AuditTrailChange("Goal title", "—", "Resolve tickets"), added.Changes);
        var clear = GoalLog("""{"operation":"Objective progress","before":{"actual":80},"after":{"actual":null}}""");
        var cleared = AuditTrailDisplay.Render(clear, TimeZoneInfo.Utc, null, sensitive: true);
        Assert.Equal(new AuditTrailChange("Actual", "80", "—"), Assert.Single(cleared.Changes));
    }

    [Fact]
    public void Existing_cycle_edits_show_only_changed_dates_to_authorized_viewers()
    {
        var log = new AuditLog
        {
            EntityType = "AppraisalCycle",
            EntityId = 11,
            ActionTypeId = 159,
            MetadataJson = """
                {"operation":"Update cycle","companyId":1,
                 "before":{"PeriodStart":"2026-12-02","PeriodEnd":"2027-01-02","GoalsDue":"2026-12-20"},
                 "after":{"PeriodStart":"2026-12-03","PeriodEnd":"2027-01-02","GoalsDue":"2026-12-21","reason":"Internal note"}}
                """
        };
        var row = AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, sensitive: true);
        Assert.Equal(new[]
        {
            new AuditTrailChange("Review period starts", "2026-12-02", "2026-12-03"),
            new AuditTrailChange("Goal agreement deadline", "2026-12-20", "2026-12-21")
        }, row.Changes);
        Assert.Empty(AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, sensitive: false).Changes);
    }

    private static AuditLog GoalLog(string metadata) => new()
    {
        Id = 101,
        EntityType = "AppraisalGoal",
        EntityId = 18,
        ActionTypeId = 159,
        UserId = 7,
        CreatedAt = new DateTimeOffset(2026, 12, 22, 2, 19, 50, TimeSpan.Zero),
        MetadataJson = metadata,
    };
}
