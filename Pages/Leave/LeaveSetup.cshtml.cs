using System.ComponentModel.DataAnnotations;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave.LeaveSetup;

public class LeaveSetupModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _currentCompanyContext;
    private readonly IHrmsAuditWriter _audit;

    private const string UnpaidLeaveColor = "#DC2626";
    private const string OtherLeaveColor = "#2563EB";
    private readonly ILeaveBalanceService _balances;

    public LeaveSetupModel(
        HrmsDbContext context,
        ICurrentCompanyContext currentCompanyContext,
        IHrmsAuditWriter audit,
        ILeaveBalanceService balances
    )
    {
        _context = context;
        _currentCompanyContext = currentCompanyContext;
        _audit = audit;
        _balances = balances;
    }
    public string ActiveTab { get; private set; } = "calendar";

    public List<LeaveType> LeaveTypes { get; set; } = new();
    public Dictionary<int, List<LeaveEntitlementTier>> Tiers { get; set; } = new();
    public string CurrentCompanyName { get; set; } = string.Empty;

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    [BindProperty]
    public LeaveTypeInputModel Input { get; set; } = new();

    private long GetCompanyId()
    {
        return _currentCompanyContext.RequireCompanyId();
    }

    public bool IsLeaveSetup =>
        string.Equals(ActiveTab, "calendar", StringComparison.OrdinalIgnoreCase);

    public async Task OnGetAsync()
    {   ActiveTab = string.Equals(tab, "settings", StringComparison.OrdinalIgnoreCase)
            ? "settings"
            : "calendar";

        var companyId = GetCompanyId();

        CurrentCompanyName =
            await _context
                .Companies.Where(c => c.Id == companyId)
                .Select(c => c.CompanyName)
                .FirstOrDefaultAsync()
            ?? "Current Company";

        LeaveTypes = await _context
            .LeaveTypes.Where(x => x.CompanyId == companyId)
            .OrderByDescending(x => x.IsActive)
            .ThenBy(x => x.Name)
            .ToListAsync();
        var typeIds = LeaveTypes.Select(x => x.LeaveTypeID).ToList();
        Tiers = (
            await _context
                .LeaveEntitlementTiers.AsNoTracking()
                .Where(t => typeIds.Contains(t.LeaveTypeID))
                .ToListAsync()
        )
            .GroupBy(t => t.LeaveTypeID)
            .ToDictionary(g => g.Key, g => g.ToList());
    }

    // CREATE OR UPDATE
    public async Task<IActionResult> OnPostSaveAsync()
    {
        var companyId = GetCompanyId();
        var trimmedName = Input.Name?.Trim() ?? string.Empty;

        // Check duplicate names within the current company only.
        bool nameExists = await _context.LeaveTypes.AnyAsync(x =>
            x.CompanyId == companyId
            && x.LeaveTypeID != Input.LeaveTypeID
            && x.Name.ToLower() == trimmedName.ToLower()
        );

        if (nameExists)
        {
            ModelState.AddModelError(
                "Input.Name",
                $"A leave type named '{trimmedName}' already exists in this company."
            );
        }

        // COLOR VALIDATION
        if (Input.IsStandardLeave)
        {
            var color = Input.ColorCode?.Trim().ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(color))
            {
                ModelState.AddModelError(
                    "Input.ColorCode",
                    "A color must be selected for a standard leave."
                );
            }
            else if (color == UnpaidLeaveColor || color == OtherLeaveColor)
            {
                ModelState.AddModelError(
                    "Input.ColorCode",
                    "This color is reserved for Unpaid Leave or Other Leaves."
                );
            }
            else
            {
                // Check color uniqueness within the current company.
                bool colorExists = await _context.LeaveTypes.AnyAsync(x =>
                    x.CompanyId == companyId
                    && x.LeaveTypeID != Input.LeaveTypeID
                    && x.IsStandardLeave
                    && x.ColorCode != null
                    && x.ColorCode.ToUpper() == color
                );

                if (colorExists)
                {
                    ModelState.AddModelError(
                        "Input.ColorCode",
                        "This color is already being used by another standard leave type in this company."
                    );
                }
            }
        }

        // SALARY PRORATION VALIDATION (only meaningful for unpaid leave)
        Input.ProrationBasis = LeaveProrationBasis.Normalize(Input.ProrationBasis);
        if (Input.IsPaid)
        {
            Input.ProrationBasis = LeaveProrationBasis.PayrollDefault;
            Input.ProrationFixedDays = null;
        }
        else if (Input.ProrationBasis == LeaveProrationBasis.FixedDays)
        {
            if (Input.ProrationFixedDays is null or < 1 or > 31)
            {
                ModelState.AddModelError(
                    "Input.ProrationFixedDays",
                    "Enter the fixed number of days (1 to 31) used to prorate this leave."
                );
            }
        }
        else
        {
            Input.ProrationFixedDays = null;
        }
        var tierInputs = (Input.Tiers ?? new()).ToList();
        if (tierInputs.Any(t => t.MinYearsOfService is < 0 or > 60 || t.Days is < 0 or > 365))
            ModelState.AddModelError(
                "Input.Tiers",
                "Tier years must be 0 to 60 and days 0 to 365."
            );
        if (tierInputs.GroupBy(t => t.MinYearsOfService).Any(g => g.Count() > 1))
            ModelState.AddModelError(
                "Input.Tiers",
                "Each years-of-service value can only appear once."
            );
        if (!ModelState.IsValid)
        {
            IsSuccess = false;
            Message = "Please check your inputs and try again.";

            await OnGetAsync();
            return Page();
        }

        if (Input.LeaveTypeID == 0)
        {
            // CREATE: assign the active company on the server.
            var newLeave = new LeaveType
            {
                CompanyId = companyId,
                Name = trimmedName,
                Description = Input.Description,
                DefaultDays = Input.DefaultDays,
                IsPaid = Input.IsPaid,
                CarryForwardAllowed = Input.CarryForwardAllowed,
                MaxCarryForwardDays = Input.CarryForwardAllowed ? Input.MaxCarryForwardDays : 0,
                IsActive = Input.IsActive,
                IsStandardLeave = Input.IsStandardLeave,
                ColorCode = Input.IsStandardLeave
                    ? Input.ColorCode?.Trim().ToUpperInvariant()
                    : null,
                ProrationBasis = Input.ProrationBasis,
                ProrationFixedDays = Input.ProrationFixedDays,
            };

            _context.LeaveTypes.Add(newLeave);

            // Save first so the generated LeaveTypeID can be recorded in the audit trail.
            await _context.SaveChangesAsync();
            await ReplaceTiersAsync(newLeave.LeaveTypeID, tierInputs);

            _audit.RecordChanges(
                "LeaveType",
                AuditAction.Create,
                newLeave.LeaveTypeID,
                $"Created leave type '{newLeave.Name}'",
                "Leave Type",
                LeaveTypeChanges(null, newLeave)
            );

            Message = "Leave type created successfully.";
        }
        else
        {
            // UPDATE: do not allow editing another company's leave type.
            var existing = await _context.LeaveTypes.FirstOrDefaultAsync(x =>
                x.LeaveTypeID == Input.LeaveTypeID && x.CompanyId == companyId
            );

            if (existing == null)
            {
                return NotFound();
            }

            var before = SnapshotOf(existing);

            existing.Name = trimmedName;
            existing.Description = Input.Description;
            existing.DefaultDays = Input.DefaultDays;
            existing.IsPaid = Input.IsPaid;
            existing.CarryForwardAllowed = Input.CarryForwardAllowed;
            existing.MaxCarryForwardDays = Input.CarryForwardAllowed
                ? Input.MaxCarryForwardDays
                : 0;
            existing.IsActive = true;
            existing.IsStandardLeave = Input.IsStandardLeave;
            existing.ColorCode = Input.IsStandardLeave
                ? Input.ColorCode?.Trim().ToUpperInvariant()
                : null;
            existing.ProrationBasis = Input.ProrationBasis;
            existing.ProrationFixedDays = Input.ProrationFixedDays;
            await ReplaceTiersAsync(existing.LeaveTypeID, tierInputs);

            _audit.RecordChanges(
                "LeaveType",
                AuditAction.Update,
                existing.LeaveTypeID,
                $"Updated leave type '{existing.Name}'",
                "Leave Type",
                LeaveTypeChanges(before, existing)
            );

            Message = "Leave type updated successfully.";
        }

        await _context.SaveChangesAsync();

        IsSuccess = true;
        return RedirectToPage();
    }

    // DEACTIVATE & REACTIVATE

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var companyId = GetCompanyId();

        // Only find leave types belonging to the current company.
        var leaveType = await _context.LeaveTypes.FirstOrDefaultAsync(x =>
            x.LeaveTypeID == id && x.CompanyId == companyId
        );

        if (leaveType == null)
        {
            IsSuccess = false;
            Message = "Leave type not found.";
            return RedirectToPage();
        }

        var wasActive = leaveType.IsActive;
        leaveType.IsActive = !wasActive;

        _audit.RecordChanges(
            "LeaveType",
            AuditAction.Update,
            leaveType.LeaveTypeID,
            $"{(leaveType.IsActive ? "Reactivated" : "Deactivated")} leave type '{leaveType.Name}'",
            "Leave Type",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Active",
                    OldValue = wasActive,
                    NewValue = leaveType.IsActive,
                },
            }
        );

        await _context.SaveChangesAsync();

        IsSuccess = true;
        Message = leaveType.IsActive
            ? $"Leave type '{leaveType.Name}' has been reactivated."
            : $"Leave type '{leaveType.Name}' has been deactivated.";

        return RedirectToPage();
    }

    // =========================================================
    // AUDIT HELPERS
    // =========================================================

    private static LeaveType SnapshotOf(LeaveType x) =>
        new()
        {
            LeaveTypeID = x.LeaveTypeID,
            CompanyId = x.CompanyId,
            Name = x.Name,
            Description = x.Description,
            DefaultDays = x.DefaultDays,
            IsPaid = x.IsPaid,
            CarryForwardAllowed = x.CarryForwardAllowed,
            MaxCarryForwardDays = x.MaxCarryForwardDays,
            IsActive = x.IsActive,
            IsStandardLeave = x.IsStandardLeave,
            ColorCode = x.ColorCode,
            ProrationBasis = x.ProrationBasis,
            ProrationFixedDays = x.ProrationFixedDays,
        };

    // before == null lists every value (create); otherwise only fields that changed.
    private static List<AuditChange> LeaveTypeChanges(LeaveType? before, LeaveType after)
    {
        var changes = new List<AuditChange>();

        void Add(string field, object? oldValue, object? newValue)
        {
            if (before != null && Equals(oldValue, newValue))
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

        Add("Name", before?.Name, after.Name);
        Add("Description", before?.Description, after.Description);
        Add("Default entitlement (days)", before?.DefaultDays, after.DefaultDays);
        Add("Paid", before?.IsPaid, after.IsPaid);
        Add("Carry forward allowed", before?.CarryForwardAllowed, after.CarryForwardAllowed);
        Add("Max carry forward (days)", before?.MaxCarryForwardDays, after.MaxCarryForwardDays);
        Add("Active", before?.IsActive, after.IsActive);
        Add("Standard leave", before?.IsStandardLeave, after.IsStandardLeave);
        Add("Colour", before?.ColorCode, after.ColorCode);
        Add(
            "Salary proration basis",
            before == null ? null : LeaveProrationBasis.Label(before.ProrationBasis),
            LeaveProrationBasis.Label(after.ProrationBasis)
        );
        Add("Salary proration fixed days", before?.ProrationFixedDays, after.ProrationFixedDays);

        return changes;
    }

    private async Task ReplaceTiersAsync(
        int leaveTypeId,
        List<LeaveTypeInputModel.TierInput> inputs
    )
    {
        var old = await _context
            .LeaveEntitlementTiers.Where(t => t.LeaveTypeID == leaveTypeId)
            .ToListAsync();
        string Text(IEnumerable<(int y, decimal d)> x) =>
            x.Any()
                ? string.Join("; ", x.OrderBy(a => a.y).Select(a => $"{a.y}+ yrs = {a.d:0.##}"))
                : "none";

        var before = Text(old.Select(t => (t.MinYearsOfService, t.Days)));
        var after = Text(inputs.Select(t => (t.MinYearsOfService, t.Days)));

        _context.LeaveEntitlementTiers.RemoveRange(old);
        foreach (var t in inputs)
            _context.LeaveEntitlementTiers.Add(
                new LeaveEntitlementTier
                {
                    LeaveTypeID = leaveTypeId,
                    MinYearsOfService = t.MinYearsOfService,
                    Days = t.Days,
                }
            );

        if (before != after)
            _audit.RecordChanges(
                "LeaveType",
                AuditAction.Update,
                leaveTypeId,
                "Changed leave entitlement tiers",
                "Leave Type",
                new List<AuditChange>
                {
                    new()
                    {
                        Field = "Entitlement by years of service",
                        OldValue = before,
                        NewValue = after,
                    },
                }
            );
    }

    // HR's yearly "Generate balances" button
    public async Task<IActionResult> OnPostGenerateAsync(int year)
    {
        if (year < 2000 || year > 2100)
        {
            IsSuccess = false;
            Message = "Enter a valid year.";
            return RedirectToPage();
        }

        var created = await _balances.GenerateForCompanyAsync(GetCompanyId(), year);
        _audit.RecordChanges(
            "LeaveBalance",
            AuditAction.Create,
            0,
            $"Generated {year} leave balances ({created} created)",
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
        await _context.SaveChangesAsync();

        IsSuccess = true;
        Message =
            created == 0
                ? $"All {year} balances already exist. Nothing was created."
                : $"{year} leave balances generated: {created} created. Existing balances were not changed.";
        return RedirectToPage();
    }

    public class LeaveTypeInputModel
    {
        public int LeaveTypeID { get; set; }

        [Required(ErrorMessage = "Leave Name is required")]
        public string Name { get; set; } = string.Empty;

        public string? Description { get; set; }

        [Required]
        [Range(0, 365, ErrorMessage = "Days must be between 0 and 365")]
        public int DefaultDays { get; set; }

        public bool IsPaid { get; set; } = true;

        public bool CarryForwardAllowed { get; set; }

        public int MaxCarryForwardDays { get; set; }

        public bool IsActive { get; set; } = true;

        public bool IsStandardLeave { get; set; }

        [MaxLength(7)]
        public string? ColorCode { get; set; } = "#7C3AED";

        // How salary is prorated when this leave is unpaid: PayrollDefault, WorkingDays, FixedDays, CalendarDays.
        public string ProrationBasis { get; set; } = LeaveProrationBasis.PayrollDefault;

        public int? ProrationFixedDays { get; set; }
        public List<TierInput> Tiers { get; set; } = new();

        public class TierInput
        {
            public int MinYearsOfService { get; set; }
            public decimal Days { get; set; }
        }
    }
}
