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
public class MyTaxReliefsModel : PageModel
{
    private readonly HrmsDbContext _context;

    public MyTaxReliefsModel(HrmsDbContext context) => _context = context;

    public int Year => DateTime.Today.Year;

    [BindProperty(SupportsGet = true, Name = "mode")]
    public string? Mode { get; set; }

    public bool PanelOpen { get; private set; }

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public string EmployeeName { get; private set; } = "";
    public bool HasEmployee { get; private set; }
    public EmployeePcbProfile? Profile { get; private set; }
    public List<ReliefRow> Reliefs { get; private set; } = new();
    public List<ClaimRow> Claims { get; private set; } = new();

    public sealed record ReliefRow(
        int Id,
        string Name,
        string Code,
        decimal Limit,
        decimal Remaining,
        string? Notes
    );

    public sealed record ClaimRow(
        long Id,
        string Type,
        string Name,
        decimal Amount,
        string? Description,
        string? Reference,
        string Status,
        int Month,
        DateTime SubmittedAt,
        string? Reason
    );

    private async Task<Employee?> CurrentEmployeeAsync()
    {
        long? id = long.TryParse(User.FindFirstValue("employee_id"), out var c) ? c : null;
        if (
            id == null
            && long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
        )
            id = await _context
                .Users.Where(x => x.Id == userId)
                .Select(x => x.EmployeeId)
                .FirstOrDefaultAsync();

        return id.HasValue
            ? await _context
                .Employees.AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == id.Value && e.DeletedAt == null)
            : null;
    }

    private Task<List<PcbTaxRelief>> ClaimableReliefsAsync() =>
        _context
            .Set<PcbTaxRelief>()
            .AsNoTracking()
            .Where(r =>
                r.TaxYear == Year
                && r.Kind == "Optional"
                && r.IsActive
                && (r.ValidFromYear == null || r.ValidFromYear <= Year)
                && (r.ValidToYear == null || r.ValidToYear >= Year)
            )
            .OrderBy(r => r.SortOrder)
            .ToListAsync();

    public async Task<IActionResult> OnGetAsync()
    {
        var employee = await CurrentEmployeeAsync();
        if (employee == null)
            return Page();

        HasEmployee = true;
        PanelOpen = string.Equals(Mode, "claim", StringComparison.OrdinalIgnoreCase);
        EmployeeName = employee.FullName ?? "";

        Profile = await _context
            .Set<EmployeePcbProfile>()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.EmployeeId == employee.Id && p.TaxYear == Year);

        var reliefs = await ClaimableReliefsAsync();
        var mine = await _context
            .Set<EmployeePcbReliefClaim>()
            .AsNoTracking()
            .Where(c => c.EmployeeId == employee.Id && c.TaxYear == Year)
            .OrderByDescending(c => c.Id)
            .ToListAsync();

        Reliefs = reliefs
            .Select(r => new ReliefRow(
                r.Id,
                r.Name,
                r.Code,
                r.AnnualLimit,
                PcbClaimRules.Remaining(reliefs, mine, r, countPending: true),
                r.Notes
            ))
            .ToList();

        var names = reliefs.ToDictionary(r => r.Id, r => r.Name);
        var allNames = await _context
            .Set<PcbTaxRelief>()
            .AsNoTracking()
            .Where(r => r.TaxYear == Year)
            .ToDictionaryAsync(r => r.Id, r => r.Name);

        Claims = mine.Select(c => new ClaimRow(
                c.Id,
                c.ClaimType,
                c.ClaimType == "Zakat"
                    ? "Zakat paid directly to a zakat centre"
                    : (
                        c.ReliefId.HasValue && allNames.TryGetValue(c.ReliefId.Value, out var n)
                            ? n
                            : "Relief"
                    ),
                c.Amount,
                c.Description,
                c.DocumentReference,
                c.Status,
                c.TaxMonth,
                c.SubmittedAt,
                c.RejectionReason
            ))
            .ToList();

        return Page();
    }

    public async Task<IActionResult> OnPostSubmitAsync(
        string claimType,
        int? reliefId,
        decimal amount,
        string? description,
        string? documentReference
    )
    {
        var employee = await CurrentEmployeeAsync();
        if (employee == null)
            return Forbid();

        IActionResult Back(string msg, bool ok)
        {
            IsSuccess = ok;
            Message = msg;
            return ok ? RedirectToPage() : RedirectToPage(new { mode = "claim" });
        }

        amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        if (amount <= 0m || amount > 1_000_000m)
            return Back("Enter an amount above 0.", false);
        if (claimType is not ("Relief" or "Zakat"))
            return Back("Choose what you are claiming.", false);

        var claim = new EmployeePcbReliefClaim
        {
            EmployeeId = employee.Id,
            TaxYear = Year,
            TaxMonth = DateTime.Today.Month,
            ClaimType = claimType,
            Amount = amount,
            Status = "Pending",
            Description = Trim(description, 300),
            DocumentReference = Trim(documentReference, 100),
        };

        if (claimType == "Relief")
        {
            var reliefs = await ClaimableReliefsAsync();
            var relief = reliefs.FirstOrDefault(r => r.Id == reliefId);
            if (relief == null)
                return Back("Choose a relief from the list.", false);

            var mine = await _context
                .Set<EmployeePcbReliefClaim>()
                .AsNoTracking()
                .Where(c => c.EmployeeId == employee.Id && c.TaxYear == Year)
                .ToListAsync();
            var remaining = PcbClaimRules.Remaining(reliefs, mine, relief, countPending: true);

            if (amount > remaining)
                return Back(
                    $"{relief.Name}: only RM {remaining:N2} of the RM {relief.AnnualLimit:N2} limit is left this year (pending claims count).",
                    false
                );

            claim.ReliefId = relief.Id;
        }

        _context.Add(claim);
        await _context.SaveChangesAsync();
        return Back(
            "Claim submitted. HR will review it, and approved claims reduce your tax deduction from that month's payroll.",
            true
        );
    }

    public async Task<IActionResult> OnPostCancelAsync(long id)
    {
        var employee = await CurrentEmployeeAsync();
        if (employee == null)
            return Forbid();

        var claim = await _context
            .Set<EmployeePcbReliefClaim>()
            .FirstOrDefaultAsync(c =>
                c.Id == id && c.EmployeeId == employee.Id && c.Status == "Pending"
            );
        if (claim == null)
        {
            IsSuccess = false;
            Message = "Only your own pending claims can be withdrawn.";
            return RedirectToPage();
        }

        _context.Remove(claim);
        await _context.SaveChangesAsync();
        IsSuccess = true;
        Message = "Claim withdrawn.";
        return RedirectToPage();
    }

    private static string? Trim(string? s, int max) =>
        string.IsNullOrWhiteSpace(s) ? null : (s.Trim().Length > max ? s.Trim()[..max] : s.Trim());
}
