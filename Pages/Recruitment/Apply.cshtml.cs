using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Recruitment;

[AllowAnonymous,EnableRateLimiting("recruitment-public")]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class ApplyModel(RecruitmentService service,IDataProtectionProvider protection):PageModel
{
    [BindProperty(SupportsGet=true)] public string Token { get; set; }="";
    [BindProperty] public RecruitmentInput Input { get; set; }=new(){PrivacyNoticeVersion="RECRUITMENT_V1",AddressCountry="Malaysia"};
    public PublicVacancyView? Vacancy { get; private set; }
    private void Headers(){Response.Headers["Referrer-Policy"]="no-referrer";Response.Headers["X-Robots-Tag"]="noindex, nofollow";Response.Headers["X-Frame-Options"]="DENY";}
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Headers();
        try{Vacancy=await service.PublicVacancyAsync(Token,protection,ct);}
        catch(EmployeeRuleException e){ModelState.AddModelError("",e.Message);}
        return Page();
    }
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        Headers();
        try
        {
            Vacancy=await service.PublicVacancyAsync(Token,protection,ct);
            foreach(var key in ModelState.Keys.Where(k=>k.StartsWith("Input.")&&k is not ("Input.FullName" or "Input.PersonalEmail" or "Input.MobileNo" or "Input.Address" or "Input.AddressCity" or "Input.AddressPostcode" or "Input.AddressState" or "Input.AddressCountry" or "Input.SourceId" or "Input.ExpectedSalary" or "Input.NoticePeriodDays" or "Input.CoverNote" or "Input.DataConsent" or "Input.PrivacyNoticeVersion")).ToList())ModelState.Remove(key);
            if(!ModelState.IsValid)throw new EmployeeRuleException("Review the highlighted fields.");
            var privateToken=await service.StartPublicApplicationAsync(Token,Input,protection,ct);
            return RedirectToPage("/Recruitment/Candidate",new{token=privateToken});
        }
        catch(Exception e) when(e is EmployeeRuleException or DbUpdateException)
        {ModelState.AddModelError("",e is EmployeeRuleException?e.Message:"Your application could not be started. Please try again.");return Page();}
    }
}
