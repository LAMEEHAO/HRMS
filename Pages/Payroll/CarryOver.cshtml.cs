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
public class CarryOverModel(HrmsDbContext context, ICurrentCompanyContext companyContext)
    : PageModel
{
    public List<PayrollCarryOverItem> Items { get; set; } = new();
    public Dictionary<long, string> Names { get; set; } = new();

    private bool IsHrOrAdmin() => User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN");

    private IQueryable<long> CompanyEmployees() =>
        context
            .Employees.Where(x =>
                x.CompanyId == companyContext.RequireCompanyId() && x.DeletedAt == null
            )
            .Select(x => x.Id);

    public async Task<IActionResult> OnGetAsync()
    {
        var employees = CompanyEmployees();
        Items = await context
            .PayrollCarryOverItems.AsNoTracking()
            .Where(x => employees.Contains(x.EmployeeId))
            .OrderBy(x => x.Status == "Pending" ? 0 : 1)
            .ThenByDescending(x => x.Id)
            .ToListAsync();
        var ids = Items.Select(x => x.EmployeeId).Distinct().ToList();
        Names = await context
            .Employees.Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.FullName);
        return Page();
    }

    public async Task<IActionResult> OnPostAddAsync(
        long employeeId,
        string section,
        string description,
        decimal amount
    )
    {
        if (!IsHrOrAdmin())
            return Forbid();
        if (
            amount == 0
            || string.IsNullOrWhiteSpace(section)
            || string.IsNullOrWhiteSpace(description)
            || !await CompanyEmployees().ContainsAsync(employeeId)
        )
        {
            TempData["Toast"] =
                "Employee, section, description and a non-zero amount are required.";
            return RedirectToPage();
        }
        context.PayrollCarryOverItems.Add(
            new PayrollCarryOverItem
            {
                EmployeeId = employeeId,
                Section = section.Trim(),
                Description = description.Trim(),
                Amount = amount,
                CreatedBy = User.FindFirstValue(ClaimTypes.Name) ?? "System",
                CreatedAt = DateTime.Now,
            }
        );
        await context.SaveChangesAsync();
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCancelAsync(int id)
    {
        if (!IsHrOrAdmin())
            return Forbid();
        var employees = CompanyEmployees();
        var row = await context.PayrollCarryOverItems.FirstOrDefaultAsync(x =>
            x.Id == id && x.Status == "Pending" && employees.Contains(x.EmployeeId)
        );
        if (row != null)
        {
            row.Status = "Cancelled";
            await context.SaveChangesAsync();
        }
        return RedirectToPage();
    }
}
