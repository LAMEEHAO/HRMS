using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll
{
    /// <summary>Employees download their own EA forms once HR has confirmed and issued them.</summary>
    [Authorize]
    public class MyEaFormModel : PageModel
    {
        private readonly HrmsDbContext _context;
        private readonly EaStatementService _service;
        private readonly INavigationPermissionService? _navigation;

        public MyEaFormModel(
            HrmsDbContext context,
            EaStatementService service,
            INavigationPermissionService? navigation = null
        )
        {
            _context = context;
            _service = service;
            _navigation = navigation;
        }

        public List<EaStatement> Forms { get; private set; } = new();
        public bool HasEmployeeRecord { get; private set; }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await EaAccess.CanUseSelfServiceAsync(_navigation, User, HttpContext.RequestAborted))
                return Forbid();
            var employeeId = await GetCurrentEmployeeIdAsync();
            HasEmployeeRecord = employeeId.HasValue;
            if (employeeId.HasValue)
                Forms = await _service.ListIssuedForEmployeeAsync(employeeId.Value, HttpContext.RequestAborted);
            return Page();
        }

        public async Task<IActionResult> OnGetDownloadAsync(long id)
        {
            if (!await EaAccess.CanUseSelfServiceAsync(_navigation, User, HttpContext.RequestAborted))
                return Forbid();
            var employeeId = await GetCurrentEmployeeIdAsync();
            if (employeeId is null)
                return NotFound();

            // Only the employee's own, issued forms. Anything else looks like "not found".
            var statement = await _context
                .Set<EaStatement>()
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    x => x.Id == id && x.EmployeeId == employeeId.Value && x.Status == EaStatementStatus.Issued,
                    HttpContext.RequestAborted
                );
            if (statement is null)
                return NotFound();

            return File(_service.RenderPdf(statement), "application/pdf", $"EA-{statement.TaxYear}.pdf");
        }

        private async Task<long?> GetCurrentEmployeeIdAsync()
        {
            if (long.TryParse(User.FindFirstValue("employee_id"), out var claimEmployeeId))
                return claimEmployeeId;
            if (long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return await _context.Users.Where(x => x.Id == userId).Select(x => x.EmployeeId).FirstOrDefaultAsync();
            return null;
        }
    }
}
