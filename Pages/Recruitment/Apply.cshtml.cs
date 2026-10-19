using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Recruitment;

[AllowAnonymous, EnableRateLimiting("recruitment-public")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ApplyModel(RecruitmentService service, IDataProtectionProvider protection, IRecruitmentFormConfigService? formConfigService = null)
    : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string Token { get; set; } = "";

    [BindProperty]
    public PublicApplicationInput Input { get; set; } =
        new() { PrivacyNoticeVersion = "RECRUITMENT_V1", AddressCountry = "Malaysia" };
    public PublicVacancyView? Vacancy { get; private set; }
    public FormConfigSchema FormConfig { get; private set; } = null!;

    private void Headers()
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers["X-Frame-Options"] = "DENY";
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Headers();
        try
        {
            Vacancy = await service.PublicVacancyAsync(Token, protection, ct);
            FormConfig = formConfigService != null
                ? await formConfigService.GetFormConfigAsync(Vacancy.CompanyId, "apply", ct)
                : RecruitmentFormConfigService.GetDefaultSchema("apply");
        }
        catch (EmployeeRuleException e)
        {
            ModelState.AddModelError("", e.Message);
        }
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        Headers();
        try
        {
            Vacancy=await service.PublicVacancyAsync(Token,protection,ct);
            FormConfig = formConfigService != null
                ? await formConfigService.GetFormConfigAsync(Vacancy.CompanyId, "apply", ct)
                : RecruitmentFormConfigService.GetDefaultSchema("apply");
            if(Vacancy.IsPreview){Response.StatusCode=StatusCodes.Status403Forbidden;Input=new();ModelState.Clear();throw new EmployeeRuleException("Applications cannot be started or submitted in preview mode.");}
            RecruitmentPublicValidation.ValidateStart(Input,ModelState,FormConfig);
            RecruitmentPublicValidation.NormalizeBindingErrors(ModelState);
            if(!ModelState.IsValid)return Page();
            var continuation=await service.StartPublicApplicationAsync(Token,Input.ToRecruitmentInput(),protection,ct);
            return RedirectToPage("/Recruitment/Candidate",new{token=continuation});
        }
        catch(Exception e) when(e is EmployeeRuleException or DbUpdateException)
        {if(e is RecruitmentFieldRuleException field)ModelState.AddModelError(field.Field,field.Message);
         else RecruitmentPublicValidation.AddRuleError(ModelState,e is EmployeeRuleException?e.Message:"Your application could not be started. Please try again.");return Page();}
    }
}
