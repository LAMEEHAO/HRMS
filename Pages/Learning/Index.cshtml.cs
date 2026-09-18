using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HQHRMS.Pages.Learning;

public class IndexModel : PageModel
{
    public IActionResult OnGet() => RedirectToPage("/Learning/Dashboard/Index");
}
