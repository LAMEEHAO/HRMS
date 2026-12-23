using System.Globalization;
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
public class FiscalYearModel(
    HrmsDbContext db,
    ICurrentCompanyContext companyContext,
    LeaveYearService years,
    ILeaveBalanceService balances,
    IHrmsAuditWriter audit,
    INavigationPermissionService? navigation = null
) : PageModel
{
    private const string Slug = "fiscal-year-setup";

    public bool CanView { get; private set; }

    /// <summary>Configure the fiscal year and the leave cycle: Super Admin, or any role with Edit on this module.</summary>
    public bool CanEdit { get; private set; }

    /// <summary>Generate year-end balances: Super Admin, or whoever has Edit on this module.</summary>
    public bool CanGenerate { get; private set; }

    public sealed record CarryRow(
        string Employee,
        string EmployeeNo,
        string LeaveType,
        decimal Remaining,
        int Cap,
        string Choice,
        string Source,
        decimal Carry,
        decimal Forfeit
    );

    public List<CarryRow> CarryPreview { get; private set; } = new();
    public decimal TotalCarry => CarryPreview.Sum(r => r.Carry);
    public decimal TotalForfeit => CarryPreview.Sum(r => r.Forfeit);

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext context,
        PageHandlerExecutionDelegate next
    )
    {
        var superAdmin = User.IsInRole("SUPER_ADMIN");
        if (navigation?.IsDatabaseDriven == true)
        {
            var access = await navigation.GetModuleAccessAsync(
                User,
                Slug,
                HttpContext.RequestAborted
            );
            CanView = access != null || superAdmin;
            CanGenerate =
                superAdmin || (access != null && (access.IsSystemAccount || access.CanEdit));
        }
        else
        {
            CanView = superAdmin || User.IsInRole("HR_MANAGER");
            CanGenerate = CanView;
        }
        // Any role with Edit on this module (same rule as generating balances)
        CanEdit = CanGenerate;
        await next();
    }

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public FiscalYearSetting Fiscal { get; private set; } = new();
    public LeaveYearSetting LeaveRule { get; private set; } = new();
    public LeaveYearService.Period CurrentFiscal { get; private set; } = null!;
    public LeaveYearService.Period CurrentLeave { get; private set; } = null!;
    public List<LeaveYearService.Period> FiscalYears { get; private set; } = new();
    public List<LeavePeriod> Periods { get; private set; } = new();
    public int NextLabel { get; private set; }

    [BindProperty(SupportsGet = true, Name = "tab")]
    public string? Tab { get; set; }

    public string ActiveTab =>
        CanGenerate && string.Equals(Tab, "balances", StringComparison.OrdinalIgnoreCase)
            ? "balances"
            : "fiscal";
    public bool ShowLeaveYears { get; private set; }
    public bool LeaveFollowsFiscal => Fiscal.LeaveCycle == "Fiscal";
    public HashSet<int> LockedLabels { get; private set; } = new();

    private static string Normalise(int month, int day, string labelBy) =>
        month == 1 && day == 1 ? "StartYear" : labelBy;

    public static string MonthName(int m) =>
        CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m);

    public static LeaveYearService.Period FiscalPeriod(FiscalYearSetting s, DateTime date)
    {
        var anchor = new DateTime(date.Year, s.StartMonth, s.StartDay);
        var start = date.Date >= anchor ? anchor : anchor.AddYears(-1);
        var end = start.AddYears(1).AddDays(-1);
        return new(s.LabelBy == "EndYear" ? end.Year : start.Year, start, end);
    }

    private FiscalYearSetting Effective(
        FiscalYearSetting? stored,
        LeaveYearSetting rule,
        long company
    ) =>
        stored
        ?? new FiscalYearSetting
        {
            CompanyId = company,
            StartMonth = rule.StartMonth,
            StartDay = rule.StartDay,
            LabelBy = rule.LabelBy,
            LeaveCycle = rule.StartMonth == 1 && rule.StartDay == 1 ? "Calendar" : "Fiscal",
        };

    private async Task LoadAsync()
    {
        var company = companyContext.RequireCompanyId();
        LeaveRule = await years.GetSettingsAsync(company);
        var stored = await db.Set<FiscalYearSetting>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.CompanyId == company);
        Fiscal = Effective(stored, LeaveRule, company);

        await years.EnsureFutureYearsAsync(company);
        CurrentLeave = await years.GetPeriodAsync(company, DateTime.Today);
        NextLabel = (await years.GetPeriodAsync(company, CurrentLeave.End.AddDays(1))).Label;
        await LoadCarryPreviewAsync(company, CurrentLeave.Label);

        CurrentFiscal = FiscalPeriod(Fiscal, DateTime.Today);
        FiscalYears = Enumerable
            .Range(-1, 4)
            .Select(i => FiscalPeriod(Fiscal, CurrentFiscal.Start.AddYears(i)))
            .ToList();

        Periods = (
            await db.Set<LeavePeriod>()
                .AsNoTracking()
                .Where(p => p.CompanyId == company)
                .OrderByDescending(p => p.StartDate)
                .Take(6)
                .ToListAsync()
        )
            .OrderBy(p => p.StartDate)
            .ToList();

        var fyStart = FiscalYears.Min(x => x.Start);
        var fyEnd = FiscalYears.Max(x => x.End);
        // Show the leave years table only when it adds something: it differs from the fiscal years.
        ShowLeaveYears = Periods
            .Where(p => p.EndDate >= fyStart && p.StartDate <= fyEnd)
            .Any(p =>
                !FiscalYears.Any(fy =>
                    fy.Label == p.Label
                    && fy.Start.Date == p.StartDate.Date
                    && fy.End.Date == p.EndDate.Date
                )
            );
        foreach (var p in Periods)
            if (await years.IsLockedAsync(company, p))
                LockedLabels.Add(p.Label);
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanView)
            return Forbid();
        await LoadAsync();
        return Page();
    }

    private IActionResult Back(string message, bool ok, string? tab = null)
    {
        Message = message;
        IsSuccess = ok;
        return RedirectToPage(new { tab });
    }

    private IActionResult BackToBalances(string message, bool ok) => Back(message, ok, "balances");

    public async Task<IActionResult> OnPostSaveAsync(
        int startMonth,
        int startDay,
        string? labelBy,
        string? leaveCycle,
        DateTime? effectiveFrom,
        string? reason,
        bool applyNow
    )
    {
        if (!CanEdit)
            return Forbid();
        var company = companyContext.RequireCompanyId();

        if (startMonth is < 1 or > 12)
            return Back("Choose a start month.", false);
        if (startDay is < 1 or > 28)
            return Back("The start day must be between 1 and 28.", false);
        if (labelBy is null || !LeaveYearService.LabelModes.Contains(labelBy))
            return Back("Choose how fiscal years are named.", false);
        if (leaveCycle is not ("Calendar" or "Fiscal"))
            return Back(
                "Choose whether leave follows the calendar year or the fiscal year.",
                false
            );
        if (string.IsNullOrWhiteSpace(reason))
            return Back("Enter a reason for the change.", false);

        var rule = await years.GetSettingsAsync(company);
        var storedBefore = await db.Set<FiscalYearSetting>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.CompanyId == company);
        var before = Effective(storedBefore, rule, company);

        // The leave rule the chosen cycle implies.
        var (tM, tD, tL) =
            leaveCycle == "Fiscal"
                ? (startMonth, startDay, Normalise(startMonth, startDay, labelBy))
                : (1, 1, "StartYear");
        var ruleChanges =
            rule.StartMonth != tM
            || rule.StartDay != tD
            || Normalise(rule.StartMonth, rule.StartDay, rule.LabelBy) != tL;

        var effective = effectiveFrom?.Date ?? default;
        if (ruleChanges)
        {
            if (effectiveFrom is null)
                return Back("Choose the date the new leave cycle starts.", false);
            if (effective <= DateTime.Today && !applyNow)
                return Back(
                    "The leave cycle can only change from a future date. To start it today or earlier (for testing), tick the immediate-start box.",
                    false
                );
            if (effective.Month != tM || effective.Day != tD)
                return Back($"The new leave cycle must start on {MonthName(tM)} {tD}.", false);
        }

        var user = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";
        var cycleBefore = before.LeaveCycle;
        try
        {
            await db
                .Database.CreateExecutionStrategy()
                .ExecuteAsync(async () =>
                {
                    db.ChangeTracker.Clear();
                    await using var tx = await db.Database.BeginTransactionAsync();

                    var row = await db.Set<FiscalYearSetting>()
                        .FirstOrDefaultAsync(x => x.CompanyId == company);
                    if (row == null)
                        db.Add(row = new FiscalYearSetting { CompanyId = company });
                    row.StartMonth = startMonth;
                    row.StartDay = startDay;
                    row.LabelBy = labelBy;
                    row.LeaveCycle = leaveCycle;
                    row.UpdatedAt = DateTime.UtcNow;
                    row.UpdatedBy = user;
                    await db.SaveChangesAsync();

                    if (ruleChanges)
                        await years.ChangeRuleAsync(company, tM, tD, tL, effective, user);

                    audit.RecordChanges(
                        "FiscalYearSetting",
                        AuditAction.Update,
                        row.Id,
                        $"Changed the fiscal year. Reason: {reason.Trim()}",
                        "Fiscal Year",
                        new List<AuditChange>
                        {
                            new()
                            {
                                Field = "Fiscal year starts",
                                OldValue = $"{MonthName(before.StartMonth)} {before.StartDay}",
                                NewValue = $"{MonthName(startMonth)} {startDay}",
                            },
                            new()
                            {
                                Field = "Named by",
                                OldValue = before.LabelBy,
                                NewValue = labelBy,
                            },
                            new()
                            {
                                Field = "Leave cycle follows",
                                OldValue = cycleBefore,
                                NewValue = leaveCycle,
                            },
                            new()
                            {
                                Field = "Leave cycle effective from",
                                OldValue = null,
                                NewValue = ruleChanges ? effective.ToString("yyyy-MM-dd") : null,
                            },
                        }
                    );
                    await db.SaveChangesAsync();
                    await tx.CommitAsync();
                });
        }
        catch (InvalidOperationException ex)
        {
            return Back(ex.Message, false);
        }
        catch (DbUpdateException)
        {
            return Back("The fiscal year could not be saved. Try again.", false);
        }
        catch (Exception ex)
        {
            return Back($"Save failed: {ex.GetType().Name}: {ex.Message}", false);
        }

        return Back(
            ruleChanges
                ? $"Fiscal year saved. Leave now follows the {(leaveCycle == "Fiscal" ? "fiscal" : "calendar")} year from {effective:dd MMM yyyy}."
                : "Fiscal year saved. The leave cycle is unchanged.",
            true
        );
    }

    public async Task<IActionResult> OnPostSaveCarryAsync(
        bool enabled,
        int openDays,
        string? defaultChoice
    )
    {
        if (!CanEdit)
            return Forbid();
        if (openDays is < 7 or > 180)
            return Back(
                "The window must open between 7 and 180 days before the leave year ends.",
                false
            );
        if (defaultChoice is not ("Carry" or "Forfeit"))
            return Back("Choose what happens when an employee does not choose.", false);

        var company = companyContext.RequireCompanyId();
        var rule = await years.GetSettingsAsync(company);
        var row = await db.Set<FiscalYearSetting>()
            .FirstOrDefaultAsync(x => x.CompanyId == company);
        var wasEnabled = row?.CarryElectionEnabled ?? false;

        if (row == null)
        {
            // Keep what the page already showed: seed from the effective fiscal year.
            var seed = Effective(null, rule, company);
            db.Add(
                row = new FiscalYearSetting
                {
                    CompanyId = company,
                    StartMonth = seed.StartMonth,
                    StartDay = seed.StartDay,
                    LabelBy = seed.LabelBy,
                    LeaveCycle = seed.LeaveCycle,
                }
            );
        }
        row.CarryElectionEnabled = enabled;
        row.CarryElectionOpenDays = openDays;
        row.CarryDefaultChoice = defaultChoice;
        row.UpdatedAt = DateTime.UtcNow;
        row.UpdatedBy = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";
        await db.SaveChangesAsync();

        audit.RecordChanges(
            "FiscalYearSetting",
            AuditAction.Update,
            row.Id,
            "Changed carry-forward election settings.",
            "Fiscal Year",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Elections on",
                    OldValue = wasEnabled,
                    NewValue = enabled,
                },
                new()
                {
                    Field = "Window (days before year end)",
                    OldValue = null,
                    NewValue = openDays,
                },
                new()
                {
                    Field = "Default when no choice",
                    OldValue = null,
                    NewValue = defaultChoice,
                },
            }
        );
        await db.SaveChangesAsync();
        return BackToBalances("Carry-forward election settings saved.", true);
    }

    public async Task<IActionResult> OnPostRecalculateCarryAsync(int label)
    {
        if (!CanGenerate)
            return Forbid();
        var company = companyContext.RequireCompanyId();
        var updates = await db
            .Database.SqlQuery<int>(
                $"EXEC dbo.usp_RecalculateCarryForward @Year = {label}, @CompanyId = {company}"
            )
            .ToListAsync();
        var updated = updates.Single();
        audit.RecordChanges(
            "LeaveBalance",
            AuditAction.Update,
            0,
            $"Recalculated carry-forward into {label}",
            "Leave Balance",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Recalculated carry-forward",
                    OldValue = null,
                    NewValue = label,
                },
            }
        );
        await db.SaveChangesAsync();
        return BackToBalances(
            updated == 0
                ? $"Carry-forward into {label} was already up to date."
                : $"Carry-forward into {label} recalculated.",
            true
        );
    }

    public async Task<IActionResult> OnPostGenerateAsync(int label)
    {
        if (!CanGenerate)
            return Forbid();
        if (label is < 1900 or > 9999)
            return Back("Enter a valid leave year.", false);
        var company = companyContext.RequireCompanyId();
        try
        {
            var created = await balances.GenerateForCompanyAsync(company, label);
            audit.RecordChanges(
                "LeaveBalance",
                AuditAction.Create,
                0,
                $"Generated {label} leave balances ({created} created)",
                "Leave Balance",
                new List<AuditChange>
                {
                    new()
                    {
                        Field = "Balances created",
                        OldValue = 0,
                        NewValue = created,
                    },
                }
            );
            await db.SaveChangesAsync();
            return BackToBalances(
                created == 0
                    ? $"All {label} balances already exist. Nothing was created."
                    : $"{label} leave balances generated: {created} created. Existing balances were not changed.",
                true
            );
        }
        catch (InvalidOperationException ex)
        {
            return Back(ex.Message, false);
        }
    }

    public int NoChoiceCount => CarryPreview.Count(r => r.Source == "Default");

    private async Task LoadCarryPreviewAsync(long company, int fromLabel)
    {
        var rows = await (
            from b in db.LeaveBalances.AsNoTracking()
            join lt in db.LeaveTypes.AsNoTracking() on b.LeaveTypeID equals lt.LeaveTypeID
            join e in db.Employees.AsNoTracking() on b.EmployeeID equals e.Id
            where
                b.Year == fromLabel
                && e.CompanyId == company
                && e.IsActive
                && e.DeletedAt == null
                && lt.IsActive
                && lt.IsPaid
                && lt.CarryForwardAllowed
            select new
            {
                b.EmployeeID,
                b.LeaveTypeID,
                e.FullName,
                e.EmployeeNo,
                lt.Name,
                lt.MaxCarryForwardDays,
                b.TotalDays,
                b.UsedDays,
            }
        ).ToListAsync();

        var elections = await db.Set<LeaveCarryForwardElection>()
            .AsNoTracking()
            .Where(x => x.CompanyId == company && x.FromYear == fromLabel)
            .ToListAsync();
        var on = Fiscal.CarryElectionEnabled;

        CarryPreview = rows.Select(x =>
            {
                var rem = Math.Max(0m, x.TotalDays - x.UsedDays);
                var el = elections.FirstOrDefault(e =>
                    e.EmployeeId == x.EmployeeID && e.LeaveTypeId == x.LeaveTypeID
                );
                var choice = !on ? "Carry" : el?.Choice ?? Fiscal.CarryDefaultChoice;
                var source =
                    !on ? ""
                    : el != null ? "Elected"
                    : "Default";
                var carry = choice == "Carry" ? Math.Min(rem, x.MaxCarryForwardDays) : 0m;
                return new CarryRow(
                    x.FullName ?? "",
                    x.EmployeeNo ?? "",
                    x.Name,
                    rem,
                    x.MaxCarryForwardDays,
                    choice,
                    source,
                    carry,
                    rem - carry
                );
            })
            .Where(r => r.Remaining > 0)
            .OrderBy(r => r.Employee)
            .ThenBy(r => r.LeaveType)
            .Take(300)
            .ToList();
    }

    public async Task<IActionResult> OnPostEditPeriodAsync(
        int label,
        DateTime? newStart,
        string? reason
    )
    {
        if (!CanEdit)
            return Forbid();
        if (newStart is null)
            return Back("Choose the new start date.", false);
        if (string.IsNullOrWhiteSpace(reason))
            return Back("Enter a reason for the change.", false);
        var company = companyContext.RequireCompanyId();
        try
        {
            await years.EditStartAsync(company, label, newStart.Value);

            var prev = await years.GetPeriodAsync(company, newStart.Value.AddDays(-1));
            await balances.RecalculateEntitlementsAsync(company, prev.Label);

            audit.RecordChanges(
                "LeavePeriod",
                AuditAction.Update,
                0,
                $"Edited leave year {label}. Reason: {reason.Trim()}",
                "Fiscal Year",
                new List<AuditChange>
                {
                    new()
                    {
                        Field = $"Leave year {label} starts",
                        OldValue = null,
                        NewValue = newStart.Value.ToString("yyyy-MM-dd"),
                    },
                }
            );
            await db.SaveChangesAsync();
        }
        catch (InvalidOperationException ex)
        {
            return Back(ex.Message, false);
        }
        return Back($"Leave year {label} now starts on {newStart:dd MMM yyyy}.", true);
    }

    public async Task<IActionResult> OnPostResetFutureAsync(string? reason)
    {
        if (!CanEdit)
            return Forbid();
        if (string.IsNullOrWhiteSpace(reason))
            return Back("Enter a reason for the reset.", false);
        var company = companyContext.RequireCompanyId();
        try
        {
            var removed = await years.ResetFutureAsync(company);
            audit.RecordChanges(
                "LeavePeriod",
                AuditAction.Update,
                0,
                $"Reset future leave years ({removed} replaced). Reason: {reason.Trim()}",
                "Fiscal Year",
                new List<AuditChange>
                {
                    new()
                    {
                        Field = "Future leave years reset",
                        OldValue = removed,
                        NewValue = null,
                    },
                }
            );
            await db.SaveChangesAsync();
        }
        catch (InvalidOperationException ex)
        {
            return Back(ex.Message, false);
        }
        return Back("Future leave years were reset to the saved rule.", true);
    }
}
