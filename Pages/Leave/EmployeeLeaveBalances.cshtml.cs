using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave;

[Authorize]
public class EmployeeLeaveBalancesModel(
    HrmsDbContext context,
    ICurrentCompanyContext companyContext,
    ILeaveBalanceService balances,
    INavigationPermissionService? navigation = null,
    IHrmsAuditWriter? audit = null
) : PageModel
{
    public const int PageSize = 20;

    public bool CanView { get; private set; }
    public bool CanEdit { get; private set; }

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext c,
        PageHandlerExecutionDelegate next
    )
    {
        if (navigation?.IsDatabaseDriven != true)
            CanView = CanEdit = User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN");
        else
        {
            var ct = HttpContext.RequestAborted;
            var access =
                await navigation.GetModuleAccessAsync(User, "employee-leave-balances", ct)
                ?? await navigation.GetModuleAccessAsync(User, "leave-setup", ct);
            CanView = access != null;
            CanEdit = access != null && (access.IsSystemAccount || access.CanEdit);
        }
        await next();
    }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? DepartmentId { get; set; }

    [BindProperty(SupportsGet = true)]
    public int Year { get; set; } = DateTime.Today.Year;

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty(SupportsGet = true, Name = "employee")]
    public long? SelectedEmployeeId { get; set; }

    public List<Department> Departments { get; private set; } = new();
    public List<EmployeeRow> Rows { get; private set; } = new();
    public int Total { get; private set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    public EmployeeRow? Selected { get; private set; }
    public List<BalanceRow> Balances { get; private set; } = new();

    public sealed class EmployeeRow
    {
        public long Id { get; init; }
        public string Name { get; init; } = "";
        public string? No { get; init; }
    }

    public sealed class BalanceRow
    {
        public int BalanceID { get; init; }
        public string LeaveName { get; init; } = "";
        public bool IsPaid { get; init; }
        public decimal Total { get; init; }
        public decimal Used { get; init; }
        public bool Adjusted { get; init; }
        public string? Remark { get; init; }
    }

    public sealed class BalanceEdit
    {
        public int BalanceID { get; set; }
        public decimal TotalDays { get; set; }
    }

    private IQueryable<Employee> CompanyEmployees(long company) =>
        context
            .Employees.AsNoTracking()
            .Where(x => x.CompanyId == company && x.DeletedAt == null && x.IsActive);

    public async Task OnGetAsync()
    {
        if (!CanView)
            return;
        var company = companyContext.RequireCompanyId();
        Departments = await context
            .Departments.AsNoTracking()
            .Where(d => d.CompanyId == company && d.IsActive)
            .OrderBy(d => d.DepartmentName)
            .ToListAsync();

        var q = CompanyEmployees(company);
        if (DepartmentId.HasValue)
            q = q.Where(x => x.DepartmentId == DepartmentId.Value);
        var term = Search?.Trim();
        if (!string.IsNullOrEmpty(term))
            q = q.Where(x => x.FullName!.Contains(term) || x.EmployeeNo!.Contains(term));

        Total = await q.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, Pages);
        Rows = (
            await q.OrderBy(x => x.FullName)
                .Skip((PageNumber - 1) * PageSize)
                .Take(PageSize)
                .Select(x => new
                {
                    x.Id,
                    x.FullName,
                    x.EmployeeNo,
                })
                .ToListAsync()
        )
            .Select(x => new EmployeeRow
            {
                Id = x.Id,
                Name = x.FullName ?? "",
                No = x.EmployeeNo,
            })
            .ToList();

        if (SelectedEmployeeId.HasValue)
        {
            var e = await CompanyEmployees(company)
                .Where(x => x.Id == SelectedEmployeeId.Value)
                .Select(x => new
                {
                    x.Id,
                    x.FullName,
                    x.EmployeeNo,
                })
                .FirstOrDefaultAsync();
            if (e != null)
            {
                Selected = new EmployeeRow
                {
                    Id = e.Id,
                    Name = e.FullName ?? "",
                    No = e.EmployeeNo,
                };
                Balances = await (
                    from b in context.LeaveBalances.AsNoTracking()
                    join t in context.LeaveTypes.AsNoTracking()
                        on b.LeaveTypeID equals (int?)t.LeaveTypeID
                    where b.EmployeeID == e.Id && b.Year == Year && t.CompanyId == company
                    orderby t.Name
                    select new BalanceRow
                    {
                        BalanceID = b.BalanceID,
                        LeaveName = t.Name,
                        IsPaid = t.IsPaid,
                        Total = b.TotalDays,
                        Used = b.UsedDays ?? 0m,
                        Adjusted = b.IsManuallyAdjusted,
                        Remark = b.AdjustmentRemark,
                    }
                ).ToListAsync();
            }
        }
    }

    private IActionResult Back(long employeeId) =>
        RedirectToPage(
            new
            {
                employee = employeeId,
                Year,
                Search,
                DepartmentId,
                PageNumber,
            }
        );

    public async Task<IActionResult> OnPostSaveAsync(
        long employeeId,
        int year,
        List<BalanceEdit>? items,
        string? remark
    )
    {
        if (!CanEdit)
            return Forbid();
        var company = companyContext.RequireCompanyId();
        if (!await CompanyEmployees(company).AnyAsync(x => x.Id == employeeId))
            return NotFound();
        Year = year;

        var ids = (items ?? new()).Select(i => i.BalanceID).ToList();
        var rows = await (
            from b in context.LeaveBalances
            join t in context.LeaveTypes on b.LeaveTypeID equals (int?)t.LeaveTypeID
            where
                ids.Contains(b.BalanceID)
                && b.EmployeeID == employeeId
                && b.Year == year
                && t.CompanyId == company
            select new
            {
                Balance = b,
                t.Name,
                t.IsPaid,
            }
        ).ToListAsync();

        var by = User.FindFirstValue(ClaimTypes.Name);
        var changed = 0;
        foreach (var item in items ?? new())
        {
            var row = rows.FirstOrDefault(r => r.Balance.BalanceID == item.BalanceID);
            if (row == null)
                continue;
            var total = decimal.Round(item.TotalDays, 2);
            var used = row.Balance.UsedDays ?? 0m;

            if (total < 0 || total > 365)
            {
                TempData["Toast"] = $"{row.Name}: total days must be 0 to 365.";
                return Back(employeeId);
            }
            if (row.IsPaid && total < used)
            {
                TempData["Toast"] =
                    $"{row.Name}: total cannot be less than the {used:0.##} days already used.";
                return Back(employeeId);
            }
            if (total == row.Balance.TotalDays)
                continue;

            var old = row.Balance.TotalDays;
            row.Balance.TotalDays = total;
            row.Balance.IsManuallyAdjusted = true;
            row.Balance.AdjustedBy = by;
            row.Balance.AdjustedAt = DateTime.UtcNow;
            row.Balance.AdjustmentRemark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim();
            changed++;

            audit?.RecordChanges(
                "LeaveBalance",
                AuditAction.Update,
                row.Balance.BalanceID,
                $"Adjusted {year} {row.Name} balance for employee {employeeId}",
                "Leave Balance",
                new List<AuditChange>
                {
                    new()
                    {
                        Field = "Total days",
                        OldValue = old,
                        NewValue = total,
                    },
                }
            );
        }

        await context.SaveChangesAsync();
        TempData["Toast"] = changed == 0 ? "No changes to save." : $"{changed} balance(s) updated.";
        return Back(employeeId);
    }

    // Creates any balance rows this employee is missing for the year (existing rows are untouched).
    public async Task<IActionResult> OnPostCreateMissingAsync(long employeeId, int year)
    {
        if (!CanEdit)
            return Forbid();
        var company = companyContext.RequireCompanyId();
        if (!await CompanyEmployees(company).AnyAsync(x => x.Id == employeeId))
            return NotFound();
        Year = year;
        await balances.EnsureBalancesAsync(employeeId, year);
        TempData["Toast"] = "Missing balances created.";
        return Back(employeeId);
    }
}
