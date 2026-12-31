using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Xunit;

namespace HRMS.Tests;

public sealed class EmployeeManagementAuditTests
{
    [Theory]
    [InlineData("employment-management")]
    [InlineData("assignment-transfer")]
    public async Task Assignment_links_open_the_lifecycle_workflow(string slug)
    {
        var catalog = new RoleDashboardCatalog();
        var module = new ModuleModel(catalog, new NotificationTests.TestNavigation(), new RoleDashboardResolver(catalog))
        {
            PageContext = new PageContext { HttpContext = new DefaultHttpContext() }
        };
        var redirect = Assert.IsType<RedirectToPageResult>(await module.OnGetAsync("hr-manager", slug, default));

        Assert.Equal("/Dashboard/EmployeeLifecycle", redirect.PageName);
        Assert.Equal("assignment", redirect.RouteValues!["action"]);
        Assert.Equal("employment-management", redirect.RouteValues["sourceModule"]);
    }

    [Fact]
    public void Assignment_audit_shows_only_changes_and_keeps_event_identity()
    {
        var log = new AuditLog
        {
            EntityType = "EmployeeAssignment",
            EntityId = 18,
            UserId = 7,
            ActionTypeId = 159,
            CreatedAt = new(2026, 12, 22, 2, 19, 50, TimeSpan.Zero),
            MetadataJson = """
                {"companyId":1,"before":{"PositionId":4,"DepartmentId":5,"SuperiorId":11},
                 "after":{"PositionId":6,"DepartmentId":5,"SuperiorId":null,"Remarks":"Internal remarks"}}
                """
        };
        var row = AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, "Sample HR user", true);

        Assert.Equal("Sample HR user", row.ActorLabel);
        Assert.Equal(log.EntityId, row.EntityId);
        Assert.Equal(log.CreatedAt, row.When);
        Assert.Equal(new[]
        {
            new AuditTrailChange("Position ID", "4", "6"),
            new AuditTrailChange("Supervisor ID", "11", "—")
        }, row.Changes);
        Assert.Empty(AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, false).Changes);
    }

    [Theory]
    [InlineData("Employee", """{"changes":[{"field":"confirmation_date","oldValue":null,"newValue":"2026-12-22"}]}""",
        "Confirmation date", "—", "2026-12-22")]
    [InlineData("EmployeeExit", """{"before":{"LastWorkingDate":"2026-12-21"},"after":{"LastWorkingDate":"2026-12-23"}}""",
        "Last working date", "2026-12-21", "2026-12-23")]
    [InlineData("UserAccount", """{"before":{"IsActive":true},"after":{"IsActive":false}}""",
        "Login enabled", "Yes", "No")]
    [InlineData("EmployeeAssignment", """{"before":{"ScheduleStatus":"Scheduled"},"after":{"ScheduleStatus":"Cancelled"}}""",
        "Schedule status", "Scheduled", "Cancelled")]
    public void Employee_events_show_recorded_business_values(string entityType, string metadata, string field, string before, string after)
    {
        var log = new AuditLog { EntityType = entityType, ActionTypeId = 159, MetadataJson = metadata };
        var row = AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, true);
        Assert.Equal(new AuditTrailChange(field, before, after), Assert.Single(row.Changes));
    }

    [Fact]
    public void Legacy_metadata_is_not_displayed_as_a_change_and_private_fields_only_show_labels()
    {
        var log = new AuditLog
        {
            EntityType = "EmployeeContactDetail",
            ActionTypeId = 159,
            MetadataJson = """{"employeeId":18,"companyId":1,"changedFields":["personalEmail"],"after":{"personalEmail":"private@example.com"}}"""
        };

        Assert.Equal(new AuditTrailChange("Personal email", "Restricted", "Restricted"),
            Assert.Single(AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, true).Changes));

        log.MetadataJson = """{"employeeId":18,"companyId":1}""";
        Assert.Empty(AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, true).Changes);
    }
}
