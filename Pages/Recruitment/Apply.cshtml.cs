using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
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

    /// <summary>
    /// Honeypot field: must remain empty for genuine submissions. Bots that fill this are silently rejected.
    /// </summary>
    [BindProperty]
    public string? WebsiteUrl { get; set; }

    /// <summary>
    /// Minimum time-on-form check: protected timestamp written on GET and verified on POST.
    /// </summary>
    [BindProperty]
    public string? RenderTimeToken { get; set; }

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

            RenderTimeToken = protection.CreateProtector("Recruitment.Apply.RenderTime")
                .Protect(DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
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
            if(Vacancy.IsPreview){Response.StatusCode=StatusCodes.Status403Forbidden;Input=new();ModelState.Clear();throw new EmployeeRuleException(Loc.T("Applications cannot be started or submitted in preview mode."));}

            // 1. Honeypot check: Bots filling hidden fields are silently rejected with a generic message
            if (!string.IsNullOrWhiteSpace(WebsiteUrl))
            {
                RecruitmentPublicValidation.AddRuleError(ModelState, Loc.T("Your application could not be started. Please try again."));
                return Page();
            }

            // 2. Minimum time-on-form check: Human applicants take at least 3 seconds to complete the form
            if (!string.IsNullOrWhiteSpace(RenderTimeToken))
            {
                try
                {
                    var rawSeconds = protection.CreateProtector("Recruitment.Apply.RenderTime").Unprotect(RenderTimeToken);
                    if (long.TryParse(rawSeconds, out var renderedUnix) &&
                        (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - renderedUnix) < 3)
                    {
                        RecruitmentPublicValidation.AddRuleError(ModelState, Loc.T("Your application could not be started. Please try again."));
                        return Page();
                    }
                }
                catch
                {
                    RecruitmentPublicValidation.AddRuleError(ModelState, Loc.T("Your application could not be started. Please try again."));
                    return Page();
                }
            }

            // 3. CAPTCHA EXTENSION POINT:
            // If third-party CAPTCHA (e.g., Cloudflare Turnstile, Google reCAPTCHA, hCaptcha) is enabled,
            // verify response token here before validating model state.

            RecruitmentPublicValidation.ValidateStart(Input,ModelState,FormConfig);
            RecruitmentPublicValidation.NormalizeBindingErrors(ModelState);
            if(!ModelState.IsValid)return Page();
            var continuation=await service.StartPublicApplicationAsync(Token,Input.ToRecruitmentInput(),protection,ct);
            return RedirectToPage("/Recruitment/Candidate",new{token=continuation});
        }
        catch(Exception e) when(e is EmployeeRuleException or DbUpdateException)
        {if(e is RecruitmentFieldRuleException field)ModelState.AddModelError(field.Field,field.Message);
         else RecruitmentPublicValidation.AddRuleError(ModelState,e is EmployeeRuleException?e.Message:Loc.T("Your application could not be started. Please try again."));return Page();}
    }
}
