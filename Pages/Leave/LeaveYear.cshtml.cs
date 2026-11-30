using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave;

[Authorize]
public class LeaveYearModel(
    HrmsDbContext db,
    ICurrentCompanyContext company,
    LeaveYearService years,
    ILeaveBalanceService balances,
    IHrmsAuditWriter audit,
    INavigationPermissionService navigation
) : PageModel
{
    [BindProperty(SupportsGet = true, Name = "mode")]
    public string? Mode { get; set; }

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public bool CanEdit { get; private set; }
    public bool PanelOpen { get; private set; }
    public LeaveYearSetting Setting { get; private set; } = new();
    public LeaveYearService.Period Current { get; private set; } = null!;
    public List<LeavePeriod> Periods { get; private set; } = new();
    public int NextLabel { get; private set; }
    private string Actor => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";

    private async Task<bool> AccessAsync()
    {
        var a = await navigation.GetModuleAccessAsync(
            User,
            "leave-year-setup",
            HttpContext.RequestAborted
        );
        if (a == null)
            return false;
        CanEdit = a.IsSystemAccount || a.CanEdit;
        return true;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await AccessAsync())
            return Forbid();
        var cid = company.RequireCompanyId();

        if (CanEdit)
            await years.EnsureCurrentAndNextAsync(cid);
        Setting = await years.GetSettingsAsync(cid);
        Current = await years.GetPeriodAsync(cid, DateTime.Today);
        NextLabel = (await years.GetPeriodAsync(cid, Current.End.AddDays(1))).Label;
        Periods = await db.Set<LeavePeriod>()
            .AsNoTracking()
            .Where(p => p.CompanyId == cid)
            .OrderByDescending(p => p.StartDate)
            .Take(8)
            .ToListAsync();

        PanelOpen = CanEdit && string.Equals(Mode, "change", StringComparison.OrdinalIgnoreCase);

        return Page();
    }

    public async Task<IActionResult> OnPostGenerateAsync(int label)
    {
        if (!await AccessAsync() || !CanEdit)
            return Forbid();
        var cid = company.RequireCompanyId();

        var current = await years.GetPeriodAsync(cid, DateTime.Today);
        var next = await years.GetPeriodAsync(cid, current.End.AddDays(1));
        if (label != current.Label && label != next.Label)
            return Back("Choose the current or the next leave year.", false);

        // Carry-forward is worked out when a balance is created, from what is left at that moment.
        if (label == next.Label && DateTime.Today <= current.End)
            return Back(
                $"Leave year {current.Label} ends on {current.End:dd MMM yyyy}. Generate {label} after it ends, "
                    + "so the carried-forward days are final.",
                false
            );

        var created = await balances.GenerateForCompanyAsync(cid, label);

        audit.RecordChanges(
            "LeaveBalances",
            AuditAction.Update,
            label,
            $"Generated leave balances for {label}: {created} created",
            "Leave balances",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Balances created",
                    OldValue = null,
                    NewValue = created,
                },
            }
        );
        await db.SaveChangesAsync();

        return Back(
            $"{created} balance(s) created for leave year {label}. Unused days were carried forward from the previous year "
                + "for leave types that allow it.",
            true
        );
    }

    private IActionResult Back(string msg, bool ok, int? year = null)
    {
        IsSuccess = ok;
        Message = msg;
        return RedirectToPage(new { year });
    }

    public async Task<IActionResult> OnPostChangeAsync(
        int startMonth,
        int startDay,
        string labelBy,
        DateTime firstNewStart,
        string? reason
    )
    {
        if (!await AccessAsync() || !CanEdit)
            return Forbid();
        var cid = company.RequireCompanyId();
        if (string.IsNullOrWhiteSpace(reason))
            return Back("Enter the reason for the change.", false);

        var before = await years.GetSettingsAsync(cid);
        try
        {
            await years.ChangeRuleAsync(cid, startMonth, startDay, labelBy, firstNewStart, Actor);
        }
        catch (InvalidOperationException ex)
        {
            return Back(ex.Message, false);
        }

        audit.RecordChanges(
            "LeaveYearSettings",
            AuditAction.Update,
            before.Id,
            $"Changed the leave year: {reason.Trim()}",
            "Leave year",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Leave year starts",
                    OldValue = $"{before.StartMonth}/{before.StartDay}",
                    NewValue = $"{startMonth}/{startDay}",
                },
                new()
                {
                    Field = "First new leave year",
                    OldValue = null,
                    NewValue = firstNewStart.ToString("yyyy-MM-dd"),
                },
            }
        );
        await db.SaveChangesAsync();

        return Back(
            $"Leave year changed. The new leave year starts on {firstNewStart:dd MMM yyyy}. "
                + "The current year ends the day before: review its leave entitlements.",
            true
        );
    }
}
