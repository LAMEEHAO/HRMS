using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class ClaimsApprovalModel(HrmsDbContext context) : PageModel
{
    public List<ClaimApplication> Claims { get; set; } = new();
    public Dictionary<long, string> Names { get; set; } = new();

    private bool CanApprove() => User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN");

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanApprove())
            return Forbid();
        Claims = await context
            .ClaimApplications.AsNoTracking()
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
        var c = await context.ClaimApplications.FirstOrDefaultAsync(x =>
            x.Id == id && x.Status == "Pending"
        );
        if (c == null)
        {
            TempData["Toast"] = "Only pending claims can be decided.";
            return RedirectToPage();
        }
        if (c.UserId == uid)
        {
            TempData["Toast"] = "You cannot decide your own claim.";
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
