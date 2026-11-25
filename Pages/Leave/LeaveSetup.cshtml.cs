using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using DocumentFormat.OpenXml.Math;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave.LeaveSetup;

[Authorize]
public class LeaveSetupModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _currentCompanyContext;
    private readonly IHrmsAuditWriter _audit;
    private readonly INavigationPermissionService? _navigation;

    private const string UnpaidLeaveColor = "#DC2626";
    private const string OtherLeaveColor = "#2563EB";
    private readonly ILeaveBalanceService _balances;

    public const int BalancePageSize = 20;

    public LeaveSetupModel(
        HrmsDbContext context,
        ICurrentCompanyContext currentCompanyContext,
        IHrmsAuditWriter audit,
        ILeaveBalanceService balances,
        INavigationPermissionService? navigation = null
    )
    {
        _context = context;
        _currentCompanyContext = currentCompanyContext;
        _audit = audit;
        _balances = balances;
        _navigation = navigation;
    }

    // ------------------------------------------------------------ sub pages
    // "types" (leave types) or "balances" (employee leave balances). Kept in the URL.
    [BindProperty(SupportsGet = true, Name = "tab")]
    public string? Tab { get; set; }

    public string ActiveTab
    {
        get
        {
            if (string.Equals(Tab, "balances", StringComparison.OrdinalIgnoreCase))
                return "balances";
            if (string.Equals(Tab, "types", StringComparison.OrdinalIgnoreCase))
                return "types";
            return CanViewTypes ? "types" : "balances";
        }
    }

    // ------------------------------------------------------------ access to employee balances
    // The same rules the separate Employee Leave Balances page used: its own module right, or
    // failing that the Leave Setup right.
    private const string EmpLeaveBalAction = "leave.emp_leave_bal";
    private const string LeaveTypesAction = "leave.leave_types";

    public bool CanViewTypes { get; private set; }
    public bool CanCreateTypes { get; private set; }
    public bool CanEditTypes { get; private set; }
    public bool CanViewBalances { get; private set; }
    public bool CanEditBalances { get; private set; }
    public bool CanEditEmployeeBalance { get; private set; }

    [BindProperty(SupportsGet = true, Name = "rules")]
    public int? RulesForId { get; set; }

    public LeaveType? RulesFor { get; private set; }
    public List<LeaveEntitlementRule> Rules { get; private set; } = new();

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext handlerContext,
        PageHandlerExecutionDelegate next
    )
    {
        if (_navigation?.IsDatabaseDriven != true)
        {
            CanViewTypes =
                CanCreateTypes =
                CanEditTypes =
                CanViewBalances =
                CanEditBalances =
                CanEditEmployeeBalance =
                    User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN");
        }
        else
        {
            var ct = HttpContext.RequestAborted;
            var typesAccess = await _navigation.GetModuleAccessAsync(User, "leave-setup", ct);
            var balanceAccess = await _navigation.GetModuleAccessAsync(
                User,
                "employee-leave-balances",
                ct
            );

            bool Has(string action) =>
                typesAccess?.CanDo(action) == true || balanceAccess?.CanDo(action) == true;

            // Subpage access comes from the named actions
            CanViewTypes = Has(LeaveTypesAction);
            CanEditEmployeeBalance = Has(EmpLeaveBalAction);
            CanViewBalances = CanEditBalances = CanEditEmployeeBalance;

            // Types keep their normal rights, but only count if the subpage is accessible
            CanCreateTypes = CanViewTypes && typesAccess?.CanCreate == true;
            CanEditTypes = CanViewTypes && typesAccess?.CanEdit == true;
        }

        await next();
    }

    public List<LeaveType> LeaveTypes { get; set; } = new();
    public Dictionary<int, List<LeaveEntitlementTier>> Tiers { get; set; } = new();
    public string CurrentCompanyName { get; set; } = string.Empty;

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    [BindProperty]
    public LeaveTypeInputModel Input { get; set; } = new();

    // ------------------------------------------------------------ employee balances (filters in the URL)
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
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)BalancePageSize));
    public EmployeeRow? Selected { get; private set; }
    public List<BalanceRow> Balances { get; private set; } = new();
    public Dictionary<int, int> RuleCounts { get; private set; } = new();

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

    private long GetCompanyId()
    {
        return _currentCompanyContext.RequireCompanyId();
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (ActiveTab == "balances" ? !CanViewBalances : !CanViewTypes)
            return Forbid();

        var companyId = GetCompanyId();

        CurrentCompanyName =
            await _context
                .Companies.Where(c => c.Id == companyId)
                .Select(c => c.CompanyName)
                .FirstOrDefaultAsync()
            ?? Loc.T("Current Company");

        if (ActiveTab == "balances")
        {
            await LoadBalancesAsync(companyId);
            return Page();
        }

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

        if (ActiveTab == "balances" && CanViewBalances)
            await LoadBalancesAsync(companyId);

        if (RulesForId.HasValue)
        {
            RulesFor = LeaveTypes.FirstOrDefault(t => t.LeaveTypeID == RulesForId.Value);
            if (RulesFor != null)
                Rules = await _context
                    .LeaveEntitlementRules.AsNoTracking()
                    .Where(r => r.LeaveTypeID == RulesFor.LeaveTypeID)
                    .OrderBy(r => r.MinYearsService)
                    .ThenBy(r => r.Grade)
                    .ToListAsync();
        }
        RuleCounts = await _context
            .LeaveEntitlementRules.AsNoTracking()
            .Where(r => typeIds.Contains(r.LeaveTypeID))
            .GroupBy(r => r.LeaveTypeID)
            .ToDictionaryAsync(g => g.Key, g => g.Count());
        return Page();
    }

    // =========================================================
    // EMPLOYEE BALANCES (sub page)
    // =========================================================

    private IQueryable<Employee> CompanyEmployees(long company) =>
        _context
            .Employees.AsNoTracking()
            .Where(x => x.CompanyId == company && x.DeletedAt == null && x.IsActive);

    private async Task LoadBalancesAsync(long company)
    {
        Departments = await _context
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
                .Skip((PageNumber - 1) * BalancePageSize)
                .Take(BalancePageSize)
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
                // Use the stored procedure for balance retrieval. Keep this page limited to
                // leave types owned by the currently selected company, including inactive
                // types so historical balances remain visible.
                var companyLeaveTypes = await _context
                    .LeaveTypes.AsNoTracking()
                    .Where(t => t.CompanyId == company)
                    .ToDictionaryAsync(t => t.LeaveTypeID);

                var balanceRecords = await _balances.GetBalancesAsync(e.Id, Year);

                Balances = balanceRecords
                    .Where(b =>
                        b.LeaveTypeId.HasValue && companyLeaveTypes.ContainsKey(b.LeaveTypeId.Value)
                    )
                    .Select(b =>
                    {
                        var leaveType = companyLeaveTypes[b.LeaveTypeId!.Value];
                        return new BalanceRow
                        {
                            BalanceID = b.BalanceId,
                            LeaveName = leaveType.Name,
                            IsPaid = leaveType.IsPaid,
                            Total = b.TotalDays,
                            Used = b.UsedDays,
                            Adjusted = b.IsManuallyAdjusted,
                            Remark = b.AdjustmentRemark,
                        };
                    })
                    .OrderBy(b => b.LeaveName)
                    .ToList();
            }
        }
    }

    // Back to the balances sub page, keeping the employee, year and filters.
    private IActionResult BalancesBack(long? employeeId) =>
        RedirectToPage(
            new
            {
                tab = "balances",
                employee = employeeId,
                Year,
                Search,
                DepartmentId,
                PageNumber,
            }
        );

    public async Task<IActionResult> OnPostSaveBalancesAsync(
        long employeeId,
        int year,
        List<BalanceEdit>? items,
        string? remark
    )
    {
        if (!CanEditBalances)
            return Forbid();

        var company = GetCompanyId();
        if (!await CompanyEmployees(company).AnyAsync(x => x.Id == employeeId))
            return NotFound();

        if (year < 2000 || year > 2100)
        {
            IsSuccess = false;
            Message = Loc.T("Enter a valid year.");
            return BalancesBack(employeeId);
        }

        Year = year;

        // Load balances through the stored procedure and independently verify that each
        // submitted leave type belongs to this company and is still active.
        var balanceRecords = await _balances.GetBalancesAsync(employeeId, year);
        var companyLeaveTypes = await _context
            .LeaveTypes.AsNoTracking()
            .Where(t => t.CompanyId == company)
            .ToDictionaryAsync(t => t.LeaveTypeID);

        var submittedItems = (items ?? new()).ToList();
        if (submittedItems.GroupBy(x => x.BalanceID).Any(g => g.Count() > 1))
        {
            IsSuccess = false;
            Message = Loc.T(
                "The submitted form contains duplicate balance rows. Please refresh and try again."
            );
            return BalancesBack(employeeId);
        }

        var changes =
            new List<(int LeaveTypeId, string Name, decimal OldTotal, decimal NewTotal)>();

        foreach (var item in submittedItems)
        {
            var balance = balanceRecords.FirstOrDefault(b => b.BalanceId == item.BalanceID);
            if (
                balance?.LeaveTypeId is not int leaveTypeId
                || !companyLeaveTypes.TryGetValue(leaveTypeId, out var leaveType)
            )
            {
                IsSuccess = false;
                Message = Loc.T("One or more selected balances do not belong to this company.");
                return BalancesBack(employeeId);
            }

            var total = decimal.Round(item.TotalDays, 2);
            var used = balance.UsedDays;

            // Inactive types stay visible but are read-only. Unchanged rows are fine; an actual edit is refused.
            if (!leaveType.IsActive || balance.LeaveTypeIsActive == false)
            {
                if (total != balance.TotalDays)
                {
                    IsSuccess = false;
                    Message = Loc.T(
                        "{0}: inactive leave types cannot be adjusted.",
                        Loc.T(leaveType.Name)
                    );
                    return BalancesBack(employeeId);
                }
                continue;
            }
            if (total < 0 || total > 365)
            {
                IsSuccess = false;
                Message = Loc.T("{0}: total days must be 0 to 365.", Loc.T(leaveType.Name));
                return BalancesBack(employeeId);
            }

            if (leaveType.IsPaid && total < used)
            {
                IsSuccess = false;
                Message = Loc.T(
                    "{0}: total cannot be less than the {1} days already used.",
                    Loc.T(leaveType.Name),
                    used.ToString("0.##")
                );
                return BalancesBack(employeeId);
            }

            if (total != balance.TotalDays)
                changes.Add((leaveTypeId, leaveType.Name, balance.TotalDays, total));
        }

        if (changes.Count == 0)
        {
            IsSuccess = true;
            Message = Loc.T("No changes to save.");
            return BalancesBack(employeeId);
        }

        if (string.IsNullOrWhiteSpace(remark))
        {
            IsSuccess = false;
            Message = Loc.T("Please enter an adjustment remark before saving changes.");
            return BalancesBack(employeeId);
        }

        var adjustedBy =
            User.FindFirstValue(ClaimTypes.Name)
            ?? User.Identity?.Name
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(adjustedBy))
        {
            IsSuccess = false;
            Message = Loc.T("Unable to identify the user making this adjustment.");
            return BalancesBack(employeeId);
        }

        // Validate every submitted row before writing. Execute all procedure calls and
        // audit entries in one transaction so a failed adjustment does not leave a partial save.
        var strategy = _context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();

            foreach (var change in changes)
            {
                var adjustmentDays = change.NewTotal - change.OldTotal;
                await _balances.AdjustBalanceAsync(
                    employeeId,
                    change.LeaveTypeId,
                    year,
                    adjustmentDays,
                    adjustedBy,
                    remark.Trim()
                );

                _audit.RecordChanges(
                    "LeaveBalance",
                    AuditAction.Update,
                    balanceRecords.First(b => b.LeaveTypeId == change.LeaveTypeId).BalanceId,
                    $"Adjusted {year} {change.Name} balance for employee {employeeId}",
                    "Leave Balance",
                    new List<AuditChange>
                    {
                        new()
                        {
                            Field = "Total days",
                            OldValue = change.OldTotal,
                            NewValue = change.NewTotal,
                        },
                        new()
                        {
                            Field = "Adjustment remark",
                            OldValue = balanceRecords
                                .First(b => b.LeaveTypeId == change.LeaveTypeId)
                                .AdjustmentRemark,
                            NewValue = remark.Trim(),
                        },
                    }
                );
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        });

        IsSuccess = true;
        Message = Loc.T("{0} balance(s) updated.", changes.Count);
        return BalancesBack(employeeId);
    }

    // Creates any balance rows this employee is missing for the year (existing rows are untouched).
    public async Task<IActionResult> OnPostCreateMissingAsync(long employeeId, int year)
    {
        if (!CanEditBalances)
            return Forbid();
        var company = GetCompanyId();
        if (!await CompanyEmployees(company).AnyAsync(x => x.Id == employeeId))
            return NotFound();
        Year = year;
        await _balances.EnsureBalancesAsync(employeeId, year);
        IsSuccess = true;
        Message = Loc.T("Missing balances created.");
        return BalancesBack(employeeId);
    }

    // CREATE OR UPDATE
    public async Task<IActionResult> OnPostSaveAsync()
    {
        var isCreate = Input.LeaveTypeID == 0;
        if (isCreate ? !CanCreateTypes : !CanEditTypes)
            return Forbid();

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
                Loc.T("A leave type named '{0}' already exists in this company.", trimmedName)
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
                    Loc.T("A color must be selected for a standard leave.")
                );
            }
            else if (color == UnpaidLeaveColor || color == OtherLeaveColor)
            {
                ModelState.AddModelError(
                    "Input.ColorCode",
                    Loc.T("This color is reserved for Unpaid Leave or Other Leaves.")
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
                        Loc.T(
                            "This color is already being used by another standard leave type in this company."
                        )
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
                    Loc.T("Enter the fixed number of days (1 to 31) used to prorate this leave.")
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
                Loc.T("Tier years must be 0 to 60 and days 0 to 365.")
            );
        if (tierInputs.GroupBy(t => t.MinYearsOfService).Any(g => g.Count() > 1))
            ModelState.AddModelError(
                "Input.Tiers",
                Loc.T("Each years-of-service value can only appear once.")
            );
        var validCategories = new[]
        {
            LeaveCategory.Earned,
            LeaveCategory.Statutory,
            LeaveCategory.Company,
            LeaveCategory.Unpaid,
        };

        var validAccrualMethods = new[]
        {
            LeaveAccrualMethod.None,
            LeaveAccrualMethod.Monthly,
            LeaveAccrualMethod.Annually,
            LeaveAccrualMethod.Upfront,
        };

        var validEntitlementBases = new[]
        {
            LeaveEntitlementBasis.Annual,
            LeaveEntitlementBasis.PerOccurrence,
            LeaveEntitlementBasis.OncePerEmployment,
        };

        if (!validCategories.Contains(Input.Category))
            ModelState.AddModelError("Input.Category", Loc.T("Select a valid leave category."));

        if (!validAccrualMethods.Contains(Input.AccrualMethod))
            ModelState.AddModelError(
                "Input.AccrualMethod",
                Loc.T("Select a valid accrual method.")
            );

        if (!validEntitlementBases.Contains(Input.EntitlementBasis))
            ModelState.AddModelError(
                "Input.EntitlementBasis",
                Loc.T("Select a valid entitlement basis.")
            );
        if (!ModelState.IsValid)
        {
            IsSuccess = false;
            Message = Loc.T("Please check your inputs and try again.");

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
                Category = Input.Category,
                AccrualMethod = Input.AccrualMethod,
                EntitlementBasis = Input.EntitlementBasis,
                ProRateFirstYear = Input.ProRateFirstYear,
                ProRateRounding = Input.ProRateRounding,
                RequiresAttachment = Input.RequiresAttachment,
                MinNoticeDays = Input.MinNoticeDays,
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

            Message = Loc.T("Leave type created successfully.");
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
            existing.IsActive = Input.IsActive;
            existing.IsStandardLeave = Input.IsStandardLeave;
            existing.ColorCode = Input.IsStandardLeave
                ? Input.ColorCode?.Trim().ToUpperInvariant()
                : null;
            existing.ProrationBasis = Input.ProrationBasis;
            existing.ProrationFixedDays = Input.ProrationFixedDays;

            // Leave type classification
            existing.Category = Input.Category;
            existing.AccrualMethod = Input.AccrualMethod;
            existing.EntitlementBasis = Input.EntitlementBasis;
            existing.ProRateFirstYear = Input.ProRateFirstYear;
            existing.ProRateRounding = Input.ProRateRounding;
            existing.RequiresAttachment = Input.RequiresAttachment;
            existing.MinNoticeDays = Input.MinNoticeDays;

            await ReplaceTiersAsync(existing.LeaveTypeID, tierInputs);

            _audit.RecordChanges(
                "LeaveType",
                AuditAction.Update,
                existing.LeaveTypeID,
                $"Updated leave type '{existing.Name}'",
                "Leave Type",
                LeaveTypeChanges(before, existing)
            );

            Message = Loc.T("Leave type updated successfully.");
        }

        await _context.SaveChangesAsync();

        IsSuccess = true;
        return RedirectToPage();
    }

    // DEACTIVATE & REACTIVATE
    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!CanEditTypes)
            return Forbid();

        var companyId = GetCompanyId();

        // Only find leave types belonging to the current company.
        var leaveType = await _context.LeaveTypes.FirstOrDefaultAsync(x =>
            x.LeaveTypeID == id && x.CompanyId == companyId
        );

        if (leaveType == null)
        {
            IsSuccess = false;
            Message = Loc.T("Leave type not found.");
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
            ? Loc.T("Leave type '{0}' has been reactivated.", Loc.T(leaveType.Name))
            : Loc.T("Leave type '{0}' has been deactivated.", Loc.T(leaveType.Name));

        return RedirectToPage();
    }

    // RULE HANDLER
    public async Task<IActionResult> OnPostSaveRuleAsync(
        int leaveTypeId,
        int ruleId,
        decimal minYears,
        decimal? maxYears,
        string? grade,
        string? employmentType,
        decimal days,
        string? notes,
        bool isActive
    )
    {
        if (!CanEditTypes)
            return Forbid();
        var companyId = GetCompanyId();
        var type = await _context
            .LeaveTypes.AsNoTracking()
            .FirstOrDefaultAsync(t => t.LeaveTypeID == leaveTypeId && t.CompanyId == companyId);
        if (type == null)
            return NotFound();

        string? error = null;
        if (minYears < 0 || minYears > 60)
            error = Loc.T("From (years) must be 0 to 60.");
        else if (maxYears.HasValue && maxYears.Value <= minYears)
            error = Loc.T("Up to must be higher than From.");
        else if (days < 0 || days > 365)
            error = Loc.T("Entitlement must be 0 to 365 days.");

        if (error != null)
        {
            IsSuccess = false;
            Message = error;
            return RedirectToPage(new { tab = "types", rules = leaveTypeId });
        }

        LeaveEntitlementRule? rule = null;
        string? oldText = null;

        if (ruleId > 0)
        {
            rule = await _context.LeaveEntitlementRules.FirstOrDefaultAsync(r =>
                r.Id == ruleId && r.LeaveTypeID == leaveTypeId
            );
            if (rule == null)
                return NotFound();
            oldText = DescribeRule(rule);
        }
        else
        {
            rule = new LeaveEntitlementRule { LeaveTypeID = leaveTypeId };
            _context.LeaveEntitlementRules.Add(rule);
        }

        rule.MinYearsService = minYears;
        rule.MaxYearsService = maxYears;
        rule.Grade = string.IsNullOrWhiteSpace(grade) ? null : grade.Trim();
        rule.EmploymentType = string.IsNullOrWhiteSpace(employmentType)
            ? null
            : employmentType.Trim();
        rule.Days = days;
        rule.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        rule.IsActive = isActive;

        _audit.RecordChanges(
            "LeaveType",
            AuditAction.Update,
            leaveTypeId,
            $"{(ruleId > 0 ? "Changed" : "Added")} entitlement rule for '{type.Name}'",
            "Leave Type",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Entitlement rule",
                    OldValue = oldText,
                    NewValue = DescribeRule(rule),
                },
            }
        );

        await _context.SaveChangesAsync();
        IsSuccess = true;
        Message = Loc.T("Rule saved. It applies to balances generated from now on.");
        return RedirectToPage(new { tab = "types", rules = leaveTypeId });
    }

    public async Task<IActionResult> OnPostDeleteRuleAsync(int leaveTypeId, int ruleId)
    {
        if (!CanEditTypes)
            return Forbid();
        var companyId = GetCompanyId();
        var rule = await _context.LeaveEntitlementRules.FirstOrDefaultAsync(r =>
            r.Id == ruleId
            && r.LeaveTypeID == leaveTypeId
            && _context.LeaveTypes.Any(t =>
                t.LeaveTypeID == leaveTypeId && t.CompanyId == companyId
            )
        );
        if (rule == null)
            return NotFound();

        _audit.RecordChanges(
            "LeaveType",
            AuditAction.Update,
            leaveTypeId,
            "Removed an entitlement rule",
            "Leave Type",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Entitlement rule",
                    OldValue = DescribeRule(rule),
                    NewValue = null,
                },
            }
        );

        _context.LeaveEntitlementRules.Remove(rule);
        await _context.SaveChangesAsync();
        IsSuccess = true;
        Message = Loc.T("Rule removed.");
        return RedirectToPage(new { tab = "types", rules = leaveTypeId });
    }

    private static string DescribeRule(LeaveEntitlementRule r) =>
        $"{r.MinYearsService:0.##}-{(r.MaxYearsService?.ToString("0.##") ?? "∞")} yrs, "
        + $"grade {(r.Grade ?? "any")}, contract {(r.EmploymentType ?? "any")} = {r.Days:0.##} days"
        + (r.IsActive ? "" : " (off)");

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
            // Leave type classification
            Category = x.Category,
            AccrualMethod = x.AccrualMethod,
            EntitlementBasis = x.EntitlementBasis,
            ProRateFirstYear = x.ProRateFirstYear,
            ProRateRounding = x.ProRateRounding,
            RequiresAttachment = x.RequiresAttachment,
            MinNoticeDays = x.MinNoticeDays,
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
        Add("Leave category", before?.Category, after.Category);
        Add("Accrual method", before?.AccrualMethod, after.AccrualMethod);
        Add("Entitlement basis", before?.EntitlementBasis, after.EntitlementBasis);

        Add("Pro-rate first year", before?.ProRateFirstYear, after.ProRateFirstYear);
        Add("First-year rounding", before?.ProRateRounding, after.ProRateRounding);
        Add("Needs supporting document", before?.RequiresAttachment, after.RequiresAttachment);
        Add("Minimum notice (days)", before?.MinNoticeDays, after.MinNoticeDays);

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
        if (!CanEditBalances)
            return Forbid();

        if (year < 2000 || year > 2100)
        {
            IsSuccess = false;
            Message = Loc.T("Enter a valid year.");
            return BalancesBack(null);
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

        Year = year;
        IsSuccess = true;
        Message =
            created == 0
                ? Loc.T("All {0} balances already exist. Nothing was created.", year)
                : Loc.T(
                    "{0} leave balances generated: {1} created. Existing balances were not changed.",
                    year,
                    created
                );
        return BalancesBack(null);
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

        [Required, MaxLength(30)]
        public string Category { get; set; } = LeaveCategory.Company;

        [Required, MaxLength(30)]
        public string AccrualMethod { get; set; } = LeaveAccrualMethod.None;

        [Required, MaxLength(30)]
        public string EntitlementBasis { get; set; } = LeaveEntitlementBasis.Annual;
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
        public bool ProRateFirstYear { get; set; }
        public string ProRateRounding { get; set; } = "NearestHalf";
        public bool RequiresAttachment { get; set; }

        [Range(0, 365)]
        public int MinNoticeDays { get; set; }

        public class TierInput
        {
            public int MinYearsOfService { get; set; }
            public decimal Days { get; set; }
        }
    }
}
