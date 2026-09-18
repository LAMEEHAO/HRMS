using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HQHRMS.Pages.Recruitment;

/// <summary>Reserved blank module; recruitment workflows are intentionally disabled.</summary>
public class IndexModel : PageModel
{
    public void OnGet() => ViewData["Title"] = "Recruitment";
}
