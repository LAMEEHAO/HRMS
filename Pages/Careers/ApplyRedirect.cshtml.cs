using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace HrmsLogin.Pages.Careers;

[AllowAnonymous, EnableRateLimiting("recruitment-public")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ApplyRedirectModel(
    CareerPortalService portalService,
    IDataProtectionProvider protection) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string CompanySlug { get; set; } = "";

    [BindProperty(SupportsGet = true)]
    public string JobSlug { get; set; } = "";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var token = await portalService.CreateApplyRedirectTokenAsync(CompanySlug, JobSlug, protection, ct);

        if (string.IsNullOrEmpty(token))
        {
            // If the job is not accepting applications, redirect to the detail page (which displays 410 Gone)
            return RedirectToPage("/Careers/Detail", new { CompanySlug, JobSlug });
        }

        return Redirect($"/Recruitment/Apply?token={Uri.EscapeDataString(token)}");
    }
}
