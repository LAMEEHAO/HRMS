using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HQHRMS.Pages.Requests;

/// <summary>Reserved blank module; request workflows are intentionally disabled.</summary>
public class IndexModel : PageModel
{
    public void OnGet() => ViewData["Title"] = "My Requests";
}
