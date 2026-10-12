using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Recruitment;
[AllowAnonymous, EnableRateLimiting("recruitment-public"), ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class VerifyApplicationModel(RecruitmentService service, IDataProtectionProvider protection) : PageModel
{
    [BindProperty(SupportsGet=true)] public string Token { get; set; } = "";
    public string? Vacancy { get; private set; }
    private void Headers() { Response.Headers["Referrer-Policy"]="no-referrer"; Response.Headers["X-Robots-Tag"]="noindex, nofollow"; Response.Headers["X-Frame-Options"]="DENY"; }
    public async Task OnGetAsync(CancellationToken ct)
    { Headers(); try { Vacancy=await service.EmailVerificationViewAsync(Token,ct); } catch(EmployeeRuleException e) { ModelState.AddModelError("",e.Message); } }
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        Headers();
        try { var next=await service.VerifyApplicationEmailAsync(Token,protection,ct); return RedirectToPage(next.StatusOnly?"/Recruitment/ApplicationStatus":"/Recruitment/Candidate",new{token=next.Token}); }
        catch(Exception e) when(e is EmployeeRuleException or DbUpdateException)
        { ModelState.AddModelError("",e is EmployeeRuleException?e.Message:"This request changed. Please request a fresh verification link."); return Page(); }
    }
}
