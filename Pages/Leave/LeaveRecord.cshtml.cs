using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Leave
{
    public class LeaveRecordModel : PageModel
    {
        private readonly HrmsDbContext _context;

        public LeaveRecordModel(HrmsDbContext context)
        {
            _context = context;
        }

        public void OnGet() { }
    }
}
