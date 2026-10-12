using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace HrmsLogin.Pages.Recruitment;

// Keep old emailed URLs harmless without deleting historical database records.
[AllowAnonymous, EnableRateLimiting("recruitment-public"), ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class VerifyApplicationModel : PageModel
{
    public void OnGet() => Retired();
    public void OnPost() => Retired();
    private void Retired()
    {
        Response.StatusCode = StatusCodes.Status410Gone;
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers["X-Frame-Options"] = "DENY";
    }
}
