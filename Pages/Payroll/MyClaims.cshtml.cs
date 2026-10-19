using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class MyClaimsModel(HrmsDbContext context, ICurrentCompanyContext companyContext) : PageModel
{
    public static readonly string[] Types =
    [
        "Purchase",
        "Travel",
        "Meals",
        "Parking / Toll",
        "Mileage",
        "Other",
    ];
    public List<ClaimApplication> Claims { get; set; } = new();
    private IQueryable<long> CompanyEmployees() => context.Employees
        .Where(x => x.CompanyId == companyContext.RequireCompanyId() && x.DeletedAt == null)
        .Select(x => x.Id);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid))
            return Forbid();
        Claims = await context
            .ClaimApplications.AsNoTracking()
            .Where(x => x.UserId == uid)
            .OrderByDescending(x => x.Id)
            .ToListAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostSubmitAsync(
        string claimType,
        DateTime claimDate,
        decimal amount,
        string description
    )
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid))
            return Forbid();
        var employeeId = await context
            .Users.Where(u => u.Id == uid)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();
        if (employeeId == null)
            return Forbid();
        description = description?.Trim() ?? "";
        if (
            !Types.Contains(claimType)
            || amount <= 0
            || amount > 1_000_000
            || description.Length is 0 or > 1000
            || claimDate.Date > DateTime.Today
        )
        {
            TempData["Toast"] = "Check the claim type, date, amount and description.";
            return RedirectToPage();
        }
        context.ClaimApplications.Add(
            new ClaimApplication
            {
                EmployeeId = employeeId.Value,
                UserId = uid,
                ClaimType = claimType,
                ClaimDate = claimDate.Date,
                Amount = decimal.Round(amount, 2),
                Description = description,
                Status = "Pending",
                SubmittedAt = DateTime.Now,
            }
        );
        await context.SaveChangesAsync(); // notifies approvers
        TempData["Toast"] = "Claim submitted.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCancelAsync(int id)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid))
            return Forbid();
        var c = await context.ClaimApplications.FirstOrDefaultAsync(x =>
            x.Id == id && x.UserId == uid && x.Status == "Pending"
        );
        if (c != null)
        {
            c.Status = "Cancelled";
            await context.SaveChangesAsync();
        }
        return RedirectToPage();
    }
}
