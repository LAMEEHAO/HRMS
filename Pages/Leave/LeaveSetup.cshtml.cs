    using System.ComponentModel.DataAnnotations;
    using System.Security.Claims;
    using HrmsLogin.Data;
    using HrmsLogin.Models;
    using HrmsLogin.Services;
    using HrmsLogin.Services.Localization;
    using Microsoft.AspNetCore.Authorization;
    using Microsoft.AspNetCore.Mvc;
    using Microsoft.AspNetCore.Mvc.Filters;
    using Microsoft.AspNetCore.Mvc.RazorPages;
    using Microsoft.AspNetCore.Mvc.Rendering;
    using Microsoft.EntityFrameworkCore;

    namespace HrmsLogin.Pages.Leave.LeaveSetup;

    [Authorize]
    public class LeaveSetupModel : PageModel
    {
        // =========================================================
        // 1. DEPENDENCIES AND CONSTANTS
        // =========================================================

        private readonly HrmsDbContext _context;
        private readonly ICurrentCompanyContext _currentCompanyContext;
        private readonly IHrmsAuditWriter _audit;
        private readonly ILeaveBalanceService _balances;
        private readonly INavigationPermissionService? _navigation;

        private const string UnpaidLeaveColor = "#DC2626";
        private const string OtherLeaveColor = "#2563EB";

        private const string EmpLeaveBalAction = "leave.emp_leave_bal";
        private const string LeaveTypesAction = "leave.leave_types";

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

        // =========================================================
        // 2. PAGE STATE AND ACCESS PERMISSIONS
        // =========================================================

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

        public bool CanViewTypes { get; private set; }
        public bool CanCreateTypes { get; private set; }
        public bool CanEditTypes { get; private set; }

        public bool CanViewBalances { get; private set; }
        public bool CanEditBalances { get; private set; }
        public bool CanEditEmployeeBalance { get; private set; }

        public override async Task OnPageHandlerExecutionAsync(
            PageHandlerExecutingContext handlerContext,
            PageHandlerExecutionDelegate next
        )
        {
            if (_navigation?.IsDatabaseDriven != true)
            {
                // Legacy role-based access.
                var allowed = User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN");

                CanViewTypes = allowed;
                CanCreateTypes = allowed;
                CanEditTypes = allowed;

                CanViewBalances = allowed;
                CanEditBalances = allowed;
                CanEditEmployeeBalance = allowed;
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

                CanViewTypes = Has(LeaveTypesAction);

                CanEditEmployeeBalance = Has(EmpLeaveBalAction);

                CanViewBalances = CanEditEmployeeBalance;
                CanEditBalances = CanEditEmployeeBalance;

                CanCreateTypes = CanViewTypes && typesAccess?.CanCreate == true;

                CanEditTypes = CanViewTypes && typesAccess?.CanEdit == true;
            }

            await next();
        }

        public List<LeaveType> LeaveTypes { get; private set; } = [];

        public string CurrentCompanyName { get; private set; } = string.Empty;

        [TempData]
        public string Message { get; set; } = string.Empty;

        [TempData]
        public bool IsSuccess { get; set; }

        // =========================================================
        // 3. LEAVE TYPE INPUT MODEL
        // =========================================================

        [BindProperty]
        public LeaveTypeInputModel Input { get; set; } = new();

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
            public string AccrualMethod { get; set; } = LeaveAccrualMethod.Upfront;

            public bool IsPaid { get; set; } = true;

            public bool CarryForwardAllowed { get; set; }

            public int MaxCarryForwardDays { get; set; }

            public bool IsActive { get; set; } = true;

            public bool IsStandardLeave { get; set; }

            [MaxLength(7)]
            public string? ColorCode { get; set; } = "#7C3AED";

            // Salary proration for unpaid leave.
            public string ProrationBasis { get; set; } = LeaveProrationBasis.PayrollDefault;

            public int? ProrationFixedDays { get; set; }

            // Entitlement proration.
            public bool IsProrated { get; set; } = true;

            [MaxLength(20)]
            public string ProRateRounding { get; set; } = "NearestHalf";

            public bool RequiresAttachment { get; set; }

            [Range(0, 365)]
            public int MinNoticeDays { get; set; }
        }

        // =========================================================
        // 4. ENTITLEMENT RULE STATE
        // =========================================================

        [BindProperty(SupportsGet = true, Name = "rules")]
        public int? RulesForId { get; set; }

        public LeaveType? RulesFor { get; private set; }

        public List<LeaveEntitlementRule> Rules { get; private set; } = [];

        public Dictionary<int, int> RuleCounts { get; private set; } = [];

        public List<SelectListItem> GradeOptions { get; private set; } = [];

        public List<SelectListItem> EmploymentTypeOptions { get; private set; } = [];

        // =========================================================
        // 5. EMPLOYEE BALANCE STATE
        // =========================================================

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

        public List<Department> Departments { get; private set; } = [];

        public List<EmployeeRow> Rows { get; private set; } = [];

        public int Total { get; private set; }

        public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)BalancePageSize));

        public EmployeeRow? Selected { get; private set; }

        public List<BalanceRow> Balances { get; private set; } = [];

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

        // =========================================================
        // 6. MAIN PAGE HANDLER
        // =========================================================

        public async Task<IActionResult> OnGetAsync()
        {
            if (ActiveTab == "balances" ? !CanViewBalances : !CanViewTypes)
                return Forbid();

            var companyId = GetCompanyId();

            await LoadCompanyNameAsync(companyId);

            if (ActiveTab == "balances")
            {
                await LoadBalancesAsync(companyId);
                return Page();
            }

            await LoadRuleOptionsAsync(companyId);
            await LoadLeaveTypesAsync(companyId);

            return Page();
        }

        // =========================================================
        // 7. LEAVE TYPE DATA LOADING
        // =========================================================

        private async Task LoadCompanyNameAsync(long companyId)
        {
            CurrentCompanyName =
                await _context
                    .Companies.Where(c => c.Id == companyId)
                    .Select(c => c.CompanyName)
                    .FirstOrDefaultAsync()
                ?? Loc.T("Current Company");
        }

        private async Task LoadLeaveTypesAsync(long companyId)
        {
            LeaveTypes = await _context
                .LeaveTypes.Where(x => x.CompanyId == companyId)
                .OrderByDescending(x => x.IsActive)
                .ThenBy(x => x.Name)
                .ToListAsync();

            var typeIds = LeaveTypes.Select(x => x.LeaveTypeID).ToList();

            if (RulesForId.HasValue)
            {
                RulesFor = LeaveTypes.FirstOrDefault(t => t.LeaveTypeID == RulesForId.Value);

                if (RulesFor != null)
                {
                    Rules = await _context
                        .LeaveEntitlementRules.AsNoTracking()
                        .Where(r => r.LeaveTypeID == RulesFor.LeaveTypeID)
                        .OrderBy(r => r.MinYearsService)
                        .ThenBy(r => r.Grade)
                        .ThenBy(r => r.EmploymentType)
                        .ToListAsync();
                }
            }

            RuleCounts = await _context
                .LeaveEntitlementRules.AsNoTracking()
                .Where(r => typeIds.Contains(r.LeaveTypeID))
                .GroupBy(r => r.LeaveTypeID)
                .ToDictionaryAsync(g => g.Key, g => g.Count());
        }

        // =========================================================
        // 8. ENTITLEMENT RULE DROPDOWN OPTIONS
        // =========================================================

        private async Task LoadRuleOptionsAsync(long companyId)
        {
            // -----------------------------------------------------
            // Grades
            // Store GradeCode in LeaveEntitlementRules.Grade.
            // -----------------------------------------------------

            var gradeRows = await _context
                .CompanyJobGrades.AsNoTracking()
                .Where(x =>
                    x.CompanyId == companyId
                    && x.IsActive
                    && x.DeletedAt == null
                    && x.JobGrade.IsActive
                    && x.JobGrade.DeletedAt == null
                    && x.JobGrade.GradeCode != ""
                )
                .OrderBy(x => x.JobGrade.GradeLevel)
                .ThenBy(x => x.JobGrade.GradeCode)
                .ThenBy(x => x.JobGrade.GradeName)
                .Select(x => new
                {
                    Value = x.JobGrade.GradeCode,
                    Text = x.JobGrade.GradeCode + " - " + x.JobGrade.GradeName,
                })
                .ToListAsync();

            GradeOptions = gradeRows
                .GroupBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .Select(x => new SelectListItem { Value = x.Value, Text = x.Text })
                .ToList();

            // -----------------------------------------------------
            // Employment types
            // Store ValueCode in LeaveEntitlementRules.EmploymentType.
            //
            // When a company-specific value and a global value have
            // the same code, prefer the company-specific value.
            // -----------------------------------------------------

            var employmentRows = await _context
                .ReferenceValues.AsNoTracking()
                .Where(x =>
                    x.IsActive
                    && x.DeletedAt == null
                    && x.ValueCode != ""
                    && (x.CompanyId == null || x.CompanyId == companyId)
                    && x.ReferenceType.TypeCode == "EMPLOYMENT_TYPE"
                    && x.ReferenceType.IsActive
                    && x.ReferenceType.DeletedAt == null
                )
                .Select(x => new
                {
                    x.CompanyId,
                    x.ValueCode,
                    x.ValueName,
                    x.SortOrder,
                })
                .ToListAsync();

            EmploymentTypeOptions = employmentRows
                .GroupBy(x => x.ValueCode, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                    g.OrderByDescending(x => x.CompanyId == companyId)
                        .ThenBy(x => x.SortOrder)
                        .ThenBy(x => x.ValueName)
                        .First()
                )
                .OrderBy(x => x.SortOrder)
                .ThenBy(x => x.ValueName)
                .Select(x => new SelectListItem { Value = x.ValueCode, Text = x.ValueName })
                .ToList();
        }

        // =========================================================
        // 9. LEAVE TYPE SAVE / CREATE / UPDATE
        // =========================================================

        public async Task<IActionResult> OnPostSaveAsync()
        {
            var isCreate = Input.LeaveTypeID == 0;

            if (isCreate ? !CanCreateTypes : !CanEditTypes)
                return Forbid();

            var companyId = GetCompanyId();

            var trimmedName = Input.Name?.Trim() ?? string.Empty;

            await ValidateLeaveTypeNameAsync(companyId, trimmedName);

            await ValidateLeaveTypeColorAsync(companyId);

            ValidateSalaryProration();

            ValidateCarryForward();

            if (!ModelState.IsValid)
            {
                IsSuccess = false;
                Message = Loc.T("Please check your inputs and try again.");

                await OnGetAsync();
                return Page();
            }

            if (isCreate)
            {
                await CreateLeaveTypeAsync(companyId, trimmedName);
            }
            else
            {
                var result = await UpdateLeaveTypeAsync(companyId, trimmedName);

                if (result == null)
                    return NotFound();
            }

            await _context.SaveChangesAsync();

            IsSuccess = true;

            return RedirectToPage();
        }

        private async Task ValidateLeaveTypeNameAsync(long companyId, string trimmedName)
        {
            var nameExists = await _context.LeaveTypes.AnyAsync(x =>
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
            if (Input.LeaveTypeID != 0)
            {
                var currentName = await _context
                    .LeaveTypes.AsNoTracking()
                    .Where(x => x.LeaveTypeID == Input.LeaveTypeID && x.CompanyId == companyId)
                    .Select(x => x.Name)
                    .FirstOrDefaultAsync();

                if (
                    currentName != null
                    && !string.Equals(currentName, trimmedName, StringComparison.OrdinalIgnoreCase)
                    && await _context.LeaveApplications.AnyAsync(a =>
                        a.LeaveType == currentName && (a.CompanyId == companyId || a.CompanyId == null)
                    )
                )
                {
                    ModelState.AddModelError(
                        "Input.Name",
                        Loc.T(
                            "This leave type is already used by leave applications and cannot be renamed. Deactivate it and create a new one instead."
                        )
                    );
                }
            }

        }

        private async Task ValidateLeaveTypeColorAsync(long companyId)
        {
            if (!Input.IsStandardLeave)
                return;

            var color = Input.ColorCode?.Trim().ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(color))
            {
                ModelState.AddModelError(
                    "Input.ColorCode",
                    Loc.T("A color must be selected for a standard leave.")
                );
                return;
            }

            if (color == UnpaidLeaveColor || color == OtherLeaveColor)
            {
                ModelState.AddModelError(
                    "Input.ColorCode",
                    Loc.T("This color is reserved for Unpaid Leave or Other Leaves.")
                );
                return;
            }

            var colorExists = await _context.LeaveTypes.AnyAsync(x =>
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

        private void ValidateSalaryProration()
        {
            Input.ProrationBasis = LeaveProrationBasis.Normalize(Input.ProrationBasis);

            if (Input.IsPaid)
            {
                Input.ProrationBasis = LeaveProrationBasis.PayrollDefault;
                Input.ProrationFixedDays = null;
                return;
            }

            if (Input.ProrationBasis == LeaveProrationBasis.FixedDays)
            {
                if (Input.ProrationFixedDays is null or < 1 or > 31)
                {
                    ModelState.AddModelError(
                        "Input.ProrationFixedDays",
                        Loc.T("Enter the fixed number of days (1 to 31) used to prorate this leave.")
                    );
                }

                return;
            }

            Input.ProrationFixedDays = null;
        }

        private void ValidateCarryForward()
        {
            if (!Input.CarryForwardAllowed)
            {
                Input.MaxCarryForwardDays = 0;
                return;
            }

            if (Input.MaxCarryForwardDays is < 0 or > 365)
            {
                ModelState.AddModelError(
                    "Input.MaxCarryForwardDays",
                    Loc.T("Maximum carry-forward days must be between 0 and 365.")
                );
            }
        }

        private async Task CreateLeaveTypeAsync(long companyId, string trimmedName)
        {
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
                ColorCode = Input.IsStandardLeave ? Input.ColorCode?.Trim().ToUpperInvariant() : null,
                ProrationBasis = Input.ProrationBasis,
                ProrationFixedDays = Input.ProrationFixedDays,
                AccrualMethod = Input.AccrualMethod,
                IsProrated = Input.IsProrated,
                ProRateRounding = Input.ProRateRounding,
                RequiresAttachment = Input.RequiresAttachment,
                MinNoticeDays = Input.MinNoticeDays,
            };

            _context.LeaveTypes.Add(newLeave);

            // Save first to obtain the generated LeaveTypeID for the audit record.
            await _context.SaveChangesAsync();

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

        private async Task<LeaveType?> UpdateLeaveTypeAsync(long companyId, string trimmedName)
        {
            var existing = await _context.LeaveTypes.FirstOrDefaultAsync(x =>
                x.LeaveTypeID == Input.LeaveTypeID && x.CompanyId == companyId
            );

            if (existing == null)
                return null;

            var before = SnapshotOf(existing);

            existing.Name = trimmedName;
            existing.Description = Input.Description;
            existing.DefaultDays = Input.DefaultDays;
            existing.IsPaid = Input.IsPaid;
            existing.CarryForwardAllowed = Input.CarryForwardAllowed;
            existing.MaxCarryForwardDays = Input.CarryForwardAllowed ? Input.MaxCarryForwardDays : 0;
            existing.IsActive = Input.IsActive;
            existing.IsStandardLeave = Input.IsStandardLeave;
            existing.ColorCode = Input.IsStandardLeave
                ? Input.ColorCode?.Trim().ToUpperInvariant()
                : null;
            existing.ProrationBasis = Input.ProrationBasis;
            existing.ProrationFixedDays = Input.ProrationFixedDays;

            existing.AccrualMethod = Input.AccrualMethod;
            existing.IsProrated = Input.IsProrated;
            existing.ProRateRounding = Input.ProRateRounding;
            existing.RequiresAttachment = Input.RequiresAttachment;
            existing.MinNoticeDays = Input.MinNoticeDays;

            _audit.RecordChanges(
                "LeaveType",
                AuditAction.Update,
                existing.LeaveTypeID,
                $"Updated leave type '{existing.Name}'",
                "Leave Type",
                LeaveTypeChanges(before, existing)
            );

            Message = Loc.T("Leave type updated successfully.");

            return existing;
        }

        // =========================================================
        // 10. LEAVE TYPE ACTIVATE / DEACTIVATE
        // =========================================================

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!CanEditTypes)
                return Forbid();

            var companyId = GetCompanyId();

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

        // =========================================================
        // 11. ENTITLEMENT RULE SAVE
        // =========================================================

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

            // Confirm that the leave type belongs to the current company.
            var type = await _context
                .LeaveTypes.AsNoTracking()
                .FirstOrDefaultAsync(t => t.LeaveTypeID == leaveTypeId && t.CompanyId == companyId);

            if (type == null)
                return NotFound();

            // Load valid dropdown values for server-side validation.
            await LoadRuleOptionsAsync(companyId);

            grade = NormalizeOptionalCode(grade);
            employmentType = NormalizeOptionalCode(employmentType);

            if (
                grade != null
                && !GradeOptions.Any(x =>
                    string.Equals(x.Value, grade, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                IsSuccess = false;
                Message = Loc.T("The selected grade is invalid.");

                return RedirectToPage(new { tab = "types", rules = leaveTypeId });
            }

            if (
                employmentType != null
                && !EmploymentTypeOptions.Any(x =>
                    string.Equals(x.Value, employmentType, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                IsSuccess = false;
                Message = Loc.T("The selected contract is invalid.");

                return RedirectToPage(new { tab = "types", rules = leaveTypeId });
            }

            var error = ValidateEntitlementRule(minYears, maxYears, days);

            if (error != null)
            {
                IsSuccess = false;
                Message = error;

                return RedirectToPage(new { tab = "types", rules = leaveTypeId });
            }

            LeaveEntitlementRule? rule;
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
            rule.Grade = grade;
            rule.EmploymentType = employmentType;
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

        private static string? NormalizeOptionalCode(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string? ValidateEntitlementRule(
            decimal minYears,
            decimal? maxYears,
            decimal days
        )
        {
            if (minYears < 0 || minYears > 60)
                return Loc.T("From (years) must be 0 to 60.");

            if (maxYears.HasValue && (maxYears.Value <= minYears || maxYears.Value > 60))
            {
                return Loc.T("Up to (years) must be higher than From and cannot exceed 60.");
            }

            if (days < 0 || days > 365)
                return Loc.T("Entitlement must be 0 to 365 days.");

            return null;
        }

        // =========================================================
        // 12. ENTITLEMENT RULE DELETE
        // =========================================================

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

        private static string DescribeRule(LeaveEntitlementRule rule) =>
            $"{rule.MinYearsService:0.##}-{(rule.MaxYearsService?.ToString("0.##") ?? "∞")} yrs, "
            + $"grade {(rule.Grade ?? "any")}, "
            + $"contract {(rule.EmploymentType ?? "any")} = "
            + $"{rule.Days:0.##} days"
            + (rule.IsActive ? "" : " (off)");

        // =========================================================
        // 13. EMPLOYEE BALANCE DATA LOADING
        // =========================================================

        private long GetCompanyId() => _currentCompanyContext.RequireCompanyId();

        private IQueryable<Employee> CompanyEmployees(long companyId) =>
            _context
                .Employees.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.DeletedAt == null && x.IsActive);

        private async Task LoadBalancesAsync(long companyId)
        {
            Departments = await _context
                .Departments.AsNoTracking()
                .Where(d => d.CompanyId == companyId && d.IsActive)
                .OrderBy(d => d.DepartmentName)
                .ToListAsync();

            var query = CompanyEmployees(companyId);

            if (DepartmentId.HasValue)
            {
                query = query.Where(x => x.DepartmentId == DepartmentId.Value);
            }

            var term = Search?.Trim();

            if (!string.IsNullOrEmpty(term))
            {
                query = query.Where(x =>
                    (x.FullName != null && x.FullName.Contains(term))
                    || (x.EmployeeNo != null && x.EmployeeNo.Contains(term))
                );
            }

            Total = await query.CountAsync();

            PageNumber = Math.Clamp(PageNumber, 1, Pages);

            var employees = await query
                .OrderBy(x => x.FullName)
                .Skip((PageNumber - 1) * BalancePageSize)
                .Take(BalancePageSize)
                .Select(x => new
                {
                    x.Id,
                    x.FullName,
                    x.EmployeeNo,
                })
                .ToListAsync();

            Rows = employees
                .Select(x => new EmployeeRow
                {
                    Id = x.Id,
                    Name = x.FullName ?? "",
                    No = x.EmployeeNo,
                })
                .ToList();

            if (!SelectedEmployeeId.HasValue)
                return;

            var employee = await CompanyEmployees(companyId)
                .Where(x => x.Id == SelectedEmployeeId.Value)
                .Select(x => new
                {
                    x.Id,
                    x.FullName,
                    x.EmployeeNo,
                })
                .FirstOrDefaultAsync();

            if (employee == null)
                return;

            Selected = new EmployeeRow
            {
                Id = employee.Id,
                Name = employee.FullName ?? "",
                No = employee.EmployeeNo,
            };

            // Include inactive leave types so historical balances remain visible.
            var companyLeaveTypes = await _context
                .LeaveTypes.AsNoTracking()
                .Where(t => t.CompanyId == companyId)
                .ToDictionaryAsync(t => t.LeaveTypeID);

            var balanceRecords = await _balances.GetBalancesAsync(employee.Id, Year);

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

        // =========================================================
        // 14. EMPLOYEE BALANCE NAVIGATION
        // =========================================================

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

        // =========================================================
        // 15. EMPLOYEE BALANCE SAVE / MANUAL ADJUSTMENT
        // =========================================================

        public async Task<IActionResult> OnPostSaveBalancesAsync(
            long employeeId,
            int year,
            List<BalanceEdit>? items,
            string? remark
        )
        {
            if (!CanEditBalances)
                return Forbid();

            var companyId = GetCompanyId();

            if (!await CompanyEmployees(companyId).AnyAsync(x => x.Id == employeeId))
                return NotFound();

            if (year < 2000 || year > 2100)
            {
                IsSuccess = false;
                Message = Loc.T("Enter a valid year.");
                return BalancesBack(employeeId);
            }

            Year = year;

            var balanceRecords = await _balances.GetBalancesAsync(employeeId, year);

            var companyLeaveTypes = await _context
                .LeaveTypes.AsNoTracking()
                .Where(t => t.CompanyId == companyId)
                .ToDictionaryAsync(t => t.LeaveTypeID);

            var submittedItems = (items ?? []).ToList();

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

            // Validate every submitted row before making any changes.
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

                // Inactive leave types remain visible but cannot be adjusted.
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
                {
                    changes.Add((leaveTypeId, leaveType.Name, balance.TotalDays, total));
                }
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

            await SaveBalanceAdjustmentsAsync(
                employeeId,
                year,
                changes,
                balanceRecords,
                adjustedBy,
                remark.Trim()
            );

            IsSuccess = true;
            Message = Loc.T("{0} balance(s) updated.", changes.Count);

            return BalancesBack(employeeId);
        }

        private async Task SaveBalanceAdjustmentsAsync(
            long employeeId,
            int year,
            List<(int LeaveTypeId, string Name, decimal OldTotal, decimal NewTotal)> changes,
            List<LeaveBalanceRecord> balanceRecords,
            string adjustedBy,
            string remark
        )
        {
            // Keep all stored procedure adjustments and audit entries in one transaction.
            var strategy = _context.Database.CreateExecutionStrategy();

            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();

                foreach (var change in changes)
                {
                    var originalBalance = balanceRecords.First(b =>
                        b.LeaveTypeId == change.LeaveTypeId
                    );

                    var adjustmentDays = change.NewTotal - change.OldTotal;

                    await _balances.AdjustBalanceAsync(
                        employeeId,
                        change.LeaveTypeId,
                        year,
                        adjustmentDays,
                        adjustedBy,
                        remark
                    );

                    _audit.RecordChanges(
                        "LeaveBalance",
                        AuditAction.Update,
                        originalBalance.BalanceId,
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
                                OldValue = originalBalance.AdjustmentRemark,
                                NewValue = remark,
                            },
                        }
                    );
                }

                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            });
        }

        // =========================================================
        // 16. CREATE MISSING EMPLOYEE BALANCES
        // =========================================================

        public async Task<IActionResult> OnPostCreateMissingAsync(long employeeId, int year)
        {
            if (!CanEditBalances)
                return Forbid();

            var companyId = GetCompanyId();

            if (!await CompanyEmployees(companyId).AnyAsync(x => x.Id == employeeId))
                return NotFound();

            if (year < 2000 || year > 2100)
            {
                IsSuccess = false;
                Message = Loc.T("Enter a valid year.");
                return BalancesBack(employeeId);
            }

            Year = year;

            await _balances.EnsureBalancesAsync(employeeId, year);

            IsSuccess = true;
            Message = Loc.T("Missing balances created.");

            return BalancesBack(employeeId);
        }

        // =========================================================
        // 17. GENERATE COMPANY LEAVE BALANCES
        // =========================================================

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

        // =========================================================
        // 18. AUDIT HELPERS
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
                AccrualMethod = x.AccrualMethod,
                IsProrated = x.IsProrated,
                ProRateRounding = x.ProRateRounding,
                RequiresAttachment = x.RequiresAttachment,
                MinNoticeDays = x.MinNoticeDays,
            };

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

            Add("Accrual method", before?.AccrualMethod, after.AccrualMethod);

            Add("Entitlement prorated", before?.IsProrated, after.IsProrated);

            Add("Entitlement proration rounding", before?.ProRateRounding, after.ProRateRounding);

            Add("Needs supporting document", before?.RequiresAttachment, after.RequiresAttachment);

            Add("Minimum notice (days)", before?.MinNoticeDays, after.MinNoticeDays);

            return changes;
        }
    }
