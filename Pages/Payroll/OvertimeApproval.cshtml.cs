using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class OvertimeApprovalModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _companyContext;
    private readonly ApprovalFlowService _approvals;
    private readonly INavigationPermissionService _navigation;

    public OvertimeApprovalModel(
        HrmsDbContext context,
        ICurrentCompanyContext companyContext,
        ApprovalFlowService approvals,
        INavigationPermissionService navigation
    )
    {
        _navigation = navigation;
        _context = context;
        _companyContext = companyContext;
        _approvals = approvals;
    }

    // =========================================================
    // PAGE DATA
    // =========================================================

    public List<EmployeeOvertimePay> Claims { get; set; } = new();

    private bool _canApprove;

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext handlerContext,
        PageHandlerExecutionDelegate next
    )
    {
        // HR_MANAGER / SUPER_ADMIN, or the Approve / Edit right on the Overtime Approval module.
        _canApprove = await PayrollPageAccess.HasAsync(
            _navigation,
            User,
            "overtime-approval",
            a => a.CanApprove || a.CanEdit,
            HttpContext.RequestAborted,
            "HR_MANAGER",
            "SUPER_ADMIN"
        );
        await next();
    }

    private bool CanApprove() => _canApprove;

    // =========================================================
    // GET
    // =========================================================

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanApprove())
            return Forbid();

        await LoadClaimsAsync();

        return Page();
    }

    // =========================================================
    // APPROVE / REJECT
    // =========================================================

    public Task<IActionResult> OnPostApproveAsync(int id) => DecideAsync(id, approve: true);

    public Task<IActionResult> OnPostRejectAsync(int id) => DecideAsync(id, approve: false);

    private async Task<IActionResult> DecideAsync(int id, bool approve)
    {
        if (!CanApprove())
            return Forbid();

        var companyId = _companyContext.RequireCompanyId();

        // Only claims of the current company can be decided.
        var claim = await _context
            .EmployeeOvertimePay.Include(x => x.Employee)
            .FirstOrDefaultAsync(x =>
                x.EmployeeOvertimeID == id
                && x.Employee != null
                && x.Employee.CompanyId == companyId
            );

        if (claim == null)
        {
            TempData["ErrorMessage"] = Loc.T("Overtime claim could not be found.");
            return RedirectToPage();
        }

        if (claim.Status != "Pending")
        {
            TempData["ErrorMessage"] = approve
                ? Loc.T("Only pending overtime claims can be approved.")
                : Loc.T("Only pending overtime claims can be rejected.");
            return RedirectToPage();
        }

        // Nobody decides their own overtime.
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var myEmployeeId = await _context
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();
        if (myEmployeeId.HasValue && myEmployeeId.Value == claim.EmployeeID)
        {
            TempData["ErrorMessage"] = Loc.T("You cannot decide your own overtime claim.");
            return RedirectToPage();
        }

        // A claim that follows a multi-level approval flow is decided level by level in My
        // Approvals; deciding it here would skip the other levels.
        if (await _approvals.HasRequestAsync(ApprovalProcess.Overtime, claim.EmployeeOvertimeID))
        {
            TempData["ErrorMessage"] =
                Loc.T("This overtime claim follows a multi-level approval flow. Decide it in My Approvals.");
            return RedirectToPage();
        }

        if (approve)
        {
            claim.Status = "Approved";
            claim.ApprovedAt = DateTime.UtcNow;
            claim.ApprovedBy = User.Identity?.Name ?? "System";
            TempData["SuccessMessage"] =
                Loc.T("Overtime claim approved successfully. It will be included in the next payroll calculation.");
        }
        else
        {
            claim.Status = "Rejected";
            TempData["SuccessMessage"] = Loc.T("Overtime claim rejected.");
        }

        await _context.SaveChangesAsync();

        return RedirectToPage();
    }

    // =========================================================
    // LOAD CLAIMS (current company only)
    // =========================================================

    private async Task LoadClaimsAsync()
    {
        var companyId = _companyContext.RequireCompanyId();

        Claims = await _context
            .EmployeeOvertimePay.Include(x => x.Employee)
            .Where(x => x.Employee != null && x.Employee.CompanyId == companyId)
            .OrderBy(x => x.Status == "Pending" ? 0 : 1)
            .ThenByDescending(x => x.OvertimeDate)
            .ThenByDescending(x => x.EmployeeOvertimeID)
            .ToListAsync();
    }
}
