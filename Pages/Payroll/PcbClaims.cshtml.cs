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
public class PcbClaimsModel : PageModel
{
    public const int PageSize = 20;

    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _company;
    private readonly IHrmsAuditWriter _audit;
    private readonly INavigationPermissionService _navigation;

    public PcbClaimsModel(
        HrmsDbContext context,
        ICurrentCompanyContext company,
        IHrmsAuditWriter audit,
        INavigationPermissionService navigation
    )
    {
        _context = context;
        _company = company;
        _audit = audit;
        _navigation = navigation;
    }

    [BindProperty(SupportsGet = true)]
    public int Year { get; set; } = DateTime.Today.Year;

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; } = "Pending";

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public bool CanApprove { get; private set; }
    public List<Row> Rows { get; private set; } = new();
    public int Total { get; private set; }
    public int PendingCount { get; private set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));

    public sealed record Row(
        long Id,
        long EmployeeId,
        string EmployeeName,
        string? EmployeeNo,
        string Type,
        string Relief,
        decimal Amount,
        string? Description,
        string? Reference,
        DateTime SubmittedAt,
        string Status,
        int Month,
        string? Reason
    );

    private string Actor => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";

    private async Task<bool> ResolveAccessAsync()
    {
        var access = await _navigation.GetModuleAccessAsync(
            User,
            "pcb-claims",
            HttpContext.RequestAborted
        );
        if (access?.CanViewSensitive != true)
            return false;
        CanApprove = access.IsSystemAccount || access.CanApprove;
        return true;
    }

    private IQueryable<EmployeePcbReliefClaim> CompanyClaims(long companyId) =>
        _context
            .Set<EmployeePcbReliefClaim>()
            .Where(c =>
                _context.Employees.Any(e => e.Id == c.EmployeeId && e.CompanyId == companyId)
            );

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await ResolveAccessAsync())
            return Forbid();
        var companyId = _company.RequireCompanyId();

        PendingCount = await CompanyClaims(companyId)
            .CountAsync(c => c.TaxYear == Year && c.Status == "Pending");

        var q =
            from c in CompanyClaims(companyId).AsNoTracking()
            where c.TaxYear == Year
            join e in _context.Employees.AsNoTracking() on c.EmployeeId equals e.Id
            join r in _context.Set<PcbTaxRelief>().AsNoTracking()
                on c.ReliefId equals (int?)r.Id
                into rj
            from r in rj.DefaultIfEmpty()
            select new
            {
                c,
                e,
                r,
            };

        if (!string.IsNullOrWhiteSpace(Status))
            q = q.Where(x => x.c.Status == Status);
        var term = Search?.Trim();
        if (!string.IsNullOrEmpty(term))
            q = q.Where(x => x.e.FullName!.Contains(term) || x.e.EmployeeNo!.Contains(term));

        Total = await q.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, Pages);

        var page = await q.OrderBy(x => x.c.Status == "Pending" ? 0 : 1)
            .ThenByDescending(x => x.c.Id)
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync();

        Rows = page.Select(x => new Row(
                x.c.Id,
                x.e.Id,
                x.e.FullName ?? "",
                x.e.EmployeeNo,
                x.c.ClaimType,
                x.c.ClaimType == "Zakat"
                    ? "Zakat paid directly to a zakat centre"
                    : (x.r?.Name ?? "Relief"),
                x.c.Amount,
                x.c.Description,
                x.c.DocumentReference,
                x.c.SubmittedAt,
                x.c.Status,
                x.c.TaxMonth,
                x.c.RejectionReason
            ))
            .ToList();

        return Page();
    }

    private IActionResult Back(string msg, bool ok)
    {
        IsSuccess = ok;
        Message = msg;
        return RedirectToPage(
            new
            {
                Year,
                Status,
                Search,
                PageNumber,
            }
        );
    }

    public async Task<IActionResult> OnPostApproveAsync(long id, int month)
    {
        if (!await ResolveAccessAsync() || !CanApprove)
            return Forbid();
        var companyId = _company.RequireCompanyId();
        if (month is < 1 or > 12)
            return Back("Choose the month the claim applies from.", false);

        var claim = await CompanyClaims(companyId)
            .FirstOrDefaultAsync(c => c.Id == id && c.Status == "Pending");
        if (claim == null)
            return Back("That claim is not pending.", false);
        if (long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) &&
            await _context.Users.AnyAsync(u => u.Id == userId && u.EmployeeId == claim.EmployeeId))
            return Forbid();

        if (claim.ClaimType == "Relief")
        {
            var reliefs = await _context
                .Set<PcbTaxRelief>()
                .AsNoTracking()
                .Where(r => r.TaxYear == claim.TaxYear)
                .ToListAsync();
            var relief = reliefs.FirstOrDefault(r => r.Id == claim.ReliefId);
            if (relief == null)
                return Back("The relief no longer exists for that year.", false);

            var mine = await _context
                .Set<EmployeePcbReliefClaim>()
                .AsNoTracking()
                .Where(c => c.EmployeeId == claim.EmployeeId && c.TaxYear == claim.TaxYear)
                .ToListAsync();
            var remaining = PcbClaimRules.Remaining(
                reliefs,
                mine,
                relief,
                countPending: false,
                excludeClaimId: claim.Id
            );

            if (claim.Amount > remaining)
                return Back(
                    $"{relief.Name}: only RM {remaining:N2} of the limit is left after claims already approved. Reject this claim and ask the employee to submit a lower amount.",
                    false
                );
        }

        claim.Status = "Approved";
        claim.TaxMonth = month;
        claim.ApprovedBy = Actor;
        claim.ApprovedAt = DateTime.UtcNow;
        claim.RejectionReason = null;

        _audit.RecordChanges(
            "EmployeePcbReliefClaim",
            AuditAction.Update,
            claim.Id,
            $"Approved a {claim.ClaimType.ToLower()} claim of RM {claim.Amount:N2} from month {month}",
            "PCB claim",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Status",
                    OldValue = "Pending",
                    NewValue = "Approved",
                },
            }
        );
        await _context.SaveChangesAsync();

        return Back("Claim approved. Refresh the payroll run so it is reflected in PCB.", true);
    }

    public async Task<IActionResult> OnPostRejectAsync(long id, string? reason)
    {
        if (!await ResolveAccessAsync() || !CanApprove)
            return Forbid();
        var companyId = _company.RequireCompanyId();
        if (string.IsNullOrWhiteSpace(reason))
            return Back("Enter a reason for rejecting the claim.", false);

        var claim = await CompanyClaims(companyId)
            .FirstOrDefaultAsync(c => c.Id == id && c.Status == "Pending");
        if (claim == null)
            return Back("That claim is not pending.", false);
        if (long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) &&
            await _context.Users.AnyAsync(u => u.Id == userId && u.EmployeeId == claim.EmployeeId))
            return Forbid();

        claim.Status = "Rejected";
        claim.RejectionReason = reason.Trim().Length > 300 ? reason.Trim()[..300] : reason.Trim();
        claim.ApprovedBy = Actor;
        claim.ApprovedAt = DateTime.UtcNow;

        _audit.RecordChanges(
            "EmployeePcbReliefClaim",
            AuditAction.Update,
            claim.Id,
            $"Rejected a {claim.ClaimType.ToLower()} claim of RM {claim.Amount:N2}",
            "PCB claim",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Status",
                    OldValue = "Pending",
                    NewValue = "Rejected",
                },
            }
        );
        await _context.SaveChangesAsync();

        return Back("Claim rejected.", true);
    }
}
