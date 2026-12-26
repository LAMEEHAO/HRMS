using HrmsLogin.Services.Localization;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class EmployeeListModel(
    HrmsDbContext db,
    IRoleDashboardCatalog catalog,
    INavigationPermissionService navigation,
    ISystemParameterService systemParameters,
    IHrmsAuditWriter audit,
    EmployeeLifecycleService lifecycle,
    AddEmployeeAccessService addEmployeeAccess,
    AccountAdministrationService accountAdministration,
    PersonalDataProtector personalDataProtector,
    ExistingEmployeeLoginService? existingLogins = null,
    ShiftAssignmentService? shiftAssignments = null,
    ICourseAccessService? courseAccess = null,
    ISkillEarningService? skillEarningService = null) : PageModel
{
    private readonly ShiftAssignmentService shiftAssignments = shiftAssignments ?? new ShiftAssignmentService(db, audit);
    private readonly ISkillEarningService skillEarningService = skillEarningService ?? new SkillEarningService(db, audit);
    public bool SensitiveRevealed { get; private set; }
    public string ProtectedValue(byte[]? ciphertext) => ciphertext is not { Length: > 0 }
        ? Loc.T("Not provided")
        : SensitiveRevealed && ShowSensitiveCards
            ? personalDataProtector.DecryptForAuthorizedView(ciphertext)
            : "•••• " + Loc.T("Protected record on file");

    public async Task<IActionResult> OnPostRevealSensitiveAsync(
        string roleDashboard, string? scope, long id, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.Pragma = "no-cache";
        var denied = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (denied is not null) return denied;
        if (!ShowSensitiveCards) return Forbid();
        if (await FindRowAsync(id, cancellationToken) is null) return NotFound();
        var result = await OnGetAsync(roleDashboard, scope, "details", id, cancellationToken);
        if (result is not PageResult || SelectedEmployee is null) return result;
        audit.Record("EmployeeSensitiveView", AuditAction.Update, id,
            "Authorized user revealed protected employee details.",
            new { EmployeeId = id, CompanyId = _companyId, Event = "SensitiveReveal" });
        await db.SaveChangesAsync(cancellationToken);
        SensitiveRevealed = true;
        return Page();
    }
    private int _pageSize = SystemParameterRuntimeValues.Defaults.DefaultPageSize;
    public int RowsPerPage => _pageSize;
    public DateOnly DirectoryToday => _today;
    public static IReadOnlyList<int> PageSizeOptions { get; } = [10, 20, 25, 50, 100];
    private long _companyId;
    private DateOnly _today = DateOnly.FromDateTime(DateTime.UtcNow);
    private long? _managerEmployeeId;
    public IReadOnlyList<EmployeeIntegrityIssue> IntegrityIssues { get; private set; } = [];
    public bool CanReviewIntegrityIssues { get; private set; }
    public int IntegrityAffectedEmployees => IntegrityIssues.Select(issue => issue.EmployeeId).Distinct().Count();
    public bool CanChangeAssignment { get; private set; }
    public bool CanExit { get; private set; }
    /// <summary>May give an employee a general shift (needs edit rights on the Shifts page).</summary>
    public bool CanAssignShift { get; private set; }
    /// <summary>Active shifts that are not tied to a department or an employee.</summary>
    public IReadOnlyList<DepartmentShift> AssignableShifts { get; private set; } = [];
    /// <summary>Employee-level shift of each listed employee that has one.</summary>
    public IReadOnlyDictionary<long, ShiftAssignmentService.EmployeeShiftInfo> EmployeeShifts { get; private set; }
        = new Dictionary<long, ShiftAssignmentService.EmployeeShiftInfo>();
    public IReadOnlyList<AssignmentHistoryRow> AssignmentHistory { get; private set; } = [];
    public sealed record AssignmentHistoryRow(DateOnly From, DateOnly? To, string Branch, string Department, string Position, string Grade, string? Remarks);
    [BindProperty(SupportsGet = true)] public bool ConfirmationDue { get; set; }
    [TempData] public string? WarningMessage { get; set; }

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public SystemParameterRuntimeValues RuntimeParameters { get; private set; } = SystemParameterRuntimeValues.Defaults;
    public IReadOnlyList<EmployeeDirectoryRow> Employees { get; private set; } = [];
    public IReadOnlyList<DirectoryOption> Branches { get; private set; } = [];
    public IReadOnlyList<DirectoryOption> Departments { get; private set; } = [];
    public IReadOnlyList<DirectoryOption> Positions { get; private set; } = [];
    public IReadOnlyList<DirectoryOption> JobGrades { get; private set; } = [];
    public IReadOnlyList<DirectoryOption> EmploymentTypes { get; private set; } = [];
    public IReadOnlyList<DirectoryOption> EmploymentStatuses { get; private set; } = [];
    public EmployeeDirectoryRow? SelectedEmployee { get; private set; }
    public string SelectedMode { get; private set; } = string.Empty;
    public bool IsTeamScope { get; private set; }
    public bool CanCreate { get; private set; }
    /// <summary>Shows employee creation actions when the user has Create permission on Employee List.</summary>
    public bool CanAddEmployee { get; private set; }
    public IReadOnlyList<string> MissingRecords { get; private set; } = [];
    public bool CanEdit { get; private set; }
    public bool CanEditPhoto { get; private set; }
    public bool CanExport { get; private set; }
    public bool CanViewSensitive { get; private set; }
    public bool CanManageLoginAccounts { get; private set; }
    /// <summary>HR (Employee List edit) and login administrators may resend a setup link.</summary>
    public bool CanResendSetupLink => !IsTeamScope && (CanManageLoginAccounts || CanEdit);
    public IReadOnlyList<EmployeeEducation> Education { get; private set; } = [];
    public IReadOnlyList<EmployeeEmploymentHistory> PreviousEmployment { get; private set; } = [];
    public IReadOnlyList<EmployeeLanguage> Languages { get; private set; } = [];
    public IReadOnlyList<EmployeeProfessionalMembership> ProfessionalMemberships { get; private set; } = [];
    public IReadOnlyList<EmployeeConflictOfInterest> ConflictsOfInterest { get; private set; } = [];
    public IReadOnlyList<EarnedSkillView> EarnedSkills { get; private set; } = [];

    // ---- Full profile shown in details mode (replaces the retired Employee Profile pages) ----
    // Everything is read for the selected employee in the session company only. Sensitive
    // numbers remain masked until an authorized, audited POST explicitly reveals them.
    /// <summary>Profile cards (personal, contact, emergency, dependants, documents) need company scope.</summary>
    public bool ShowProfileCards => !IsTeamScope;
    /// <summary>Identity, bank, statutory, dependant IC and salary need View sensitive on Employee List, outside team scope.</summary>
    public bool ShowSensitiveCards => CanViewSensitive && !IsTeamScope;
    public string? SuperiorName { get; private set; }
    public EmployeePersonalProfile? PersonalProfile { get; private set; }
    public EmployeeContactDetail? ContactDetail { get; private set; }
    public IReadOnlyList<EmployeeEmergencyContact> EmergencyContacts { get; private set; } = [];
    public IReadOnlyList<EmployeeBankAccount> BankAccounts { get; private set; } = [];
    public EmployeeStatutoryProfile? StatutoryProfile { get; private set; }
    public IReadOnlyList<EmployeeDependent> Dependants { get; private set; } = [];
    public IReadOnlyList<EmployeeDocumentRow> Documents { get; private set; } = [];
    public IReadOnlyList<SalaryHistoryRow> SalaryHistory { get; private set; } = [];
    /// <summary>
    /// The "Login account" card (EmployeeList.cshtml, "PART B: Login account card"): email,
    /// status, forced password change, password changed at, last sign-in, primary group.
    /// </summary>
    public LoginAccountSummary? LoginAccount { get; private set; }
    public ExistingEmployeeLoginOptions LoginCreation { get; private set; } = new(false, null, []);
    public bool LoginCreationOpen { get; private set; }
    [BindProperty] public ExistingEmployeeLoginInput CreateLogin { get; set; } = new();
    private readonly Dictionary<long, string> _referenceNames = [];

    public sealed record SalaryHistoryRow(DateOnly From, DateOnly? To, decimal BasicSalary, string CurrencyCode, string SalaryType, string? Reason);
    public sealed record EmployeeDocumentRow(string Name, string DocumentType, DateOnly? IssueDate, DateOnly? ExpiryDate, string VerificationStatus, DateTimeOffset AddedAt);
    public sealed record LoginAccountSummary(string Email, bool IsActive, DateTimeOffset? LockedAt, int FailedLoginAttempts,
        DateTimeOffset? LastLoginAt, bool MustChangePassword, DateTimeOffset? PasswordChangedAt, string? PrimaryGroup);

    public sealed class EmployeeIntegrityIssue
    {
        public long EmployeeId { get; set; }
        public string EmployeeNo { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string IssueCode { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string StatusCode { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public DateOnly? ConfirmationDate { get; set; }
        public byte[] RowVersion { get; set; } = [];
        public bool CanApplyConfirmedStatus => IssueCode == "LEGACY_STATUS"
            && StatusCode is "ACTIVE" or "INACTIVE" && IsActive && ConfirmationDate.HasValue;
    }

    public static string IntegrityIssueTitle(string code) => code switch
    {
        "UNASSIGNED_SUPERVISOR" => Loc.T("Unassigned supervisor"),
        "LEGACY_STATUS" => Loc.T("Update employment status"),
        "OPEN_ASSIGNMENT" => Loc.T("Fix assignment history"),
        "ASSIGNMENT" => Loc.T("Fix company assignment"),
        "SUPERIOR" => Loc.T("Choose a valid supervisor"),
        _ => Loc.T("Review employee information")
    };

    public static string IntegrityIssueGuidance(string code) => code switch
    {
        "UNASSIGNED_SUPERVISOR" => Loc.T("Assign a supervisor to each affected employee."),
        "LEGACY_STATUS" => Loc.T("Use Set to Confirmed when shown. Otherwise open Edit status and select the correct status and date."),
        "OPEN_ASSIGNMENT" => Loc.T("Each employee should have one current assignment. Review and correct the extra current record."),
        "ASSIGNMENT" => Loc.T("Use Change assignment to select an active branch and position from this company."),
        "SUPERIOR" => Loc.T("Use Change assignment to select an active supervisor from this company."),
        _ => Loc.T("Open the employee and correct the information shown.")
    };

    public static string IntegrityIssueLabel(string code) => code switch
    {
        "UNASSIGNED_SUPERVISOR" => Loc.T("No supervisor selected"),
        "LEGACY_STATUS" => Loc.T("Current status needs review"),
        "OPEN_ASSIGNMENT" => Loc.T("More than one current assignment"),
        "ASSIGNMENT" => Loc.T("Assignment does not match company setup"),
        "SUPERIOR" => Loc.T("Supervisor is not valid"),
        _ => Loc.T("Information needs review")
    };

    public string ReferenceName(long? id, string? fallback = null) =>
        id.HasValue && _referenceNames.TryGetValue(id.Value, out var name) ? name : fallback ?? Loc.T("Not provided");

    /// <summary>Formats a nullable date with the company date format, or a fallback text.</summary>
    public string DateOrDefault(DateOnly? value, string? fallback = null) =>
        value.HasValue ? RuntimeParameters.FormatDate(value.Value) : fallback ?? Loc.T("Not provided");
    public string AccessLabel { get; private set; } = Loc.T("View only");
    public int TotalEmployees { get; private set; }
    public int ActiveEmployees { get; private set; }
    public int InactiveEmployees => TotalEmployees - ActiveEmployees;
    public int CurrentEmployeeCount { get; private set; }
    public int FormerEmployeeCount => TotalEmployees - CurrentEmployeeCount;
    public string DirectoryViewLabel => DirectoryView switch { "former" => Loc.T("Former employees"), "all" => Loc.T("All employees"), "new-joiners" => Loc.T("Joined in last 30 days"), _ => Loc.T("Current employees") };
    public string DirectoryViewDescription => DirectoryView switch
    {
        "new-joiners" => Loc.T("Employees who joined in the last 30 days within your authorised directory scope."),
        "former" => Loc.T("Ended or inactive employment records, retained with their history."),
        "all" => Loc.T("Current and former staff in your authorised directory scope."),
        _ => Loc.T("Current staff, including employees serving notice. Login access is managed separately.")
    };
    public string LoginAccessLabel => LoginAccess switch
    {
        "with-account" => Loc.T("Has account"), "no-account" => Loc.T("No account"), "disabled" => Loc.T("Disabled / locked"), "archived" => Loc.T("Archived login"), _ => Loc.T("All login access")
    };
    public bool HasAdvancedFilters => BranchFilter.HasValue || DepartmentFilter.HasValue || PositionFilter.HasValue
        || JobGradeFilter.HasValue || EmploymentTypeFilter.HasValue || ConfirmationDue || Status is "active" or "inactive";
    public int NewJoiners { get; private set; }
    public int FilteredCount { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)_pageSize));

    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? DirectoryView { get; set; } = "current";
    [BindProperty(SupportsGet = true)] public string? LoginAccess { get; set; } = "all";
    // Directory filter only. It is optional on edit POSTs, so keep it nullable to
    // prevent implicit model validation from treating it as an employee field.
    [BindProperty(SupportsGet = true)] public string? Status { get; set; } = "all";
    [BindProperty(SupportsGet = true)] public long? BranchFilter { get; set; }
    [BindProperty(SupportsGet = true)] public long? DepartmentFilter { get; set; }
    [BindProperty(SupportsGet = true)] public long? PositionFilter { get; set; }
    [BindProperty(SupportsGet = true)] public long? JobGradeFilter { get; set; }
    [BindProperty(SupportsGet = true)] public long? EmploymentTypeFilter { get; set; }
    [BindProperty(SupportsGet = true)] public int PageNumber { get; set; } = 1;

    [BindProperty(SupportsGet = true)] public int? PageSize { get; set; }

    public IDictionary<string, string> DirectoryRoutes(string? view = null, int? pageNumber = null)
    {
        var values = new Dictionary<string, string>
        {
            ["roleDashboard"] = Definition.Slug, ["scope"] = IsTeamScope ? "team" : "company",
            [nameof(DirectoryView)] = EmployeeDirectoryFilters.NormalizeView(view ?? DirectoryView),
            [nameof(LoginAccess)] = EmployeeDirectoryFilters.NormalizeLogin(LoginAccess),
            [nameof(Status)] = view is null ? Status ?? "all" : "all",
            [nameof(PageNumber)] = (pageNumber ?? PageNumber).ToString(System.Globalization.CultureInfo.InvariantCulture)
        };
        foreach (var (key, value) in new (string, object?)[] { (nameof(Search), Search), (nameof(BranchFilter), BranchFilter),
            (nameof(DepartmentFilter), DepartmentFilter), (nameof(PositionFilter), PositionFilter), (nameof(JobGradeFilter), JobGradeFilter),
            (nameof(EmploymentTypeFilter), EmploymentTypeFilter), (nameof(ConfirmationDue), ConfirmationDue ? "true" : null), (nameof(PageSize), PageSize) })
            if (value is not null) values[key] = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!;
        return values;
    }

    [BindProperty] public EmployeeInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)] public long? OpenDetailsId { get; set; }
    public bool InPopup => Request.Query["popup"] == "1";
    public string? PopupDestination { get; private set; }
    public bool CanAssignSalary { get; private set; }
    public sealed record SalaryBandAlert(string Title, string Detail, string AssignUrl);
    public SalaryBandAlert? SalaryMismatchAlert { get; private set; }

    [TempData] public string? SuccessMessage { get; set; }
    [TempData] public string? ErrorMessage { get; set; }
    [TempData] public bool LoginUpdatedInPopup { get; set; }

    public async Task<IActionResult> OnGetAsync(
        string roleDashboard,
        string? scope,
        string? mode,
        long? id,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store, private";
        // Adding employees moved to the Add Employee page, which resolves the role
        // slug and checks access itself.
        if (string.Equals(mode?.Trim(), "add", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Dashboard/AddEmployee", new { roleDashboard });

        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null) return accessResult;

        RuntimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        _pageSize = PageSize is int size && PageSizeOptions.Contains(size) ? size : RuntimeParameters.DefaultPageSize;
        await LoadReferenceDataAsync(cancellationToken);
        await LoadListAsync(cancellationToken);

        SelectedMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (SelectedMode is "edit" or "details")
        {
            if (SelectedMode == "edit" && !CanEdit) return Forbid();
            SelectedEmployee = await FindRowAsync(id, cancellationToken);
            if (SelectedEmployee is null) return NotFound();
            Input = EmployeeInput.From(SelectedEmployee);
            await LoadAssignmentSummaryAsync(SelectedEmployee, cancellationToken);
            if (CanViewSensitive && !IsTeamScope)
            {
                Education = await db.Set<EmployeeEducation>().AsNoTracking().Where(e => e.EmployeeId == id && e.DeletedAt == null).OrderByDescending(e => e.EndYear).ToListAsync(cancellationToken);
                PreviousEmployment = await db.Set<EmployeeEmploymentHistory>().AsNoTracking().Where(e => e.EmployeeId == id && e.DeletedAt == null).OrderByDescending(e => e.EndDate).ToListAsync(cancellationToken);
                if (SelectedMode != "details")
                {
                    Languages = await db.Set<EmployeeLanguage>().AsNoTracking().Where(l => l.EmployeeId == id && l.DeletedAt == null).OrderBy(l => l.Language).ToListAsync(cancellationToken);
                    ProfessionalMemberships = await db.Set<EmployeeProfessionalMembership>().AsNoTracking().Where(m => m.EmployeeId == id && m.DeletedAt == null).OrderBy(m => m.Institution).ToListAsync(cancellationToken);
                    ConflictsOfInterest = await db.Set<EmployeeConflictOfInterest>().AsNoTracking().Where(c => c.EmployeeId == id && c.DeletedAt == null).OrderBy(c => c.DeclarationType).ThenBy(c => c.PersonOrEntityName).ToListAsync(cancellationToken);
                }
                EarnedSkills = id.HasValue ? await this.skillEarningService.GetEmployeeEarnedSkillsAsync(id.Value, cancellationToken) : [];
                if (SelectedMode == "details")
                {
                    // Row existence only; no sensitive value is read for this list.
                    var missing = new List<string>();
                    if (!await db.EmployeeBankAccounts.AnyAsync(b => b.EmployeeId == id && b.DeletedAt == null, cancellationToken)) missing.Add(Loc.T("Bank account"));
                    if (!await db.EmployeeStatutoryProfiles.AnyAsync(s => s.EmployeeId == id && s.DeletedAt == null, cancellationToken)) missing.Add(Loc.T("Statutory numbers"));
                    if (!await db.EmployeeEmergencyContacts.AnyAsync(c => c.EmployeeId == id, cancellationToken)) missing.Add(Loc.T("Emergency contact"));
                    MissingRecords = missing;
                }
            }
            if (SelectedMode == "details")
            {
                var loadedSalaries = await LoadProfileAsync(SelectedEmployee, cancellationToken);
                await LoadSalaryMismatchAsync(SelectedEmployee, loadedSalaries, cancellationToken);
                LoginAccount = await LoadLoginAccountAsync(SelectedEmployee.Id, cancellationToken);
                if (LoginAccount is null && !IsTeamScope && CanManageLoginAccounts && existingLogins is not null)
                    LoginCreation = await existingLogins.OptionsAsync(SelectedEmployee.Id, User, cancellationToken);
            }
        }
        else
        {
            SelectedMode = string.Empty;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(
        string roleDashboard,
        string? scope,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null) return accessResult;
        // Creating employees moved to the Add Employee page; this handler only edits.
        if (!Input.Id.HasValue) return BadRequest();
        if (IsTeamScope || !CanEdit) return Forbid();

        RuntimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        _pageSize = PageSize is int size && PageSizeOptions.Contains(size) ? size : RuntimeParameters.DefaultPageSize;
        NormalizeInput();
        // GET-only directory filters are not part of the employee edit payload.
        ModelState.Remove(nameof(Status));
        ModelState.Remove(nameof(PageSize));
        // Generated/HR-controlled values are never trusted from hidden or read-only inputs.
        ModelState.Remove("Input.EmployeeNo");
        ModelState.Remove("Input.JobGradeId");
        foreach (var field in new[] { "BranchId", "DepartmentId", "PositionId", "DateOfJoining", "SuperiorId" })
            ModelState.Remove("Input." + field);
        try
        {
            if (!ModelState.IsValid) throw new EmployeeRuleException(Loc.T("Review the highlighted fields."));
            var employee = await lifecycle.TransactionAsync(async () =>
            {
                var now = DateTimeOffset.UtcNow;
                var status = await lifecycle.ValidateReferenceAsync(Input.StatusId, "EMPLOYMENT_STATUS", cancellationToken);
                await lifecycle.ValidateReferenceAsync(Input.EmploymentTypeId, "EMPLOYMENT_TYPE", cancellationToken);
                if (status.ValueCode is not ("PROBATION" or "CONFIRMED"))
                    throw new EmployeeRuleException(Loc.T("Use Exit or Reactivate to change notice or ended employment."));
                var e = await lifecycle.EmployeeAsync(Input.Id!.Value, Input.RowVersion ?? "", cancellationToken);
                var oldStatus = await db.ReferenceValues.Where(r => r.Id == e.StatusId).Select(r => r.ValueCode).SingleOrDefaultAsync(cancellationToken);
                if (!e.IsActive || oldStatus == "NOTICE") throw new EmployeeRuleException(Loc.T("Use the Reactivate action before editing this employee."));
                if (oldStatus == "CONFIRMED" && status.ValueCode == "PROBATION") throw new EmployeeRuleException(Loc.T("Confirmed employment cannot return to probation through Edit."));
                var changeType = await lifecycle.ReferenceAsync("EMPLOYEE_CHANGE_TYPE", "EMPLOYMENT_UPDATE", cancellationToken);
                var changes = new List<AuditChange>();
                void Track(string field, object? oldValue, object? newValue)
                {
                    var before = Convert.ToString(oldValue, System.Globalization.CultureInfo.InvariantCulture);
                    var after = Convert.ToString(newValue, System.Globalization.CultureInfo.InvariantCulture);
                    if (before == after) return;
                    db.EmployeeChangeHistories.Add(new EmployeeChangeHistory {
                        EmployeeId = e.Id, ChangeTypeId = changeType, FieldName = field, OldValue = before,
                        NewValue = after, ChangedBy = CurrentUserId(), ChangedAt = now });
                    changes.Add(new AuditChange
                    {
                        Field = field,
                        OldValue = field == "status_id" ? oldStatus : oldValue,
                        NewValue = field == "status_id" ? status.ValueCode : newValue
                    });
                }
                if (!EmployeeFieldValidation.IsValidPersonName(Input.FullName))
                    throw new EmployeeRuleException(Loc.T("Enter a valid full name using letters and Malaysian name punctuation only."));
                if (Input.PreferredName != null && !EmployeeFieldValidation.IsValidPersonName(Input.PreferredName))
                    throw new EmployeeRuleException(Loc.T("Enter a valid preferred name using letters and Malaysian name punctuation only."));
                if (Input.ConfirmationDate.HasValue && (Input.ConfirmationDate < e.DateOfJoining || Input.ConfirmationDate > _today))
                    throw new EmployeeRuleException(Loc.T("Confirmation date must be between hire date and today."));
                if (status.ValueCode == "CONFIRMED" && !Input.ConfirmationDate.HasValue)
                    throw new EmployeeRuleException(Loc.T("Enter the confirmation date for confirmed employment."));
                if (status.ValueCode == "PROBATION" && (!Input.ProbationEndDate.HasValue || Input.ProbationEndDate < e.DateOfJoining))
                    throw new EmployeeRuleException(Loc.T("Enter a probation end date on or after the hire date."));
                // Keep the lifecycle dates internally consistent. A confirmed employee no
                // longer has an active probation end date; a probationary employee cannot
                // retain a previous confirmation date.
                if (status.ValueCode == "CONFIRMED") Input.ProbationEndDate = null;
                else Input.ConfirmationDate = null;
                Track("full_name", e.FullName, Input.FullName); Track("preferred_name", e.PreferredName, Input.PreferredName);
                Track("employment_type_id", e.EmploymentTypeId, Input.EmploymentTypeId); Track("status_id", e.StatusId, Input.StatusId);
                Track("confirmation_date", e.ConfirmationDate, Input.ConfirmationDate); Track("probation_end_date", e.ProbationEndDate, Input.ProbationEndDate);
                e.FullName = Input.FullName; e.PreferredName = Input.PreferredName; e.EmploymentTypeId = Input.EmploymentTypeId;
                e.StatusId = status.Id; e.IsActive = EmployeeLifecycleService.ActiveStatus(status.ValueCode);
                e.ConfirmationDate = Input.ConfirmationDate; e.ProbationEndDate = Input.ProbationEndDate; lifecycle.Touch(e);
                await db.SaveChangesAsync(cancellationToken);
                if (changes.Count > 0)
                    audit.Record("Employee", AuditAction.Update, e.Id,
                        "Employee information updated.", new { companyId = _companyId, changes });
                return e;
            }, cancellationToken);
            if (courseAccess is not null && employee.IsActive)
            {
                await courseAccess.AutoEnrollEmployeeAsync(employee.Id, employee.CompanyId, cancellationToken);
            }
            SuccessMessage = Loc.T("{0} was updated.", employee.FullName);
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateConcurrencyException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError(string.Empty, ex is EmployeeRuleException ? ex.Message : Loc.T("The record changed or conflicts with existing data. Refresh and try again."));
            SelectedMode = "edit";
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            SelectedEmployee = await FindRowAsync(Input.Id, cancellationToken);
            if (SelectedEmployee is { } selected)
                await LoadAssignmentSummaryAsync(selected, cancellationToken);
            return Page();
        }
        if (InPopup)
        {
            PopupDestination = Url.Page("/Dashboard/EmployeeList", DirectoryRoutes());
            if (PopupDestination is not null) return Page();
        }
        return RedirectToDirectory(roleDashboard, scope);
    }

    public async Task<IActionResult> OnPostCreateLoginAsync(string roleDashboard, string? scope, long id, CancellationToken cancellationToken)
    {
        var denied = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (denied is not null) return denied;
        if (IsTeamScope || !CanManageLoginAccounts || existingLogins is null
            || !await existingLogins.CanCreateAsync(User, cancellationToken)) return Forbid();
        if (await FindRowAsync(id, cancellationToken) is null) return NotFound();
        // This action has its own input; the separate employee-edit form is not being submitted.
        foreach (var key in ModelState.Keys.Where(k => k == nameof(Input) || k.StartsWith("Input.", StringComparison.Ordinal)).ToArray()) ModelState.Remove(key);
        try
        {
            var result = await existingLogins.CreateAsync(id, CreateLogin, User, cancellationToken);
            LoginUpdatedInPopup = InPopup;
            SuccessMessage = Loc.T("Login account created for {0} in group {1}.", result.Email, result.GroupName)
                + (result.Setup == SetupLinkResult.Sent ? " " + Loc.T("A password setup link, valid for 48 hours, was sent to that address.") : string.Empty);
            if (result.Setup != SetupLinkResult.Sent)
                WarningMessage = Loc.T("The account was created, but the setup email was not sent. Do not create another account. Use Resend setup link below after checking email delivery; the employee cannot sign in before setting their password.");
            return RedirectToLoginCard(id);
        }
        catch (LoginCreationRuleException ex)
        {
            ModelState.AddModelError(ex.Field, ex.Message);
            var rendered = await OnGetAsync(roleDashboard, scope, "details", id, cancellationToken);
            LoginCreationOpen = true;
            return rendered;
        }
    }

    public async Task<IActionResult> OnPostSetLoginStateAsync(
        string roleDashboard,
        string? scope,
        long id,
        bool enabled,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (IsTeamScope || !CanManageLoginAccounts) return Forbid();
        try
        {
            await accountAdministration.SetEnabledAsync(id, enabled, User, cancellationToken);
            LoginUpdatedInPopup = InPopup;
            SuccessMessage = enabled ? Loc.T("The login account is active and unlocked.") : Loc.T("The login account is disabled.");
        }
        catch (EmployeeRuleException exception)
        {
            ErrorMessage = exception.Message;
        }
        return RedirectToLoginCard(id);
    }

    public async Task<IActionResult> OnPostResendSetupLinkAsync(
        string roleDashboard,
        string? scope,
        long id,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (!CanResendSetupLink) return Forbid();
        try
        {
            var result = await accountAdministration.ResendSetupLinkAsync(id, cancellationToken);
            if (result == SetupLinkResult.Sent) SuccessMessage = Loc.T("A new password setup link (valid for 48 hours) was emailed to the login email.");
            else ErrorMessage = Loc.T("The setup email could not be sent. Check the email settings and try again.");
        }
        catch (EmployeeRuleException exception)
        {
            ErrorMessage = exception.Message;
        }
        return RedirectToLoginCard(id);
    }

    public async Task<IActionResult> OnPostUnlockLoginAsync(
        string roleDashboard,
        string? scope,
        long id,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (IsTeamScope || !CanManageLoginAccounts) return Forbid();
        try
        {
            await accountAdministration.UnlockAsync(id, User, cancellationToken);
            LoginUpdatedInPopup = InPopup;
            SuccessMessage = Loc.T("The login account is unlocked.");
        }
        catch (EmployeeRuleException exception)
        {
            ErrorMessage = exception.Message;
        }
        return RedirectToLoginCard(id);
    }

    private IActionResult RedirectToLoginCard(long id)
    {
        var routes = DirectoryRoutes();
        if (InPopup) routes["popup"] = "1";
        routes["mode"] = "details";
        routes["id"] = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return RedirectToPage("/Dashboard/EmployeeList", null, routes, "employee-login");
    }

    public async Task<IActionResult> OnPostResolveLegacyStatusAsync(
        string roleDashboard,
        string? scope,
        long id,
        string rowVersion,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (!CanReviewIntegrityIssues || !CanEdit || IsTeamScope) return Forbid();

        try
        {
            var employee = await lifecycle.ConfirmLegacyStatusAsync(id, rowVersion, cancellationToken);
            SuccessMessage = Loc.T("{0}'s employment status is now Confirmed.", employee.FullName);
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateConcurrencyException or DbUpdateException)
        {
            ErrorMessage = ex is EmployeeRuleException
                ? ex.Message
                : Loc.T("The employee record changed while you were reviewing it. Refresh and try again.");
        }
        return RedirectToDirectory(roleDashboard, scope);
    }

    // Gives the employee one of the general shifts (not tied to a department or an employee),
    // or removes it again when no shift is chosen.
    public async Task<IActionResult> OnPostAssignShiftAsync(
        string roleDashboard,
        string? scope,
        long id,
        long? shiftId,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (!CanAssignShift || IsTeamScope) return Forbid();

        var result = shiftId is > 0
            ? await shiftAssignments.AssignAsync(_companyId, id, shiftId.Value, cancellationToken)
            : await shiftAssignments.UnassignAsync(_companyId, id, cancellationToken);
        if (result.Success) SuccessMessage = result.Message;
        else ErrorMessage = result.Message;
        return RedirectToDirectory(roleDashboard, scope);
    }

    public async Task<IActionResult> OnGetExportPdfAsync(
        string roleDashboard,
        string? scope,
        CancellationToken cancellationToken)
    {
        // The PDF uses a WinAnsi (Latin) font, so the export stays in English whatever the interface language.
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(AppCultures.Default);
        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (!CanExport) return Forbid();

        RuntimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        var company = await db.Companies.AsNoTracking()
            .Where(value => value.Id == _companyId && value.DeletedAt == null)
            .Select(value => new { value.CompanyCode, value.CompanyName })
            .SingleOrDefaultAsync(cancellationToken);
        if (company is null) return NotFound();

        var query = ApplyFilters(ScopedEmployees());
        var rows = await ProjectRows(query.OrderBy(value => value.FullName).ThenBy(value => value.EmployeeNo))
            .ToListAsync(cancellationToken);
        var generatedAt = DateTimeOffset.Now;
        var scopeLabel = IsTeamScope ? Loc.T("My direct reports") : Loc.T("Company employee directory");
        var filterLabel = BuildExportFilterLabel();

        var pdfRows = rows.Select(employee => new EmployeeDirectoryPdfRow(
            employee.EmployeeNo,
            employee.FullName,
            employee.EmailLabel,
            employee.DepartmentName,
            employee.BranchName,
            employee.PositionTitle,
            $"{employee.JobGradeName} ({employee.JobGradeCode})",
            employee.EmploymentTypeName,
            RuntimeParameters.FormatDate(employee.DateOfJoining),
            employee.EmploymentStatusName,
            employee.IsActive)).ToList();
        var pdf = EmployeeDirectoryPdfExporter.Build(new EmployeeDirectoryPdfRequest(
            company.CompanyCode,
            company.CompanyName,
            RuntimeParameters.SystemName,
            scopeLabel,
            filterLabel,
            RuntimeParameters.FormatDateTime(generatedAt),
            pdfRows));

        var filenamePrefix = IsTeamScope ? "my-team" : "employee-directory";
        var companyCode = SanitizeFilename(company.CompanyCode);
        var filename = $"{filenamePrefix}-{companyCode}-{generatedAt:yyyyMMdd}.pdf";
        return File(pdf, "application/pdf", filename);
    }

    private string BuildExportFilterLabel()
    {
        var filters = new List<string>();
        filters.Add(DirectoryViewLabel);
        if (EmployeeDirectoryFilters.NormalizeLogin(LoginAccess) != "all") filters.Add(Loc.T("Login: {0}", LoginAccessLabel));
        if (ConfirmationDue) filters.Add(Loc.T("Confirmation due"));
        if (!string.IsNullOrWhiteSpace(Search)) filters.Add(Loc.T("Search: {0}", Search.Trim()));
        if (!string.Equals(Status, "all", StringComparison.OrdinalIgnoreCase)) filters.Add(Loc.T("Status: {0}", Status));
        if (BranchFilter.HasValue) filters.Add(Loc.T("Branch filter applied"));
        if (DepartmentFilter.HasValue) filters.Add(Loc.T("Department filter applied"));
        if (PositionFilter.HasValue) filters.Add(Loc.T("Position filter applied"));
        if (JobGradeFilter.HasValue) filters.Add(Loc.T("Job grade filter applied"));
        if (EmploymentTypeFilter.HasValue) filters.Add(Loc.T("Employment type filter applied"));
        return filters.Count == 0 ? Loc.T("Filters: All employees") : Loc.T("Filters: {0}", string.Join(" · ", filters));
    }

    private static string SanitizeFilename(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(value.Where(character => !invalid.Contains(character)).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "company" : safe.ToLowerInvariant();
    }

    private async Task<IActionResult?> ValidateAccessAsync(string roleDashboard, string? scope, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store, private";
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken)) ?? catalog.FindByRoleCode(roleCode)!;
        if (Definition is null) return Forbid();
        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard = Definition.Slug, scope,
                mode = Request.Query["mode"].ToString(), id = Request.Query["id"].ToString(), Search, Status, DirectoryView, LoginAccess,
                BranchFilter, DepartmentFilter, PositionFilter, JobGradeFilter, EmploymentTypeFilter, ConfirmationDue, PageNumber });

        IsTeamScope = string.Equals(scope, "team", StringComparison.OrdinalIgnoreCase);
        var moduleSlug = IsTeamScope ? "team-employee-list" : "employee-list";
        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(User, moduleSlug, cancellationToken);
            if (access is null) return Forbid();
            CanCreate = access.CanCreate && !IsTeamScope;
            CanEdit = access.CanEdit && !IsTeamScope;
            CanExport = access.CanExport;
            CanViewSensitive = access.CanViewSensitive && !IsTeamScope
                && access.DataScope is ModuleSetupConstants.DataScopeCompany or ModuleSetupConstants.DataScopeOrganization;
        }
        else
        {
            if (IsTeamScope)
            {
                if (roleCode != "MANAGER_SUPERVISOR") return Forbid();
                CanExport = true;
            }
            else
            {
                if (roleCode is not ("SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER")) return Forbid();
                CanCreate = CanEdit = roleCode is "SUPER_ADMIN" or "HR_MANAGER";
                CanExport = true;
            }
        }

        var companyId = User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();
        _companyId = companyId.Value;
        _today = await lifecycle.TodayAsync(cancellationToken);
        if (IsTeamScope)
        {
            _managerEmployeeId = CurrentEmployeeId();
            if (!_managerEmployeeId.HasValue) return Forbid();
        }
        CanAddEmployee = !IsTeamScope && (await addEmployeeAccess.ResolveAsync(User, cancellationToken)).Allowed;
        CanEditPhoto = !IsTeamScope && await ProfileImageService.MayManageEmployeePhotoAsync(navigation, User, cancellationToken);
        CanManageLoginAccounts = !IsTeamScope && await accountAdministration.CanManageAsync(User, cancellationToken);
        CanReviewIntegrityIssues = !IsTeamScope && (CanManageLoginAccounts || CanEdit);

        CanChangeAssignment = (await navigation.GetModuleAccessAsync(User, RetiredModuleSlugs.EmploymentManagementSlug, cancellationToken))?.CanEdit == true;
        CanExit = (await navigation.GetModuleAccessAsync(User, RetiredModuleSlugs.EmployeeExitSlug, cancellationToken))?.CanEdit == true;
        CanAssignShift = !IsTeamScope
            && ((await navigation.GetModuleAccessAsync(User, "department-shifts", cancellationToken))?.CanEdit == true
                || (!navigation.IsDatabaseDriven && roleCode is "SUPER_ADMIN" or "HR_MANAGER"));
        AccessLabel = IsTeamScope ? Loc.T("Direct reports / View") : CanCreate || CanEdit ? Loc.T("View / Manage") : Loc.T("Technical support / View");
        return null;
    }

    private IQueryable<Employee> ScopedEmployees(bool tracked = false)
    {
        var query = tracked ? db.Employees.AsQueryable() : db.Employees.AsNoTracking();
        query = query.Where(value => value.CompanyId == _companyId && value.DeletedAt == null);
        // This directory is direct reports only; recursive downline access belongs to other workflows.
        if (IsTeamScope) query = query.Where(value => value.SuperiorId == _managerEmployeeId && value.Id != _managerEmployeeId);
        return query;
    }

    private IQueryable<Employee> ApplyFilters(IQueryable<Employee> query)
    {
        // Older bookmarked activity filters keep their original scope until a view is explicitly chosen.
        if (!Request.Query.ContainsKey(nameof(DirectoryView)) && Status is "active" or "inactive") DirectoryView = "all";
        DirectoryView = EmployeeDirectoryFilters.NormalizeView(DirectoryView);
        LoginAccess = EmployeeDirectoryFilters.NormalizeLogin(LoginAccess);
        query = EmployeeDirectoryFilters.ApplyLogin(EmployeeDirectoryFilters.ApplyView(query, DirectoryView, _today), db.Users, LoginAccess);
        var search = Search?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search}%";
            query = query.Where(value =>
                (value.EmployeeNo != null && EF.Functions.Like(value.EmployeeNo, pattern))
                || (value.FullName != null && EF.Functions.Like(value.FullName, pattern))
                || (value.PreferredName != null && EF.Functions.Like(value.PreferredName, pattern))
                || db.Users.Any(user => user.EmployeeId == value.Id && user.DeletedAt == null && EF.Functions.Like(user.Email, pattern)));
        }

        if (string.Equals(Status, "active", StringComparison.OrdinalIgnoreCase)) query = query.Where(value => value.IsActive);
        else if (string.Equals(Status, "inactive", StringComparison.OrdinalIgnoreCase)) query = query.Where(value => !value.IsActive);
        else Status = "all";
        if (BranchFilter.HasValue) query = query.Where(value => value.BranchId == BranchFilter);
        if (DepartmentFilter.HasValue) query = query.Where(value => value.DepartmentId == DepartmentFilter);
        if (PositionFilter.HasValue) query = query.Where(value => value.PositionId == PositionFilter);
        if (JobGradeFilter.HasValue) query = query.Where(value => value.JobGradeId == JobGradeFilter);
        if (EmploymentTypeFilter.HasValue) query = query.Where(value => value.EmploymentTypeId == EmploymentTypeFilter);
        if (ConfirmationDue) query = query.Where(e => e.IsActive && e.EmploymentStatus != null && e.EmploymentStatus.ValueCode == "PROBATION" && e.ProbationEndDate <= _today);
        return query;
    }

    private IQueryable<EmployeeDirectoryRow> ProjectRows(IQueryable<Employee> query) =>
        query.Select(value => new EmployeeDirectoryRow
        {
            Id = value.Id,
            EmployeeNo = value.EmployeeNo ?? "—",
            FullName = value.FullName ?? Loc.T("Unnamed employee"),
            PreferredName = value.PreferredName,
            PhotoUrl = value.PhotoUrl,
            BranchName = value.Branch.SiteName,
            BranchId = value.BranchId,
            DepartmentName = value.Department.DepartmentName,
            DepartmentId = value.DepartmentId,
            PositionTitle = value.Position.PositionTitle,
            PositionId = value.PositionId,
            JobGradeName = value.JobGrade.GradeName,
            JobGradeCode = value.JobGrade.GradeCode,
            JobGradeId = value.JobGradeId,
            EmploymentTypeName = value.EmploymentType != null ? value.EmploymentType.ValueName : Loc.T("Not assigned"),
            EmploymentTypeId = value.EmploymentTypeId,
            EmploymentStatusName = value.EmploymentStatus != null ? value.EmploymentStatus.ValueName : (value.IsActive ? Loc.T("Currently employed") : Loc.T("Inactive")),
            EmploymentStatusCode = value.EmploymentStatus != null ? value.EmploymentStatus.ValueCode : null,
            CanReactivate = !value.IsActive || (value.EmploymentStatus != null && value.EmploymentStatus.ValueCode == "NOTICE"),
            StatusId = value.StatusId,
            SuperiorId = value.SuperiorId,
            DateOfJoining = value.DateOfJoining,
            ConfirmationDate = value.ConfirmationDate,
            ProbationEndDate = value.ProbationEndDate,
            IsActive = value.IsActive,
            WorkEmail = db.Users.Where(user => user.EmployeeId == value.Id && user.DeletedAt == null)
                .OrderByDescending(user => user.IsActive).ThenBy(user => user.Id).Select(user => user.Email).FirstOrDefault(),
            LoginAccountActive = db.Users.Where(user => user.EmployeeId == value.Id && user.DeletedAt == null)
                .OrderByDescending(user => user.IsActive).ThenBy(user => user.Id).Select(user => (bool?)user.IsActive).FirstOrDefault(),
            LoginAccountLocked = db.Users.Where(user => user.EmployeeId == value.Id && user.DeletedAt == null)
                .OrderByDescending(user => user.IsActive).ThenBy(user => user.Id).Select(user => user.LockedAt != null).FirstOrDefault(),
            LoginAccountArchived = !db.Users.Any(user => user.EmployeeId == value.Id && user.DeletedAt == null)
                && db.Users.Any(user => user.EmployeeId == value.Id && user.DeletedAt != null),
            RowVersion = value.RowVersion
        });

    private async Task LoadListAsync(CancellationToken cancellationToken)
    {
        if (CanReviewIntegrityIssues)
        {
            IntegrityIssues = await db.Database.SqlQuery<EmployeeIntegrityIssue>($"""
                SELECT e.id AS EmployeeId,
                       COALESCE(e.employee_no, N'—') AS EmployeeNo,
                       COALESCE(e.full_name, N'Unnamed employee') AS FullName,
                       i.issue_code AS IssueCode,
                       i.issue AS Message,
                       COALESCE(s.value_code, N'') AS StatusCode,
                       e.is_active AS IsActive,
                       e.confirmation_date AS ConfirmationDate,
                       e.row_version AS RowVersion
                FROM dbo.hrms_employee_integrity_issues i
                JOIN dbo.employees e ON e.id = i.employee_id
                LEFT JOIN dbo.reference_values s ON s.id = e.status_id
                WHERE i.company_id = {_companyId}
                ORDER BY i.issue_code, e.employee_no
                """).ToListAsync(cancellationToken);
        }
        var all = ScopedEmployees();
        var counts = await EmployeeDirectoryFilters.CountViewsAsync(all, _today, cancellationToken);
        TotalEmployees = counts.Total;
        CurrentEmployeeCount = counts.Current;
        ActiveEmployees = counts.Active;
        NewJoiners = counts.NewJoiners;

        var filtered = ApplyFilters(all);
        FilteredCount = await filtered.CountAsync(cancellationToken);
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        Employees = await ProjectRows(filtered
                .OrderBy(value => value.FullName)
                .ThenBy(value => value.EmployeeNo)
                .Skip((PageNumber - 1) * _pageSize)
                .Take(_pageSize))
            .ToListAsync(cancellationToken);

        // Shift column / "Assign shift" action of the row menu.
        EmployeeShifts = await shiftAssignments.GetEmployeeShiftsAsync(
            _companyId, Employees.Select(value => value.Id).ToList(), cancellationToken);
        if (CanAssignShift)
            AssignableShifts = await shiftAssignments.GetAssignableShiftsAsync(_companyId, cancellationToken);
    }

    public sealed record DirectoryOption(string Kind, long Id, string Label, int Order, string Code);

    private async Task LoadReferenceDataAsync(CancellationToken cancellationToken)
    {
        var branches = db.BranchSites.AsNoTracking()
            .Where(row => row.CompanyId == _companyId && row.DeletedAt == null)
            .Select(row => new { Kind = "branch", row.Id, Label = row.SiteName, Order = 0, Code = "" });
        var departments = db.Departments.AsNoTracking()
            .Where(row => row.CompanyId == _companyId && row.DeletedAt == null)
            .Select(row => new { Kind = "department", row.Id, Label = row.DepartmentName, Order = 0, Code = "" });
        var positions = db.Positions.AsNoTracking()
            .Where(row => row.CompanyId == _companyId && row.DeletedAt == null)
            .Select(row => new { Kind = "position", row.Id, Label = row.PositionTitle, Order = 0, Code = "" });
        var grades = db.CompanyJobGrades.AsNoTracking()
            .Where(row => row.CompanyId == _companyId && row.DeletedAt == null)
            .Select(row => row.JobGrade).Where(row => row.DeletedAt == null)
            .Select(row => new { Kind = "grade", row.Id, Label = row.GradeName, Order = row.GradeLevel, Code = "" })
            .Distinct();
        var employment = db.ReferenceValues.AsNoTracking()
            .Where(row => row.DeletedAt == null && row.IsActive
                && (row.CompanyId == null || row.CompanyId == _companyId)
                && (row.ReferenceType.TypeCode == "EMPLOYMENT_TYPE" || row.ReferenceType.TypeCode == "EMPLOYMENT_STATUS"))
            .Select(row => new { Kind = row.ReferenceType.TypeCode, row.Id, Label = row.ValueName, Order = row.SortOrder, Code = row.ValueCode });

        var options = (await branches.Concat(departments).Concat(positions).Concat(grades).Concat(employment)
            .OrderBy(row => row.Order).ThenBy(row => row.Label)
            .Select(row => new DirectoryOption(row.Kind, row.Id, row.Label, row.Order, row.Code))
            .ToListAsync(cancellationToken))
            .ToLookup(row => row.Kind);

        Branches = options["branch"].ToList();
        Departments = options["department"].ToList();
        Positions = options["position"].ToList();
        JobGrades = options["grade"].ToList();
        EmploymentTypes = options["EMPLOYMENT_TYPE"].ToList();
        EmploymentStatuses = options["EMPLOYMENT_STATUS"].ToList();
    }

    private async Task LoadSalaryMismatchAsync(EmployeeDirectoryRow employee, IReadOnlyList<EmployeeSalaryHistory>? loadedSalaries, CancellationToken cancellationToken)
    {
        if (!ShowSensitiveCards || !employee.IsActive) return;
        CanAssignSalary = await PayrollPageAccess.HasAsync(
            navigation, User, "bonus", a => a.CanApprove, cancellationToken, "SUPER_ADMIN", "HR_MANAGER");
        if (!CanAssignSalary) return;

        var band = await db.CompanyJobGrades.AsNoTracking()
            .Where(g => g.CompanyId == _companyId && g.JobGradeId == employee.JobGradeId && g.IsActive && g.DeletedAt == null)
            .Select(g => new { g.MinimumSalary, g.MaximumSalary })
            .FirstOrDefaultAsync(cancellationToken);
        if (band is null) return;

        var today = DateOnly.FromDateTime(DateTime.Today);
        var salaries = loadedSalaries ?? await db.Set<EmployeeSalaryHistory>().AsNoTracking()
            .Where(h => h.EmployeeId == employee.Id)
            .OrderByDescending(h => h.EffectiveFrom)
            .ToListAsync(cancellationToken);
        var current = salaries.FirstOrDefault(h => h.EffectiveFrom <= today && (h.EffectiveTo == null || h.EffectiveTo >= today));
        var scheduled = salaries.FirstOrDefault(h => h.EffectiveFrom > today);

        bool FitsBand(decimal amount) => amount >= band.MinimumSalary && amount <= band.MaximumSalary;
        if (scheduled is not null && FitsBand(scheduled.BasicSalary)) return;

        string? title = null;
        string? detail = null;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var bandText = $"RM {band.MinimumSalary.ToString("N2", inv)} – RM {band.MaximumSalary.ToString("N2", inv)}";
        if (current is null)
        {
            title = Loc.T("No basic salary on record for {0}", employee.JobGradeCode);
            detail = Loc.T("Grade {0} salary band is {1}. Assign a basic salary in Reward Assignments to resolve.", employee.JobGradeCode, bandText);
        }
        else if (current.BasicSalary < band.MinimumSalary)
        {
            title = Loc.T("Basic salary is below {0} minimum", employee.JobGradeCode);
            detail = Loc.T("Current basic salary (RM {0}) is below the {1} salary band ({2}). Update the employee's salary in Reward Assignments.", current.BasicSalary.ToString("N2", inv), employee.JobGradeCode, bandText);
        }
        else if (current.BasicSalary > band.MaximumSalary)
        {
            title = Loc.T("Basic salary exceeds {0} maximum", employee.JobGradeCode);
            detail = Loc.T("Current basic salary (RM {0}) exceeds the {1} salary band ({2}). Update the employee's salary in Reward Assignments.", current.BasicSalary.ToString("N2", inv), employee.JobGradeCode, bandText);
        }

        if (title is null || detail is null) return;

        var effectiveDate = AssignmentHistory.FirstOrDefault(h => h.To is null)?.From ?? today;
        if (effectiveDate < today) effectiveDate = today;
        var assignUrl = Url.Page("/Payroll/RewardAssignment", new
        {
            openSalary = true,
            employeeId = employee.Id,
            effectiveDate = effectiveDate.ToString("yyyy-MM-dd"),
            reason = $"Salary adjustment for {employee.PositionTitle} ({employee.JobGradeCode})"
        });
        if (!string.IsNullOrWhiteSpace(assignUrl))
            SalaryMismatchAlert = new SalaryBandAlert(title, detail, assignUrl);
    }

    private async Task LoadAssignmentSummaryAsync(EmployeeDirectoryRow employee, CancellationToken cancellationToken)
    {
        AssignmentHistory = await (from h in db.EmployeeAssignmentHistories.AsNoTracking()
            join b in db.BranchSites on h.BranchId equals b.Id
            join d in db.Departments on h.DepartmentId equals d.Id
            join p in db.Positions on h.PositionId equals p.Id
            join g in db.JobGrades on h.JobGradeId equals g.Id
            where h.EmployeeId == employee.Id && h.CompanyId == _companyId && h.DeletedAt == null
            orderby h.EffectiveFrom descending, h.Id descending
            select new AssignmentHistoryRow(h.EffectiveFrom, h.EffectiveTo, b.SiteName, d.DepartmentName, p.PositionTitle, g.GradeCode, h.Remarks)).ToListAsync(cancellationToken);
        if (employee.SuperiorId is { } superiorId)
            SuperiorName = await db.Employees.AsNoTracking()
                .Where(e => e.Id == superiorId && e.CompanyId == _companyId && e.DeletedAt == null)
                .Select(e => e.EmployeeNo + " · " + e.FullName).SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Loads every profile section for the details view. The employee was already found
    /// through <see cref="ScopedEmployees"/>, so it belongs to the session company (and to
    /// the manager's team in team scope). Team scope gets employment and assignment
    /// history only, exactly as before; sensitive sections also need View sensitive.
    /// Loading keeps ciphertext unchanged; reveal authorization is performed separately.
    /// </summary>
    private async Task<List<EmployeeSalaryHistory>> LoadProfileAsync(EmployeeDirectoryRow employee, CancellationToken cancellationToken)
    {
        var id = employee.Id;
        var salary = new List<EmployeeSalaryHistory>();
        if (!ShowProfileCards) return salary;

        PersonalProfile = await db.EmployeePersonalProfiles.AsNoTracking()
            .Where(p => p.EmployeeId == id && p.DeletedAt == null).OrderByDescending(p => p.Id).FirstOrDefaultAsync(cancellationToken);
        ContactDetail = await db.EmployeeContactDetails.AsNoTracking()
            .Where(c => c.EmployeeId == id && c.DeletedAt == null).OrderByDescending(c => c.Id).FirstOrDefaultAsync(cancellationToken);
        EmergencyContacts = await db.EmployeeEmergencyContacts.AsNoTracking()
            .Where(c => c.EmployeeId == id).OrderByDescending(c => c.IsPrimary).ThenBy(c => c.ContactName).ToListAsync(cancellationToken);
        Dependants = await db.EmployeeDependents.AsNoTracking()
            .Where(d => d.EmployeeId == id && d.DeletedAt == null).OrderBy(d => d.FullName).ToListAsync(cancellationToken);
        var documents = await db.EmployeeDocuments.AsNoTracking()
            .Where(d => d.EmployeeId == id && d.DeletedAt == null).OrderByDescending(d => d.CreatedAt).ToListAsync(cancellationToken);

        if (ShowSensitiveCards)
        {
            BankAccounts = await db.EmployeeBankAccounts.AsNoTracking()
                .Where(b => b.EmployeeId == id && b.DeletedAt == null).OrderByDescending(b => b.IsPrimary).ThenByDescending(b => b.ValidFrom).ToListAsync(cancellationToken);
            StatutoryProfile = await db.EmployeeStatutoryProfiles.AsNoTracking()
                .Where(s => s.EmployeeId == id && s.DeletedAt == null).OrderByDescending(s => s.Id).FirstOrDefaultAsync(cancellationToken);
            salary = await db.Set<EmployeeSalaryHistory>().AsNoTracking()
                .Where(s => s.EmployeeId == id).OrderByDescending(s => s.EffectiveFrom).ToListAsync(cancellationToken);
            Languages = await db.Set<EmployeeLanguage>().AsNoTracking()
                .Where(l => l.EmployeeId == id && l.DeletedAt == null).OrderBy(l => l.Language).ToListAsync(cancellationToken);
            ProfessionalMemberships = await db.Set<EmployeeProfessionalMembership>().AsNoTracking()
                .Where(m => m.EmployeeId == id && m.DeletedAt == null).OrderBy(m => m.Institution).ToListAsync(cancellationToken);
            ConflictsOfInterest = await db.Set<EmployeeConflictOfInterest>().AsNoTracking()
                .Where(c => c.EmployeeId == id && c.DeletedAt == null).OrderBy(c => c.DeclarationType).ThenBy(c => c.PersonOrEntityName).ToListAsync(cancellationToken);
        }

        // One lookup for every reference value used by the cards, limited to global and
        // session-company values.
        var referenceIds = new List<long?>
        {
            PersonalProfile?.GenderId, PersonalProfile?.RaceId, PersonalProfile?.ReligionId,
            PersonalProfile?.NationalityId, PersonalProfile?.MaritalStatusId, StatutoryProfile?.TaxResidencyId
        };
        referenceIds.AddRange(EmergencyContacts.Select(c => c.RelationshipId));
        referenceIds.AddRange(Dependants.Select(d => d.RelationshipId));
        referenceIds.AddRange(BankAccounts.Select(b => b.BankNameId));
        referenceIds.AddRange(documents.SelectMany(d => new[] { d.DocumentTypeId, d.VerificationStatusId }));
        referenceIds.AddRange(salary.SelectMany(s => new long?[] { s.SalaryTypeId, s.SalaryChangeReasonId }));
        var wanted = referenceIds.Where(value => value.HasValue).Select(value => value!.Value).Distinct().ToList();
        if (wanted.Count > 0)
        {
            var names = await db.ReferenceValues.AsNoTracking()
                .Where(r => wanted.Contains(r.Id) && (r.CompanyId == null || r.CompanyId == _companyId))
                .Select(r => new { r.Id, r.ValueName }).ToListAsync(cancellationToken);
            foreach (var name in names) _referenceNames[name.Id] = name.ValueName;
        }

        Documents = documents.Select(d => new EmployeeDocumentRow(DocumentName(d), ReferenceName(d.DocumentTypeId, Loc.T("Employee document")),
            d.IssueDate, d.ExpiryDate, ReferenceName(d.VerificationStatusId, Loc.T("Not verified")), d.CreatedAt)).ToList();
        SalaryHistory = salary.Select(s => new SalaryHistoryRow(s.EffectiveFrom, s.EffectiveTo, s.BasicSalary, s.CurrencyCode,
            ReferenceName(s.SalaryTypeId, Loc.T("Salary")), s.SalaryChangeReasonId.HasValue ? ReferenceName(s.SalaryChangeReasonId) : null)).ToList();
        return salary;
    }

    /// <summary>
    /// The employee's login (Part B card): email, active flag, forced-password-change state,
    /// last password change, last sign-in and the primary user group. Only called for an
    /// employee already resolved in the session company. The primary group follows the same
    /// rule as sign-in (valid today, active group, primary first, then by name).
    /// Read-only: no password data is read.
    /// </summary>
    private async Task<LoginAccountSummary?> LoadLoginAccountAsync(long employeeId, CancellationToken cancellationToken)
    {
        var account = await db.Users.AsNoTracking()
            .Where(u => u.EmployeeId == employeeId && u.DeletedAt == null)
            .OrderByDescending(u => u.IsActive).ThenBy(u => u.Id)
            .Select(u => new { u.Id, u.Email, u.IsActive, u.LockedAt, u.FailedLoginAttempts, u.MustChangePassword, u.PasswordChangedAt, u.LastLoginAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (account is null) return null;
        var today = _today;
        var group = await db.UserRoles.AsNoTracking()
            .Where(r => r.UserId == account.Id && r.ValidFrom <= today && (r.ValidUntil == null || r.ValidUntil >= today)
                && r.Role.IsActive && r.Role.DeletedAt == null)
            .OrderByDescending(r => r.IsPrimary).ThenBy(r => r.Role.RoleName)
            .Select(r => r.Role.RoleName)
            .FirstOrDefaultAsync(cancellationToken);
        return new LoginAccountSummary(account.Email, account.IsActive, account.LockedAt, account.FailedLoginAttempts, account.LastLoginAt,
            account.MustChangePassword, account.PasswordChangedAt, group);
    }

    /// <summary>Display name from document metadata (fileName), else the object-key file name. Same rule as My Profile.</summary>
    private static string DocumentName(EmployeeDocument document)
    {
        if (!string.IsNullOrWhiteSpace(document.Metadata))
        {
            try
            {
                using var json = System.Text.Json.JsonDocument.Parse(document.Metadata);
                if (json.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                    && json.RootElement.TryGetProperty("fileName", out var fileName)
                    && fileName.ValueKind == System.Text.Json.JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(fileName.GetString()))
                    return Path.GetFileName(fileName.GetString()!.Replace('\\', '/'));
            }
            catch (System.Text.Json.JsonException)
            {
                // Optional legacy metadata; fall back to the object key name.
            }
        }
        return Path.GetFileName(document.FileObjectKey.Replace('\\', '/'));
    }

    private async Task<EmployeeDirectoryRow?> FindRowAsync(long? id, CancellationToken cancellationToken)
    {
        if (!id.HasValue) return null;
        return await ProjectRows(ScopedEmployees().Where(value => value.Id == id.Value)).SingleOrDefaultAsync(cancellationToken);
    }

    private void NormalizeInput()
    {
        Input.EmployeeNo = Input.EmployeeNo?.Trim().ToUpperInvariant() ?? string.Empty;
        Input.FullName = EmployeeFieldValidation.NormalizeUpper(Input.FullName) ?? string.Empty;
        Input.PreferredName = EmployeeFieldValidation.NormalizeUpper(Input.PreferredName);
    }

    private RedirectToPageResult RedirectToDirectory(string roleDashboard, string? scope) =>
        RedirectToPage("/Dashboard/EmployeeList", DirectoryRoutes());

    private long? CurrentUserId() => long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    private long? CurrentEmployeeId() => long.TryParse(User.FindFirstValue("employee_id"), out var id) ? id : null;
    private static bool IsDuplicateEmployeeNumber(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains("UQ_employees_employee_no", StringComparison.OrdinalIgnoreCase) == true
        || exception.InnerException?.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) == true;
    public sealed class EmployeeDirectoryRow
    {
        public long Id { get; init; }
        public string EmployeeNo { get; init; } = string.Empty;
        public string FullName { get; init; } = string.Empty;
        public string? PreferredName { get; init; }
        public string? PhotoUrl { get; init; }
        public long BranchId { get; init; }
        public string BranchName { get; init; } = string.Empty;
        public long DepartmentId { get; init; }
        public string DepartmentName { get; init; } = string.Empty;
        public long PositionId { get; init; }
        public string PositionTitle { get; init; } = string.Empty;
        public long JobGradeId { get; init; }
        public string JobGradeName { get; init; } = string.Empty;
        public string JobGradeCode { get; init; } = string.Empty;
        public long? EmploymentTypeId { get; init; }
        public string EmploymentTypeName { get; init; } = string.Empty;
        public long? StatusId { get; init; }
        public string EmploymentStatusName { get; init; } = string.Empty;
        public string? EmploymentStatusCode { get; init; }
        public bool CanReactivate { get; init; }
        public long? SuperiorId { get; init; }
        public DateOnly DateOfJoining { get; init; }
        public DateOnly? ConfirmationDate { get; init; }
        public DateOnly? ProbationEndDate { get; init; }
        public bool IsActive { get; init; }
        public string? WorkEmail { get; init; }
        public bool? LoginAccountActive { get; init; }
        public bool LoginAccountLocked { get; init; }
        public bool LoginAccountArchived { get; init; }
        public string EmailLabel => WorkEmail ?? (LoginAccountArchived ? Loc.T("Archived login") : Loc.T("No login account"));
        public string LoginAccessLabel => LoginAccountArchived ? Loc.T("Archived login") : LoginAccountActive is null ? Loc.T("Not enabled")
            : LoginAccountActive == false ? Loc.T("Disabled") : LoginAccountLocked ? Loc.T("Locked") : Loc.T("Account linked");
        public string LoginAccessStyle => LoginAccountActive is null ? "unlinked"
            : LoginAccountActive == false ? "disabled" : LoginAccountLocked ? "locked" : "linked";
        public byte[] RowVersion { get; init; } = [];
    }

    public sealed class EmployeeInput
    {
        public long? Id { get; set; }
        [StringLength(50)]
        public string EmployeeNo { get; set; } = string.Empty;
        [Required(ErrorMessage = "Full Name is required.")]
        [StringLength(200)] public string FullName { get; set; } = string.Empty;
        [StringLength(200)] public string? PreferredName { get; set; }
        [Range(1, long.MaxValue, ErrorMessage = "Select a branch / site.")] public long BranchId { get; set; }
        [Range(1, long.MaxValue, ErrorMessage = "Select a department.")] public long DepartmentId { get; set; }
        [Range(1, long.MaxValue, ErrorMessage = "Select a position.")] public long PositionId { get; set; }
        [Range(1, long.MaxValue, ErrorMessage = "Select a job grade.")] public long JobGradeId { get; set; }
        public long? EmploymentTypeId { get; set; }
        public long? StatusId { get; set; }
        public long? SuperiorId { get; set; }
        [Required(ErrorMessage = "Join Date is required.")] public DateOnly DateOfJoining { get; set; }
        public DateOnly? ConfirmationDate { get; set; }
        public DateOnly? ProbationEndDate { get; set; }
        public bool IsActive { get; set; } = true;
        public string? RowVersion { get; set; }

        public static EmployeeInput From(EmployeeDirectoryRow employee) => new()
        {
            Id = employee.Id,
            EmployeeNo = employee.EmployeeNo,
            FullName = employee.FullName,
            PreferredName = employee.PreferredName,
            BranchId = employee.BranchId,
            DepartmentId = employee.DepartmentId,
            PositionId = employee.PositionId,
            JobGradeId = employee.JobGradeId,
            EmploymentTypeId = employee.EmploymentTypeId,
            StatusId = employee.StatusId,
            SuperiorId = employee.SuperiorId,
            DateOfJoining = employee.DateOfJoining,
            ConfirmationDate = employee.ConfirmationDate,
            ProbationEndDate = employee.ProbationEndDate,
            IsActive = employee.IsActive,
            RowVersion = Convert.ToBase64String(employee.RowVersion)
        };
    }
}
