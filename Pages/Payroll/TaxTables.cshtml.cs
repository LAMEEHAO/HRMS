using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class TaxTablesModel : PageModel
{
    private const decimal TopBand = 999_999_999m;
    private const decimal RebateBoundary = 35_000m;
    private static readonly string[] UsedStatuses =
    {
        "Approved",
        "Bank File Generated",
        "Bank File Sent",
        "Paid",
    };

    private readonly HrmsDbContext _context;
    private readonly IHrmsAuditWriter _audit;
    private readonly INavigationPermissionService _navigation;

    public TaxTablesModel(
        HrmsDbContext context,
        IHrmsAuditWriter audit,
        INavigationPermissionService navigation
    )
    {
        _context = context;
        _audit = audit;
        _navigation = navigation;
    }

    [BindProperty(SupportsGet = true)]
    public int Year { get; set; } = DateTime.Today.Year;

    [BindProperty(SupportsGet = true, Name = "band")]
    public int? BandId { get; set; } // 0 = add, >0 = edit

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public bool CanEdit { get; private set; }
    public bool CanVerify { get; private set; }
    public bool PanelOpen { get; private set; }

    public List<int> Years { get; private set; } = new();
    public PcbTaxYear? YearRow { get; private set; }
    public List<PcbTaxBracket> Bands { get; private set; } = new();
    public List<PcbTaxRelief> Reliefs { get; private set; } = new();
    public List<string> Warnings { get; private set; } = new();
    public int PayrollRunsInYear { get; private set; }
    public bool RequiresReason => PayrollRunsInYear > 0;
    public PcbTaxBracket EditBand { get; private set; } = new();

    private string Actor => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";

    private async Task<bool> ResolveAccessAsync()
    {
        var access = await _navigation.GetModuleAccessAsync(
            User,
            "pcb-tax-tables",
            HttpContext.RequestAborted
        );
        if (access == null)
            return false;
        CanEdit = access.IsSystemAccount || access.CanEdit;
        CanVerify = access.IsSystemAccount || access.CanApprove;
        return true;
    }

    // The setup that owns the bands for a year (the LHDN table is the same for every company).
    private async Task<int?> OwnerSetupIdAsync(int year)
    {
        var id = await _context
            .Set<PcbTaxBracket>()
            .Where(b => b.TaxYear == year)
            .OrderBy(b => b.PayrollSetupId)
            .Select(b => (int?)b.PayrollSetupId)
            .FirstOrDefaultAsync();
        if (id != null)
            return id;

        id = await _context
            .Set<PcbTaxBracket>()
            .OrderBy(b => b.PayrollSetupId)
            .Select(b => (int?)b.PayrollSetupId)
            .FirstOrDefaultAsync();
        return id
            ?? await _context
                .PayrollSetup.OrderBy(s => s.Id)
                .Select(s => (int?)s.Id)
                .FirstOrDefaultAsync();
    }

    private async Task LoadAsync()
    {
        Years = await _context
            .Set<PcbTaxYear>()
            .OrderByDescending(y => y.TaxYear)
            .Select(y => y.TaxYear)
            .ToListAsync();
        if (Years.Count > 0 && !Years.Contains(Year))
            Year = Years[0];

        YearRow = await _context
            .Set<PcbTaxYear>()
            .AsNoTracking()
            .FirstOrDefaultAsync(y => y.TaxYear == Year);

        var owner = await _context
            .Set<PcbTaxBracket>()
            .Where(b => b.TaxYear == Year && b.IsActive)
            .OrderBy(b => b.PayrollSetupId)
            .Select(b => (int?)b.PayrollSetupId)
            .FirstOrDefaultAsync();

        Bands =
            owner == null
                ? new()
                : await _context
                    .Set<PcbTaxBracket>()
                    .AsNoTracking()
                    .Where(b => b.TaxYear == Year && b.IsActive && b.PayrollSetupId == owner)
                    .OrderBy(b => b.LowerLimit)
                    .ToListAsync();

        Reliefs = await _context
            .Set<PcbTaxRelief>()
            .AsNoTracking()
            .Where(r => r.TaxYear == Year)
            .OrderBy(r => r.Kind == "Compulsory" ? 0 : 1)
            .ThenBy(r => r.SortOrder)
            .ToListAsync();

        PayrollRunsInYear = await UsedInPayrollCountAsync(Year);
        BuildWarnings();
    }

    private Task<int> UsedInPayrollCountAsync(int year)
    {
        var prefix = year + "-";
        return _context.PayrollRuns.CountAsync(r =>
            r.PayPeriod.StartsWith(prefix) && r.Status != null && UsedStatuses.Contains(r.Status)
        );
    }

    // Recomputes B from the band before it. The only expected jump is where the rebate stops (RM35,000).
    private void BuildWarnings()
    {
        Warnings = new();
        if (Bands.Count == 0)
        {
            Warnings.Add(Loc.T("This year has no bands."));
            return;
        }

        for (var i = 1; i < Bands.Count; i++)
        {
            var prev = Bands[i - 1];
            var next = Bands[i];

            if (next.LowerLimit != prev.UpperLimit)
                Warnings.Add(
                    Loc.T("The band ending at {0:N2} is followed by one starting at {1:N2}: there is a gap or an overlap.", prev.UpperLimit, next.LowerLimit)
                );

            void Check(string category, decimal prevB, decimal nextB, decimal rebate)
            {
                var expected = prevB + (next.LowerLimit - prev.LowerLimit) * prev.Rate();
                if (next.LowerLimit == RebateBoundary)
                    expected += rebate;
                if (Math.Abs(nextB - expected) > 0.01m)
                    Warnings.Add(
                        Loc.T("Band from {0:N2}, {1}: B is {2:N2} but the band before implies {3:N2}.", next.LowerLimit, category, nextB, expected)
                    );
            }

            Check(Loc.T("categories 1 and 3"), prev.BaseTaxCategory1And3, next.BaseTaxCategory1And3, 400m);
            Check(Loc.T("category 2"), prev.BaseTaxCategory2, next.BaseTaxCategory2, 800m);
        }

        if (Bands[^1].UpperLimit != TopBand)
            Warnings.Add(
                Loc.T("The top band has an upper limit. Leave it blank so every income is covered.")
            );
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await ResolveAccessAsync())
            return Forbid();
        await LoadAsync();

        if (CanEdit && BandId.HasValue)
        {
            if (BandId.Value > 0)
            {
                var existing = Bands.FirstOrDefault(b => b.Id == BandId.Value);
                if (existing != null)
                {
                    EditBand = existing;
                    PanelOpen = true;
                }
            }
            else
            {
                EditBand = new PcbTaxBracket { TaxYear = Year };
                PanelOpen = true;
            }
        }
        return Page();
    }

    // ---------------------------------------------------------------- helpers
    private IActionResult Back(string message, bool ok, int year)
    {
        IsSuccess = ok;
        Message = message;
        return RedirectToPage(new { year });
    }

    private async Task TouchYearAsync(int year)
    {
        var row = await _context.Set<PcbTaxYear>().FirstOrDefaultAsync(y => y.TaxYear == year);
        if (row == null)
        {
            _context.Add(new PcbTaxYear { TaxYear = year, CreatedBy = Actor });
            return;
        }
        row.IsVerified = false; // any change means the figures must be checked again
        row.VerifiedBy = null;
        row.VerifiedAt = null;
    }

    private void Audit(
        long id,
        string description,
        string field,
        object? oldValue,
        object? newValue
    ) =>
        _audit.RecordChanges(
            "PcbTaxTable",
            AuditAction.Update,
            id,
            description,
            "PCB tax tables",
            new List<AuditChange>
            {
                new()
                {
                    Field = field,
                    OldValue = oldValue,
                    NewValue = newValue,
                },
            }
        );

    private static string Describe(PcbTaxBracket b) =>
        $"M {b.LowerLimit:N2} to {(b.UpperLimit >= TopBand ? "no limit" : b.UpperLimit.ToString("N2"))}, "
        + $"R {b.TaxRate * 100m:0.####}%, B {b.BaseTaxCategory1And3:N2} / {b.BaseTaxCategory2:N2}";

    // ---------------------------------------------------------------- bands
    public async Task<IActionResult> OnPostSaveBandAsync(
        int year,
        int id,
        decimal lower,
        decimal? upper,
        decimal ratePercent,
        decimal b13,
        decimal b2,
        string? reason
    )
    {
        if (!await ResolveAccessAsync() || !CanEdit)
            return Forbid();

        var top = upper ?? TopBand;
        if (lower < 0m)
            return Back(Loc.T("The band cannot start below 0."), false, year);
        if (top <= lower)
            return Back(Loc.T("The band must end above where it starts."), false, year);
        if (ratePercent < 0m || ratePercent > 100m)
            return Back(Loc.T("The rate must be between 0 and 100 per cent."), false, year);
        if (Math.Abs(b13) > 1_000_000_000m || Math.Abs(b2) > 1_000_000_000m)
            return Back(Loc.T("B is out of range."), false, year);

        var others = await _context
            .Set<PcbTaxBracket>()
            .Where(b => b.TaxYear == year && b.IsActive && b.Id != id)
            .ToListAsync();
        if (others.Any(o => lower < o.UpperLimit && top > o.LowerLimit))
            return Back(Loc.T("This band overlaps another band."), false, year);

        if (await UsedInPayrollCountAsync(year) > 0 && string.IsNullOrWhiteSpace(reason))
            return Back(
                Loc.T("Payroll has already been approved in this year. Enter a reason for the change."),
                false,
                year
            );

        PcbTaxBracket band;
        string? before = null;
        if (id > 0)
        {
            band =
                await _context
                    .Set<PcbTaxBracket>()
                    .FirstOrDefaultAsync(b => b.Id == id && b.TaxYear == year)
                ?? throw new InvalidOperationException("Band not found.");
            before = Describe(band);
        }
        else
        {
            var owner = await OwnerSetupIdAsync(year);
            if (owner == null)
                return Back(Loc.T("Payroll Setup has not been configured."), false, year);

            var maxOrder =
                await _context
                    .Set<PcbTaxBracket>()
                    .Where(b => b.TaxYear == year && b.PayrollSetupId == owner)
                    .MaxAsync(b => (int?)b.BracketOrder)
                ?? 0;

            band = new PcbTaxBracket
            {
                PayrollSetupId = owner.Value,
                TaxYear = year,
                BracketOrder = maxOrder + 1,
                IsActive = true,
            };
            _context.Add(band);
        }

        band.LowerLimit = lower;
        band.UpperLimit = top;
        band.TaxRate = ratePercent / 100m;
        band.BaseTaxCategory1And3 = b13;
        band.BaseTaxCategory2 = b2;

        await TouchYearAsync(year);
        await _context.SaveChangesAsync();

        Audit(
            band.Id,
            $"{(id > 0 ? "Changed" : "Added")} PCB band for {year}"
                + (string.IsNullOrWhiteSpace(reason) ? "" : $": {reason.Trim()}"),
            "Band",
            before,
            Describe(band)
        );
        await _context.SaveChangesAsync();

        return Back(
            Loc.T("Band saved. The year is no longer verified: check the figures and verify it again."),
            true,
            year
        );
    }

    public async Task<IActionResult> OnPostDeleteBandAsync(int year, int id, string? reason)
    {
        if (!await ResolveAccessAsync() || !CanEdit)
            return Forbid();

        if (await UsedInPayrollCountAsync(year) > 0 && string.IsNullOrWhiteSpace(reason))
            return Back(
                Loc.T("Payroll has already been approved in this year. Enter a reason for the change."),
                false,
                year
            );

        var band = await _context
            .Set<PcbTaxBracket>()
            .FirstOrDefaultAsync(b => b.Id == id && b.TaxYear == year);
        if (band == null)
            return Back(Loc.T("Band not found."), false, year);

        var before = Describe(band);
        _context.Remove(band);
        await TouchYearAsync(year);
        Audit(
            id,
            $"Removed PCB band for {year}"
                + (string.IsNullOrWhiteSpace(reason) ? "" : $": {reason.Trim()}"),
            "Band",
            before,
            null
        );
        await _context.SaveChangesAsync();

        return Back(Loc.T("Band removed. The year is no longer verified."), true, year);
    }

    // ---------------------------------------------------------------- reliefs
    public async Task<IActionResult> OnPostSaveReliefAsync(
        int year,
        int id,
        decimal limit,
        bool isActive,
        string? reason
    )
    {
        if (!await ResolveAccessAsync() || !CanEdit)
            return Forbid();
        if (limit < 0m || limit > 1_000_000m)
            return Back(Loc.T("The limit must be between 0 and 1,000,000."), false, year);

        if (await UsedInPayrollCountAsync(year) > 0 && string.IsNullOrWhiteSpace(reason))
            return Back(
                Loc.T("Payroll has already been approved in this year. Enter a reason for the change."),
                false,
                year
            );

        var relief = await _context
            .Set<PcbTaxRelief>()
            .FirstOrDefaultAsync(r => r.Id == id && r.TaxYear == year);
        if (relief == null)
            return Back(Loc.T("Relief not found."), false, year);

        var before = $"{relief.AnnualLimit:N2}, {(relief.IsActive ? "on" : "off")}";
        relief.AnnualLimit = limit;
        relief.IsActive = isActive;

        await TouchYearAsync(year);
        Audit(
            id,
            $"Changed relief {relief.Code} for {year}"
                + (string.IsNullOrWhiteSpace(reason) ? "" : $": {reason.Trim()}"),
            relief.Name,
            before,
            $"{limit:N2}, {(isActive ? "on" : "off")}"
        );
        await _context.SaveChangesAsync();

        return Back(Loc.T("{0} saved. The year is no longer verified.", relief.Name), true, year);
    }

    // ---------------------------------------------------------------- year lifecycle
    public async Task<IActionResult> OnPostCopyYearAsync(int from, int to)
    {
        if (!await ResolveAccessAsync() || !CanEdit)
            return Forbid();
        if (to < 2000 || to > 2100)
            return Back(Loc.T("Enter a valid year."), false, from);

        var exists =
            await _context.Set<PcbTaxYear>().AnyAsync(y => y.TaxYear == to)
            || await _context.Set<PcbTaxBracket>().AnyAsync(b => b.TaxYear == to)
            || await _context.Set<PcbTaxRelief>().AnyAsync(r => r.TaxYear == to);
        if (exists)
            return Back(Loc.T("{0} already exists.", to), false, from);

        var owner = await _context
            .Set<PcbTaxBracket>()
            .Where(b => b.TaxYear == from && b.IsActive)
            .OrderBy(b => b.PayrollSetupId)
            .Select(b => (int?)b.PayrollSetupId)
            .FirstOrDefaultAsync();
        var bands =
            owner == null
                ? new()
                : await _context
                    .Set<PcbTaxBracket>()
                    .AsNoTracking()
                    .Where(b => b.TaxYear == from && b.IsActive && b.PayrollSetupId == owner)
                    .ToListAsync();
        var reliefs = await _context
            .Set<PcbTaxRelief>()
            .AsNoTracking()
            .Where(r => r.TaxYear == from)
            .ToListAsync();

        if (bands.Count == 0 && reliefs.Count == 0)
            return Back(Loc.T("{0} has nothing to copy.", from), false, from);

        foreach (var b in bands)
            _context.Add(
                new PcbTaxBracket
                {
                    PayrollSetupId = b.PayrollSetupId,
                    TaxYear = to,
                    BracketOrder = b.BracketOrder,
                    LowerLimit = b.LowerLimit,
                    UpperLimit = b.UpperLimit,
                    TaxRate = b.TaxRate,
                    BaseTaxCategory1And3 = b.BaseTaxCategory1And3,
                    BaseTaxCategory2 = b.BaseTaxCategory2,
                    IsActive = true,
                }
            );

        foreach (var r in reliefs)
            _context.Add(
                new PcbTaxRelief
                {
                    TaxYear = to,
                    Code = r.Code,
                    Name = r.Name,
                    Kind = r.Kind,
                    AnnualLimit = r.AnnualLimit,
                    IsPerUnit = r.IsPerUnit,
                    GroupCode = r.GroupCode,
                    GroupLimit = r.GroupLimit,
                    ValidFromYear = r.ValidFromYear,
                    ValidToYear = r.ValidToYear,
                    SortOrder = r.SortOrder,
                    Notes = r.Notes,
                    IsActive = r.IsActive && (r.ValidToYear == null || r.ValidToYear >= to), // expired reliefs come across switched off
                }
            );

        _context.Add(new PcbTaxYear { TaxYear = to, CreatedBy = Actor });
        await _context.SaveChangesAsync();

        Audit(to, $"Created PCB tax tables for {to} from {from}", "Year", null, to);
        await _context.SaveChangesAsync();

        return Back(
            Loc.T("{0} created from {1}. Check every figure against LHDN's specification for {0}, then verify it.", to, from),
            true,
            to
        );
    }

    public async Task<IActionResult> OnPostVerifyAsync(int year, bool verified)
    {
        if (!await ResolveAccessAsync() || !CanVerify)
            return Forbid();

        var row = await _context.Set<PcbTaxYear>().FirstOrDefaultAsync(y => y.TaxYear == year);
        if (row == null)
            return Back(Loc.T("Year not found."), false, year);

        if (verified)
        {
            var bands = await _context
                .Set<PcbTaxBracket>()
                .CountAsync(b => b.TaxYear == year && b.IsActive);
            var hasIndividual = await _context
                .Set<PcbTaxRelief>()
                .AnyAsync(r => r.TaxYear == year && r.Code == "INDIVIDUAL" && r.IsActive);
            if (bands == 0 || !hasIndividual)
                return Back(
                    Loc.T("A year needs its bands and the individual relief before it can be verified."),
                    false,
                    year
                );
        }

        row.IsVerified = verified;
        row.VerifiedBy = verified ? Actor : null;
        row.VerifiedAt = verified ? DateTime.UtcNow : null;

        Audit(
            year,
            verified
                ? $"Verified PCB tax tables for {year}"
                : $"Withdrew verification of PCB tax tables for {year}",
            "Verified",
            !verified,
            verified
        );
        await _context.SaveChangesAsync();

        return Back(
            verified
                ? Loc.T("{0} verified. Payroll can now calculate PCB for this year.", year)
                : Loc.T("Verification withdrawn. Payroll will refuse {0}.", year),
            true,
            year
        );
    }
}

internal static class PcbBracketExtensions
{
    public static decimal Rate(this PcbTaxBracket b) => b.TaxRate;
}
