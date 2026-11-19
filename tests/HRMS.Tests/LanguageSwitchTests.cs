using HrmsLogin.Pages;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Xunit;
namespace HRMS.Tests;
public sealed class LanguageSwitchTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("zh-CN")]
    [InlineData("ms")]
    public async Task Switching_language_sets_only_language_cookie(string culture)
    {
        var context=new DefaultHttpContext();context.Request.Headers.Accept="application/json";
        var model=new LanguageModel(null!){PageContext=new PageContext{HttpContext=context}};
        var result=await model.OnPostAsync(culture,"/Dashboard",default);
        Assert.IsType<JsonResult>(result);
        var cookies=context.Response.Headers.SetCookie.ToArray();
        Assert.Single(cookies);Assert.StartsWith(AppCultures.CookieName+"="+culture,cookies[0]);
        Assert.Equal(culture,RequestLanguageMiddleware.Resolve(new DefaultHttpContext{Request={Headers={Cookie=AppCultures.CookieName+"="+culture}}}));
    }
    [Fact]
    public async Task Unsupported_language_does_not_write_cookies()
    {
        var context=new DefaultHttpContext();var model=new LanguageModel(null!){PageContext=new PageContext{HttpContext=context}};
        Assert.IsType<BadRequestResult>(await model.OnPostAsync("invalid","/",default));
        Assert.False(context.Response.Headers.ContainsKey("Set-Cookie"));
    }
}
