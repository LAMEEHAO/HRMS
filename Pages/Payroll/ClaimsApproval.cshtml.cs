using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class ClaimsApprovalModel(
    HrmsDbContext context,
    ICurrentCompanyContext companyContext,
    IWebHostEnvironment env,
    ApprovalFlowService? approvals = null,
    INavigationPermissionService? navigation = null
) : PageModel
{
    private bool _canApprove;
    public List<ClaimApplication> Claims { get; set; } = new();
    public Dictionary<long, string> Names { get; set; } = new();

    private bool CanApprove() => _canApprove;

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext handlerContext,
        PageHandlerExecutionDelegate next
    )
    {
        // HR_MANAGER / SUPER_ADMIN / SYSTEM_DEVELOPER, or the Approve / Edit right on Claims Approval.
        _canApprove = await PayrollPageAccess.HasAsync(
            navigation,
            User,
            "claims-approval",
            a => a.CanApprove || a.CanEdit,
            HttpContext.RequestAborted,
            "HR_MANAGER",
            "SUPER_ADMIN",
            "SYSTEM_DEVELOPER"
        );
        await next();
    }

    public async Task<IActionResult> OnGetReceiptAsync(int id)
    {
        if (!CanApprove())
            return Forbid();
        var employees = CompanyEmployees();

        var path = await context
            .ClaimApplications.AsNoTracking()
            .Where(x => x.Id == id && employees.Contains(x.EmployeeId))
            .Select(x => x.ReceiptPath)
            .FirstOrDefaultAsync();

        var full = ClaimReceipts.Resolve(env, path);
        if (full == null || !System.IO.File.Exists(full))
            return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(full, ClaimReceipts.ContentType(path));
    }

    private IQueryable<long> CompanyEmployees() =>
        context
            .Employees.Where(x =>
                x.CompanyId == companyContext.RequireCompanyId() && x.DeletedAt == null
            )
            .Select(x => x.Id);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanApprove())
            return Forbid();
        var employees = CompanyEmployees();
        Claims = await context
            .ClaimApplications.AsNoTracking()
            .Where(x => employees.Contains(x.EmployeeId))
            .OrderBy(x => x.Status == "Pending" ? 0 : 1)
            .ThenByDescending(x => x.Id)
            .ToListAsync();
        var ids = Claims.Select(x => x.EmployeeId).Distinct().ToList();
        Names = await context
            .Employees.Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.FullName);
        return Page();
    }

    public async Task<IActionResult> OnPostApproveAsync(int id, string? comment) =>
        await Decide(id, true, comment);

    public async Task<IActionResult> OnPostRejectAsync(int id, string? comment) =>
        await Decide(id, false, comment);

    private async Task<IActionResult> Decide(int id, bool approve, string? comment)
    {
        if (!CanApprove())
            return Forbid();
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid);
        var employees = CompanyEmployees();
        var c = await context.ClaimApplications.FirstOrDefaultAsync(x =>
            x.Id == id && x.Status == "Pending" && employees.Contains(x.EmployeeId)
        );
        if (c == null)
        {
            TempData["Toast"] = Loc.T("Only pending claims can be decided.");
            return RedirectToPage();
        }
        if (c.UserId == uid)
        {
            TempData["Toast"] = Loc.T("You cannot decide your own claim.");
            return RedirectToPage();
        }
        // A claim that follows a multi-level approval flow is decided level by level in My
        // Approvals; deciding it here would skip the other levels.
        if (approvals != null && await approvals.HasRequestAsync(ApprovalProcess.Claim, c.Id))
        {
            TempData["Toast"] = Loc.T(
                "This claim follows a multi-level approval flow. Decide it in My Approvals."
            );
            return RedirectToPage();
        }
        c.Status = approve ? "Approved" : "Rejected";
        c.DecidedAt = DateTime.Now;
        c.DecidedBy = uid;
        c.ApproverComment = comment?.Trim();
        if (approve)
            context.PayrollCarryOverItems.Add(
                new PayrollCarryOverItem
                {
                    EmployeeId = c.EmployeeId,
                    ClaimId = c.Id,
                    Section = "Claim",
                    Amount = c.Amount,
                    Description = $"Approved claim #{c.Id} ({c.ClaimType})",
                    CreatedBy = uid.ToString(),
                    CreatedAt = DateTime.Now,
                }
            );
        await context.SaveChangesAsync(); // notifies the employee
        return RedirectToPage();
    }
}
