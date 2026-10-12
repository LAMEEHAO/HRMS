using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
namespace HrmsLogin.Pages.Recruitment;
[AllowAnonymous, EnableRateLimiting("recruitment-public"), ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class ApplicationStatusModel(RecruitmentService service) : PageModel
{
    [BindProperty(SupportsGet=true)] public string Token { get; set; } = "";
    public PublicApplicationStatusView? Application { get; private set; }
    public async Task OnGetAsync(CancellationToken ct)
    {
        Response.Headers["Referrer-Policy"]="no-referrer"; Response.Headers["X-Robots-Tag"]="noindex, nofollow"; Response.Headers["X-Frame-Options"]="DENY";
        try { Application=await service.PublicApplicationStatusAsync(Token,ct); } catch(EmployeeRuleException e) { ModelState.AddModelError("",e.Message); }
    }
}
