using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave;

/// <summary>
/// Employee page to carry forward or forfeit unused leave at year end. The rules and the saving
/// are in LeaveCarryElectionService (the same service the My Leave card uses); this page is
/// always reachable and explains the state: not turned on, opens later, or open now.
/// </summary>
[Authorize]
public class CarryForwardModel(
    HrmsDbContext db,
    ICurrentCompanyContext companyContext,
    LeaveCarryElectionService carry,
    LeaveYearService years,
    ILeaveBalanceService balances
) : PageModel
{
    public bool HasEmployee { get; private set; }
    public string EmployeeName { get; private set; } = "";
    public LeaveYearService.Period? CurrentLeave { get; private set; }
    public LeaveCarryElectionService.Window? Window { get; private set; }

    public sealed record HistoryRow(
        int FromYear,
        string LeaveType,
        string Choice,
        decimal Unused,
        int Cap,
        DateTime ElectedAt
    );

    public sealed record BroughtForwardRow(string LeaveType, decimal Carried, decimal Forfeited);

    public List<HistoryRow> History { get; private set; } = new();
    public List<BroughtForwardRow> BroughtForward { get; private set; } = new();

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public bool IsSuccess { get; set; }

    // ---- what each row would do, given the saved choice or the default ----

    public string EffectiveChoice(LeaveCarryElectionService.Card card) =>
        Window is { Enabled: false }
            ? LeaveCarryElectionService.Carry // not turned on: unused days carry automatically
            : card.Choice ?? Window?.DefaultChoice ?? LeaveCarryElectionService.Carry;

    public decimal CarryDays(LeaveCarryElectionService.Card card) =>
        EffectiveChoice(card) == LeaveCarryElectionService.Carry ? card.WouldCarry : 0m;

    public decimal ForfeitDays(LeaveCarryElectionService.Card card) =>
        card.Unused - CarryDays(card);

    public decimal TotalUnused => Window?.Cards.Sum(c => c.Unused) ?? 0m;
    public decimal TotalCarry => Window?.Cards.Sum(c => CarryDays(c)) ?? 0m;
    public decimal TotalForfeit => Window?.Cards.Sum(c => ForfeitDays(c)) ?? 0m;

    // =========================================================
    // CURRENT EMPLOYEE (always inside the current company)
    // =========================================================

    private async Task<(long UserId, Employee? Employee)> GetEmployeeAsync()
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return (0, null);

        var companyId = companyContext.RequireCompanyId();

        var employeeId = await db
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();
        if (employeeId == null)
            return (userId, null);

        var employee = await db
            .Employees.AsNoTracking()
            .FirstOrDefaultAsync(e =>
                e.Id == employeeId.Value && e.CompanyId == companyId && e.DeletedAt == null
            );
        return (userId, employee);
    }

    // =========================================================
    // GET
    // =========================================================

    public async Task<IActionResult> OnGetAsync()
    {
        var (_, employee) = await GetEmployeeAsync();
        if (employee == null)
            return Page(); // the view explains that no employee record was found

        HasEmployee = true;
        EmployeeName = employee.FullName ?? "";

        CurrentLeave = await years.GetPeriodAsync(employee.CompanyId, DateTime.Today);
        await balances.EnsureBalancesAsync(employee.Id, CurrentLeave.Label);

        // previewWhenClosed: outside the window the cards are still built, read-only.
        Window = await carry.GetAsync(employee.CompanyId, employee.Id, previewWhenClosed: true);

        History = await (
            from e in db.Set<LeaveCarryForwardElection>().AsNoTracking()
            join lt in db.LeaveTypes.AsNoTracking() on e.LeaveTypeId equals lt.LeaveTypeID
            where e.EmployeeId == employee.Id
            orderby e.FromYear descending, lt.Name
            select new HistoryRow(
                e.FromYear,
                lt.Name,
                e.Choice,
                e.UnusedDays,
                e.CapDays,
                e.ElectedAt
            )
        ).ToListAsync();

        var thisYear = await balances.GetBalancesAsync(employee.Id, CurrentLeave.Label);
        BroughtForward = thisYear
            .Where(b => (b.CarriedForwardDays ?? 0m) > 0m || (b.ForfeitedDays ?? 0m) > 0m)
            .Select(b => new BroughtForwardRow(
                b.LeaveTypeName ?? "",
                b.CarriedForwardDays ?? 0m,
                b.ForfeitedDays ?? 0m
            ))
            .OrderBy(b => b.LeaveType)
            .ToList();

        return Page();
    }

    // =========================================================
    // SAVE CHOICES (one form for every leave type)
    // =========================================================

    public async Task<IActionResult> OnPostSaveAsync(Dictionary<int, string>? choices)
    {
        var (userId, employee) = await GetEmployeeAsync();
        if (employee == null)
            return Forbid();

        if (choices == null || choices.Count == 0)
        {
            Message = "Choose carry forward or forfeit for at least one leave type.";
            IsSuccess = false;
            return RedirectToPage();
        }

        var messages = new List<string>();
        var allOk = true;
        foreach (var (leaveTypeId, choice) in choices)
        {
            // The service re-checks that the window is open and that the leave type is eligible.
            var result = await carry.ElectAsync(
                employee.CompanyId,
                employee.Id,
                userId,
                leaveTypeId,
                choice
            );
            allOk &= result.Ok;
            messages.Add(result.Message);
        }

        Message = string.Join(" ", messages);
        IsSuccess = allOk;
        return RedirectToPage();
    }
}
