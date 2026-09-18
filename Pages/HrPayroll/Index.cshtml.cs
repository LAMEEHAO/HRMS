using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HQHRMS.Pages.HrPayroll;

public class IndexModel : PageModel
{
    public IActionResult OnGet() => RedirectToPage("/HrPayroll/Leave/Leave");
}
