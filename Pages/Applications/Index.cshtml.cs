using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HQHRMS.Pages.Applications;

/// <summary>Reserved blank module; application workflows are intentionally disabled.</summary>
public class IndexModel : PageModel
{
    public void OnGet() => ViewData["Title"] = "My Applications";
}
