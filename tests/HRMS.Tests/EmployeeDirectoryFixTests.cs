using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class EmployeeDirectoryOrganizationTests
{
    [Fact]
    public async Task Archived_login_has_a_distinct_label_and_filter_without_disclosing_archived_email_or_creating_accounts()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var count=await db.Users.CountAsync();
        var page=Page(db,s);page.LoginAccess="archived";
        Assert.IsType<PageResult>(await page.OnGetAsync("hr-manager","company",null,null,default));
        var row=Assert.Single(page.Employees);Assert.Equal(s.Current.Id,row.Id);Assert.True(row.LoginAccountArchived);Assert.Equal("Archived login",row.LoginAccessLabel);Assert.Null(row.WorkEmail);
        Assert.IsType<PageResult>(await page.OnGetAsync("hr-manager","company","details",s.Current.Id,default));Assert.True(page.SelectedEmployee!.LoginAccountArchived);Assert.Null(page.LoginAccount);
        Assert.Equal(count,await db.Users.CountAsync());
    }

    [Theory]
    [InlineData("team-employment-information")]
    [InlineData("team-contact-information")]
    public async Task Former_team_placeholders_redirect_to_existing_team_directory_without_creating_another_profile(string slug)
    {
        var catalog=new RoleDashboardCatalog();var model=new ModuleModel(catalog,new NotificationTests.TestNavigation(),new RoleDashboardResolver(catalog))
        { PageContext=new Microsoft.AspNetCore.Mvc.RazorPages.PageContext { HttpContext=new Microsoft.AspNetCore.Http.DefaultHttpContext() } };
        var result=Assert.IsType<RedirectToPageResult>(await model.OnGetAsync("hr-manager",slug,default));Assert.Equal("/Dashboard/EmployeeList",result.PageName);Assert.Equal("team",result.RouteValues!["scope"]);
        Assert.True(RetiredModuleSlugs.IsTeamProfile(slug));
    }
}
