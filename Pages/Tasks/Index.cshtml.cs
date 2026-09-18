using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HQHRMS.Pages.Tasks;

/// <summary>Reserved blank module; task workflows are intentionally disabled.</summary>
public class IndexModel : PageModel
{
    public void OnGet() => ViewData["Title"] = "Task & Maintenance";
}
