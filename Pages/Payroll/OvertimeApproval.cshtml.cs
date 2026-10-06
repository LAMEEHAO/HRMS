using HrmsLogin.Data;
using HrmsLogin.Models.EmployeeDetails;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

public class OvertimeApprovalModel : PageModel
{
    private readonly HrmsDbContext _context;

    public OvertimeApprovalModel(HrmsDbContext context)
    {
        _context = context;
    }

    // =========================================================
    // PAGE DATA
    // =========================================================

    public List<EmployeeOvertimePay> Claims { get; set; } = new();

    // =========================================================
    // GET
    // =========================================================

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadClaimsAsync();

        return Page();
    }

    // =========================================================
    // APPROVE
    // =========================================================

    public async Task<IActionResult> OnPostApproveAsync(int id)
    {
        var claim = await _context.EmployeeOvertimePay
            .FirstOrDefaultAsync(x =>
                x.EmployeeOvertimeID == id);

        if (claim == null)
        {
            TempData["ErrorMessage"] = "Overtime claim could not be found.";

            return RedirectToPage();
        }

        if (claim.Status != "Pending")
        {
            TempData["ErrorMessage"] =
                "Only pending overtime claims can be approved.";

            return RedirectToPage();
        }

        claim.Status = "Approved";
        claim.ApprovedAt = DateTime.UtcNow;
        claim.ApprovedBy = User.Identity?.Name ?? "System";

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] =
            "Overtime claim approved successfully. " +
            "It will be included in the next payroll calculation.";

        return RedirectToPage();
    }

    // =========================================================
    // REJECT
    // =========================================================

    public async Task<IActionResult> OnPostRejectAsync(int id)
    {
        var claim = await _context.EmployeeOvertimePay
            .FirstOrDefaultAsync(x =>
                x.EmployeeOvertimeID == id);

        if (claim == null)
        {
            TempData["ErrorMessage"] = "Overtime claim could not be found.";

            return RedirectToPage();
        }

        if (claim.Status != "Pending")
        {
            TempData["ErrorMessage"] =
                "Only pending overtime claims can be rejected.";

            return RedirectToPage();
        }

        claim.Status = "Rejected";

        await _context.SaveChangesAsync();

        TempData["SuccessMessage"] =
            "Overtime claim rejected.";

        return RedirectToPage();
    }

    // =========================================================
    // LOAD CLAIMS
    // =========================================================

    private async Task LoadClaimsAsync()
    {
        Claims = await _context.EmployeeOvertimePay
            .Include(x => x.Employee)
            .OrderBy(x => x.Status == "Pending" ? 0 : 1)
            .ThenByDescending(x => x.OvertimeDate)
            .ThenByDescending(x => x.EmployeeOvertimeID)
            .ToListAsync();
    }
}