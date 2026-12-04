using System.Security.Claims;
using HrmsLogin.Pages;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace HRMS.Tests;

public sealed class CompanySwitchRedirectTests
{
    [Theory]
    [InlineData(1, "/Learning/Player?courseId=7", true)]
    [InlineData(2, "/Learning/Player?courseId=7", false)]
    [InlineData(1, "//other.example/Learning/Player", false)]
    public void Resolves_return_url_only_for_the_same_company(long selectedCompany, string returnUrl, bool resume)
    {
        const string role = "EMPLOYEE";
        var resolver = new RoleDashboardResolver(new RoleDashboardCatalog());
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"))
        };
        var page = new ChooseCompanyModel(null!, resolver, null!, null!, null!)
        {
            PageContext = new PageContext { HttpContext = context },
            Url = new UrlHelper(new ActionContext(context, new RouteData(), new ActionDescriptor())),
            ReturnUrl = returnUrl
        };

        Assert.Equal(resume ? returnUrl : resolver.Resolve(role), page.ResolveDestination(1, selectedCompany));
    }
}
