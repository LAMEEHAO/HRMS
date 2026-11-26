using HrmsLogin.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace HRMS.Tests;

public sealed class DashboardHelpTests
{
    private static RoleDashboardDefinition Menu(params DashboardNavItem[] items) => new("EMPLOYEE", "Employee", "employee", "Own", "", "", "", [new("Workspace", "", items)]);
    private static IConfiguration Config(params (string Key, string Value)[] values) => new ConfigurationBuilder().AddInMemoryCollection(values.Select(x => new KeyValuePair<string, string?>(x.Key, x.Value))).Build();

    [Fact]
    public void Guides_include_only_granted_pages_and_do_not_infer_support_from_private_settings()
    {
        var result = DashboardHelpContent.Build(Menu(new("My Leave", "my-leave"), new("Heading", "employee-list", IsSection: true)), "my-leave", "My Leave", Config(("Smtp:Username", "private@example.invalid")));
        Assert.Single(result.Guides); Assert.EndsWith("/module/my-leave", result.Guides[0].Url);
        Assert.Contains("leave balance", result.Steps[0]); Assert.Empty(result.Contacts);
        Assert.DoesNotContain(result.Guides, x => x.Title == "Heading");
    }
    [Theory]
    [InlineData(RecruitmentModuleSlugs.Requisitions, "HR enters salary")]
    [InlineData(RecruitmentModuleSlugs.Interviews, "timezone")]
    [InlineData(RecruitmentModuleSlugs.Offers, "approvals")]
    [InlineData("system-audit-trail", "read-only")]
    [InlineData("notifications", "does not approve")]
    [InlineData("course-catalogue", "category pills")]
    [InlineData("my-training", "Continue Learning")]
    [InlineData("course-player", "player view")]
    [InlineData("course-quiz", "passing score")]
    [InlineData("course-certificate", "certificate code")]
    [InlineData("team-training", "direct reports")]
    [InlineData("courses-training", "auto-enrollment")]
    [InlineData("learning-assign-users", "unassign incomplete")]
    [InlineData("course-editor", "minimum passing percentage")]
    [InlineData("training-records", "training register")]
    [InlineData("learning-audit-trail", "immutable")]
    [InlineData("shared-course-library", "operating companies")]
    [InlineData("shared-course-editor", "multi-company")]
    public void Current_real_routes_receive_specific_guidance(string slug, string expected)
    {
        var result = DashboardHelpContent.Build(Menu(new DashboardNavItem("Page", slug)), slug, "Page", Config());
        Assert.Contains(expected, string.Join(" ", result.Steps));
    }
    [Fact]
    public void Unknown_pages_and_empty_menus_have_useful_fallback_and_no_ungranted_links()
    {
        var result = DashboardHelpContent.Build(Menu(), "future-module", "Future page", Config());
        Assert.Equal("Future page", result.PageTitle); Assert.NotEmpty(result.Steps); Assert.Empty(result.Guides);
        var home = DashboardHelpContent.Build(null, null, null, Config());
        Assert.Equal("Your workspace", home.PageTitle); Assert.Empty(home.Guides);
        Assert.Contains("sidebar", home.Steps[0]);
    }
    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("HR <hr@example.invalid>")]
    [InlineData("hr@example.invalid?subject=unsafe")]
    [InlineData("hr@example.invalid\r\nBcc:private@example.invalid")]
    [InlineData("not an address")]
    public void Malformed_or_injected_support_contacts_are_not_exposed(string email)
    {
        Assert.Empty(DashboardHelpContent.Build(Menu(), null, null, Config(("Help:HrEmail", email))).Contacts);
    }
    [Fact]
    public void Lms_routes_produce_tailored_steps_and_first_step_descriptions_in_guides()
    {
        var lmsNav = new[]
        {
            new DashboardNavItem("Course Catalogue", "course-catalogue"),
            new DashboardNavItem("My Training", "my-training"),
            new DashboardNavItem("Team Training", "team-training"),
            new DashboardNavItem("Course Management", "courses-training"),
            new DashboardNavItem("Assign Users", "learning-assign-users"),
            new DashboardNavItem("Training Records", "training-records"),
            new DashboardNavItem("Audit Trail", "learning-audit-trail"),
            new DashboardNavItem("Shared Course Library", "shared-course-library")
        };
        var menu = Menu(lmsNav);
        foreach (var item in lmsNav)
        {
            var result = DashboardHelpContent.Build(menu, item.Slug, item.Title, Config());
            Assert.Equal(3, result.Steps.Count);
            Assert.DoesNotContain("Available actions depend on your user group", result.Steps[1]);
            Assert.Contains(result.Guides, g => g.Title == item.Title && g.Description == result.Steps[0]);
        }
    }
    [Fact]
    public void Only_explicit_support_contacts_are_used_and_unsafe_slugs_never_become_links()
    {
        var result = DashboardHelpContent.Build(Menu(new("Unsafe", "../admin"), new("My Leave", "my-leave")), "../admin", "Page", Config(("Help:HrEmail", "hr@example.invalid"), ("Help:ItEmail", "it@example.invalid")));
        Assert.Equal(2, result.Contacts.Count); Assert.Single(result.Guides);
        Assert.Equal("hr@example.invalid", result.Contacts[0].Email);
    }
}
