using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HrmsLogin.Pages.Leave;

/// <summary>
/// Public holidays, moved here from Company Calendar > Holiday Settings.
/// The rights still come from the "company-calendar" module (Access Right Setup > Holiday Calendar).
/// Put this file in Pages/Leave/ next to ShiftSetup.cshtml.cs and make that class "partial".
/// </summary>
public partial class ShiftSetupModel
{
    // =========================================================
    // TAB
    // =========================================================

    [Microsoft.AspNetCore.Mvc.BindProperty(SupportsGet = true, Name = "tab")]
    public string? Tab { get; set; }

    public bool IsHolidayTab =>
        CanViewHolidays && string.Equals(Tab, "holidays", StringComparison.OrdinalIgnoreCase);

    // =========================================================
    // ACCESS RIGHTS (same rules the Company Calendar page used)
    // =========================================================

    public bool CanViewHolidays { get; private set; }
    public bool CanCreateHolidays { get; private set; }
    public bool CanEditHolidays { get; private set; }
    public bool CanDeleteHolidays { get; private set; }

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext handlerContext,
        PageHandlerExecutionDelegate next
    )
    {
        // Resolved here so the existing constructor does not have to change.
        var navigation = HttpContext.RequestServices.GetService<INavigationPermissionService>();

        if (navigation?.IsDatabaseDriven != true)
        {
            CanViewHolidays = true;
            CanCreateHolidays =
                CanEditHolidays =
                CanDeleteHolidays =
                    User.Identity?.IsAuthenticated == true
                    && (User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN"));
        }
        else
        {
            var access = await navigation.GetModuleAccessAsync(
                User,
                "company-calendar",
                HttpContext.RequestAborted
            );
            CanViewHolidays = access != null;
            CanCreateHolidays = access != null && (access.IsSystemAccount || access.CanCreate);
            CanEditHolidays = access != null && (access.IsSystemAccount || access.CanEdit);
            CanDeleteHolidays = access != null && (access.IsSystemAccount || access.CanDelete);
        }

        await next();
    }

    // =========================================================
    // DATA
    // =========================================================

    public List<PublicHoliday> Holidays { get; private set; } = new();

    [Microsoft.AspNetCore.Mvc.BindProperty]
    public HolidayInputModel HolidayInput { get; set; } = new();

    public class HolidayInputModel
    {
        public string Name { get; set; } = string.Empty;
        public DateTime Date { get; set; } = DateTime.Today;
        public bool IsRecurringYearly { get; set; }
        public long? BranchId { get; set; }
    }

    private async Task LoadHolidaysAsync()
    {
        var companyId = GetCompanyId();
        Holidays = await _context
            .PublicHolidays.AsNoTracking()
            .Include(h => h.Branch)
            .Where(h => h.CompanyId == companyId)
            .OrderBy(h => h.Date)
            .ToListAsync();
    }

    private IActionResult HolidayBack(string message, bool success)
    {
        Message = message;
        IsSuccess = success;
        return RedirectToPage(new { tab = "holidays" });
    }

    private async Task<bool> IsValidBranchAsync(long companyId, long? branchId) =>
        branchId.HasValue
        && await _context
            .BranchSites.AsNoTracking()
            .AnyAsync(b =>
                b.Id == branchId.Value
                && b.CompanyId == companyId
                && b.IsActive
                && b.DeletedAt == null
            );

    // =========================================================
    // ADD
    // =========================================================

    public async Task<IActionResult> OnPostAddHolidayAsync()
    {
        if (!CanCreateHolidays)
            return Forbid();

        var companyId = GetCompanyId();
        var name = HolidayInput.Name?.Trim() ?? string.Empty;

        if (name.Length == 0)
            return HolidayBack(Loc.T("Enter the holiday name."), false);

        if (!await IsValidBranchAsync(companyId, HolidayInput.BranchId))
            return HolidayBack(
                Loc.T("Please select an active branch belonging to your company."),
                false
            );

        var holiday = new PublicHoliday
        {
            CompanyId = companyId,
            BranchId = HolidayInput.BranchId,
            Name = name,
            Date = HolidayInput.Date,
            IsRecurringYearly = HolidayInput.IsRecurringYearly,
            ApplicableState = "ALL",
        };

        _context.PublicHolidays.Add(holiday);

        _audit.RecordChanges(
            "PublicHoliday",
            AuditAction.Create,
            0,
            $"Added holiday '{holiday.Name}' on {holiday.Date:yyyy-MM-dd} for branch {holiday.BranchId}",
            "Holiday",
            HolidayChanges(null, holiday)
        );

        await _context.SaveChangesAsync();

        return HolidayBack(Loc.T("Holiday '{0}' added successfully!", holiday.Name), true);
    }

    // =========================================================
    // EDIT
    // =========================================================

    public async Task<IActionResult> OnPostEditHolidayAsync(Guid id)
    {
        if (!CanEditHolidays)
            return Forbid();

        var companyId = GetCompanyId();

        var holiday = await _context.PublicHolidays.FirstOrDefaultAsync(h =>
            h.Id == id && h.CompanyId == companyId
        );

        if (holiday == null)
            return HolidayBack(Loc.T("Holiday not found."), false);

        var name = HolidayInput.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
            return HolidayBack(Loc.T("Enter the holiday name."), false);

        if (!await IsValidBranchAsync(companyId, HolidayInput.BranchId))
            return HolidayBack(
                Loc.T("Please select an active branch belonging to your company."),
                false
            );

        var before = new PublicHoliday
        {
            CompanyId = holiday.CompanyId,
            BranchId = holiday.BranchId,
            Name = holiday.Name,
            Date = holiday.Date,
            ApplicableState = holiday.ApplicableState,
            IsRecurringYearly = holiday.IsRecurringYearly,
        };

        holiday.Name = name;
        holiday.Date = HolidayInput.Date;
        holiday.BranchId = HolidayInput.BranchId;
        holiday.IsRecurringYearly = HolidayInput.IsRecurringYearly;

        _audit.RecordChanges(
            "PublicHoliday",
            AuditAction.Update,
            0,
            $"Updated holiday '{holiday.Name}'",
            "Holiday",
            HolidayChanges(before, holiday)
        );

        await _context.SaveChangesAsync();

        return HolidayBack(Loc.T("Holiday '{0}' updated successfully!", holiday.Name), true);
    }

    // =========================================================
    // DELETE
    // =========================================================

    public async Task<IActionResult> OnPostDeleteHolidayAsync(Guid id)
    {
        if (!CanDeleteHolidays)
            return Forbid();

        var companyId = GetCompanyId();

        var holiday = await _context.PublicHolidays.FirstOrDefaultAsync(h =>
            h.Id == id && h.CompanyId == companyId
        );

        if (holiday == null)
            return HolidayBack(Loc.T("Holiday not found."), false);

        _context.PublicHolidays.Remove(holiday);

        _audit.RecordChanges(
            "PublicHoliday",
            AuditAction.Delete,
            0,
            $"Deleted holiday '{holiday.Name}' ({holiday.Date:yyyy-MM-dd})",
            "Holiday",
            HolidayChanges(holiday, null)
        );

        await _context.SaveChangesAsync();

        return HolidayBack(Loc.T("Holiday deleted successfully."), true);
    }

    // =========================================================
    // AUDIT HELPER
    // =========================================================

    private static List<AuditChange> HolidayChanges(PublicHoliday? before, PublicHoliday? after)
    {
        var changes = new List<AuditChange>();

        void Add(string field, object? oldValue, object? newValue)
        {
            if (before != null && after != null && Equals(oldValue, newValue))
                return;

            changes.Add(
                new AuditChange
                {
                    Field = field,
                    OldValue = oldValue,
                    NewValue = newValue,
                }
            );
        }

        Add("Name", before?.Name, after?.Name);
        Add("Date", before?.Date.ToString("yyyy-MM-dd"), after?.Date.ToString("yyyy-MM-dd"));
        Add("Branch ID", before?.BranchId, after?.BranchId);
        Add("Recurring yearly", before?.IsRecurringYearly, after?.IsRecurringYearly);

        return changes;
    }
}