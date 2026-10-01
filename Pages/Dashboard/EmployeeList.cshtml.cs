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
    EmployeeLifecycleService lifecycle) : PageModel
{
    private int _pageSize = SystemParameterRuntimeValues.Defaults.DefaultPageSize;
    private long _companyId;
    private long? _managerEmployeeId;
    private List<long> _downlineIds = [];
    public IReadOnlyList<string> IntegrityIssues { get; private set; } = [];
    public bool CanChangeAssignment { get; private set; }
    public bool CanExit { get; private set; }
    public IReadOnlyList<AssignmentHistoryRow> AssignmentHistory { get; private set; } = [];
    public sealed record AssignmentHistoryRow(DateOnly From, DateOnly? To, string Branch, string Department, string Position, string Grade, string? Remarks);
    [BindProperty(SupportsGet = true)] public bool ConfirmationDue { get; set; }
    [TempData] public string? WarningMessage { get; set; }

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public SystemParameterRuntimeValues RuntimeParameters { get; private set; } = SystemParameterRuntimeValues.Defaults;
    public IReadOnlyList<EmployeeDirectoryRow> Employees { get; private set; } = [];
    public IReadOnlyList<BranchSite> Branches { get; private set; } = [];
    public IReadOnlyList<Department> Departments { get; private set; } = [];
    public IReadOnlyList<Position> Positions { get; private set; } = [];
    public IReadOnlyList<JobGrade> JobGrades { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> EmploymentTypes { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> EmploymentStatuses { get; private set; } = [];
    public IReadOnlyList<Employee> SuperiorOptions { get; private set; } = [];
    public EmployeeDirectoryRow? SelectedEmployee { get; private set; }
    public string SelectedMode { get; private set; } = string.Empty;
    public bool IsTeamScope { get; private set; }
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanExport { get; private set; }
    public bool CanViewSensitive { get; private set; }
    public IReadOnlyList<EmployeeEducation> Education { get; private set; } = [];
    public IReadOnlyList<EmployeeEmploymentHistory> PreviousEmployment { get; private set; } = [];
    public string AccessLabel { get; private set; } = "View only";
    public int TotalEmployees { get; private set; }
    public int ActiveEmployees { get; private set; }
    public int InactiveEmployees => TotalEmployees - ActiveEmployees;
    public int NewJoiners { get; private set; }
    public int FilteredCount { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)_pageSize));

    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string Status { get; set; } = "all";
    [BindProperty(SupportsGet = true)] public long? BranchFilter { get; set; }
    [BindProperty(SupportsGet = true)] public long? DepartmentFilter { get; set; }
    [BindProperty(SupportsGet = true)] public long? PositionFilter { get; set; }
    [BindProperty(SupportsGet = true)] public long? JobGradeFilter { get; set; }
    [BindProperty(SupportsGet = true)] public long? EmploymentTypeFilter { get; set; }
    [BindProperty(SupportsGet = true)] public int PageNumber { get; set; } = 1;

    [BindProperty] public EmployeeInput Input { get; set; } = new();

    [TempData] public string? SuccessMessage { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(
        string roleDashboard,
        string? scope,
        string? mode,
        long? id,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null) return accessResult;

        RuntimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        _pageSize = RuntimeParameters.DefaultPageSize;
        await LoadReferenceDataAsync(cancellationToken);
        await LoadListAsync(cancellationToken);

        SelectedMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (SelectedMode == "add")
        {
            if (!CanCreate || IsTeamScope) return Forbid();
            Input = BuildNewInput();
        }
        else if (SelectedMode is "edit" or "details")
        {
            if (SelectedMode == "edit" && !CanEdit) return Forbid();
            SelectedEmployee = await FindRowAsync(id, cancellationToken);
            if (SelectedEmployee is null) return NotFound();
            Input = EmployeeInput.From(SelectedEmployee);
            AssignmentHistory = await (from h in db.EmployeeAssignmentHistories.AsNoTracking()
                join b in db.BranchSites on h.BranchId equals b.Id
                join d in db.Departments on h.DepartmentId equals d.Id
                join p in db.Positions on h.PositionId equals p.Id
                join g in db.JobGrades on h.JobGradeId equals g.Id
                where h.EmployeeId == id && h.CompanyId == _companyId && h.DeletedAt == null
                orderby h.EffectiveFrom descending
                select new AssignmentHistoryRow(h.EffectiveFrom, h.EffectiveTo, b.SiteName, d.DepartmentName, p.PositionTitle, g.GradeCode, h.Remarks)).ToListAsync(cancellationToken);
            if(CanViewSensitive&&!IsTeamScope)
            {
                Education=await db.Set<EmployeeEducation>().AsNoTracking().Where(e=>e.EmployeeId==id&&e.DeletedAt==null).OrderByDescending(e=>e.EndYear).ToListAsync(cancellationToken);
                PreviousEmployment=await db.Set<EmployeeEmploymentHistory>().AsNoTracking().Where(e=>e.EmployeeId==id&&e.DeletedAt==null).OrderByDescending(e=>e.EndDate).ToListAsync(cancellationToken);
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
        if (IsTeamScope || (Input.Id.HasValue ? !CanEdit : !CanCreate)) return Forbid();

        RuntimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        _pageSize = RuntimeParameters.DefaultPageSize;
        NormalizeInput();
        // Generated/HR-controlled values are never trusted from hidden or read-only inputs.
        ModelState.Remove("Input.EmployeeNo");
        ModelState.Remove("Input.JobGradeId");
        if (Input.Id.HasValue)
            foreach (var field in new[] { "BranchId", "DepartmentId", "PositionId", "DateOfJoining", "SuperiorId" })
                ModelState.Remove("Input." + field);
        var isNew = !Input.Id.HasValue;
        try
        {
            if (!ModelState.IsValid) throw new EmployeeRuleException("Review the highlighted fields.");
            var employee = await lifecycle.TransactionAsync(async () =>
            {
                var now = DateTimeOffset.UtcNow;
                Employee e;
                var status = await lifecycle.ValidateReferenceAsync(Input.StatusId, "EMPLOYMENT_STATUS", cancellationToken);
                await lifecycle.ValidateReferenceAsync(Input.EmploymentTypeId, "EMPLOYMENT_TYPE", cancellationToken);
                if (status.ValueCode is not ("PROBATION" or "CONFIRMED"))
                    throw new EmployeeRuleException("Use Exit or Reactivate to change notice or ended employment.");
                if (isNew)
                {
                    var position = await lifecycle.ValidateAssignmentAsync(null, new(Input.BranchId, Input.PositionId, Input.SuperiorId), true, cancellationToken);
                    if (Input.DateOfJoining < new DateOnly(1900, 1, 1)) throw new EmployeeRuleException("Enter a valid hire date.");
                    e = new Employee { CompanyId = _companyId, CreatedAt = now, CreatedBy = CurrentUserId(),
                        EmployeeNo = await lifecycle.EmployeeNumberAsync(cancellationToken), BranchId = Input.BranchId,
                        DepartmentId = position.DepartmentId, PositionId = position.Id, JobGradeId = position.JobGradeId,
                        SuperiorId = Input.SuperiorId, DateOfJoining = Input.DateOfJoining };
                    db.Employees.Add(e);
                    WarningMessage = await lifecycle.HeadcountWarningAsync(position.Id, null, cancellationToken);
                }
                else
                {
                    e = await lifecycle.EmployeeAsync(Input.Id!.Value, Input.RowVersion ?? "", cancellationToken);
                    var oldStatus = await db.ReferenceValues.Where(r => r.Id == e.StatusId).Select(r => r.ValueCode).SingleOrDefaultAsync(cancellationToken);
                    if (!e.IsActive || oldStatus == "NOTICE") throw new EmployeeRuleException("Use the Reactivate action before editing this employee.");
                    if (oldStatus == "CONFIRMED" && status.ValueCode == "PROBATION") throw new EmployeeRuleException("Confirmed employment cannot return to probation through Edit.");
                    var changeType = await lifecycle.ReferenceAsync("EMPLOYEE_CHANGE_TYPE", "EMPLOYMENT_UPDATE", cancellationToken);
                    void Track(string field, object? oldValue, object? newValue)
                    {
                        var before = Convert.ToString(oldValue, System.Globalization.CultureInfo.InvariantCulture);
                        var after = Convert.ToString(newValue, System.Globalization.CultureInfo.InvariantCulture);
                        if (before != after) db.EmployeeChangeHistories.Add(new EmployeeChangeHistory {
                            EmployeeId = e.Id, ChangeTypeId = changeType, FieldName = field, OldValue = before,
                            NewValue = after, ChangedBy = CurrentUserId(), ChangedAt = now });
                    }
                    Track("full_name", e.FullName, Input.FullName); Track("preferred_name", e.PreferredName, Input.PreferredName);
                    Track("employment_type_id", e.EmploymentTypeId, Input.EmploymentTypeId); Track("status_id", e.StatusId, Input.StatusId);
                    Track("confirmation_date", e.ConfirmationDate, Input.ConfirmationDate); Track("probation_end_date", e.ProbationEndDate, Input.ProbationEndDate);
                }
                if (Input.ConfirmationDate.HasValue && (Input.ConfirmationDate < e.DateOfJoining || Input.ConfirmationDate > EmployeeLifecycleService.Today))
                    throw new EmployeeRuleException("Confirmation date must be between hire date and today.");
                if (status.ValueCode == "CONFIRMED" && !Input.ConfirmationDate.HasValue)
                    throw new EmployeeRuleException("Enter the confirmation date for confirmed employment.");
                if (status.ValueCode == "PROBATION" && (!Input.ProbationEndDate.HasValue || Input.ProbationEndDate < e.DateOfJoining))
                    throw new EmployeeRuleException("Enter a probation end date on or after the hire date.");
                e.FullName = Input.FullName; e.PreferredName = Input.PreferredName; e.EmploymentTypeId = Input.EmploymentTypeId;
                e.StatusId = status.Id; e.IsActive = EmployeeLifecycleService.ActiveStatus(status.ValueCode);
                e.ConfirmationDate = Input.ConfirmationDate; e.ProbationEndDate = Input.ProbationEndDate; lifecycle.Touch(e);
                await db.SaveChangesAsync(cancellationToken);
                if (isNew) lifecycle.OpenAssignment(e, e.DateOfJoining, null, "Initial employment assignment");
                audit.Record("Employee", isNew ? AuditAction.Create : AuditAction.Update, e.Id,
                    isNew ? "Employee created." : "Employee information updated.", new { e.EmployeeNo, companyId = _companyId });
                return e;
            }, cancellationToken);
            SuccessMessage = isNew ? $"{employee.FullName} was added as {employee.EmployeeNo}. No login account was created." : $"{employee.FullName} was updated.";
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateConcurrencyException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError(string.Empty, ex is EmployeeRuleException ? ex.Message : "The record changed or conflicts with existing data. Refresh and try again.");
            SelectedMode = isNew ? "add" : "edit";
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            if (!isNew) SelectedEmployee = await FindRowAsync(Input.Id, cancellationToken);
            return Page();
        }
        return RedirectToDirectory(roleDashboard, scope);
    }

    public async Task<IActionResult> OnGetExportPdfAsync(
        string roleDashboard,
        string? scope,
        CancellationToken cancellationToken)
    {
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
        var scopeLabel = IsTeamScope ? "My full reporting team" : "Company employee directory";
        var filterLabel = BuildExportFilterLabel();

        var pdfRows = rows.Select(employee => new EmployeeDirectoryPdfRow(
            employee.EmployeeNo,
            employee.FullName,
            employee.WorkEmail ?? "No login account",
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
        if (!string.IsNullOrWhiteSpace(Search)) filters.Add($"Search: {Search.Trim()}");
        if (!string.Equals(Status, "all", StringComparison.OrdinalIgnoreCase)) filters.Add($"Status: {Status}");
        if (BranchFilter.HasValue) filters.Add("Branch filter applied");
        if (DepartmentFilter.HasValue) filters.Add("Department filter applied");
        if (PositionFilter.HasValue) filters.Add("Position filter applied");
        if (JobGradeFilter.HasValue) filters.Add("Job grade filter applied");
        if (EmploymentTypeFilter.HasValue) filters.Add("Employment type filter applied");
        return filters.Count == 0 ? "Filters: All employees" : $"Filters: {string.Join(" · ", filters)}";
    }

    private static string SanitizeFilename(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(value.Where(character => !invalid.Contains(character)).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "company" : safe.ToLowerInvariant();
    }

    private async Task<IActionResult?> ValidateAccessAsync(string roleDashboard, string? scope, CancellationToken cancellationToken)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken)) ?? catalog.FindByRoleCode(roleCode)!;
        if (Definition is null) return Forbid();
        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard = Definition.Slug, scope,
                mode = Request.Query["mode"].ToString(), id = Request.Query["id"].ToString(), Search, Status,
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
            CanViewSensitive = access.CanViewSensitive;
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
        if (IsTeamScope)
        {
            _managerEmployeeId = CurrentEmployeeId();
            if (!_managerEmployeeId.HasValue) return Forbid();
            _downlineIds = await lifecycle.DownlineAsync(_managerEmployeeId.Value, cancellationToken);
        }

        CanChangeAssignment = (await navigation.GetModuleAccessAsync(User, "assignment-transfer", cancellationToken))?.CanEdit == true;
        CanExit = (await navigation.GetModuleAccessAsync(User, "resignation-termination", cancellationToken))?.CanEdit == true;
        AccessLabel = IsTeamScope ? "Full reporting team / View" : CanCreate || CanEdit ? "View / Manage" : "Technical support / View";
        return null;
    }

    private IQueryable<Employee> ScopedEmployees(bool tracked = false)
    {
        var query = tracked ? db.Employees.AsQueryable() : db.Employees.AsNoTracking();
        query = query.Where(value => value.CompanyId == _companyId && value.DeletedAt == null);
        if (IsTeamScope) query = query.Where(value => _downlineIds.Contains(value.Id));
        return query;
    }

    private IQueryable<Employee> ApplyFilters(IQueryable<Employee> query)
    {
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
        if (ConfirmationDue) query = query.Where(e => e.IsActive && e.EmploymentStatus != null && e.EmploymentStatus.ValueCode == "PROBATION" && e.ProbationEndDate <= EmployeeLifecycleService.Today);
        return query;
    }

    private IQueryable<EmployeeDirectoryRow> ProjectRows(IQueryable<Employee> query) =>
        query.Select(value => new EmployeeDirectoryRow
        {
            Id = value.Id,
            EmployeeNo = value.EmployeeNo ?? "—",
            FullName = value.FullName ?? "Unnamed employee",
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
            EmploymentTypeName = value.EmploymentType != null ? value.EmploymentType.ValueName : "Not assigned",
            EmploymentTypeId = value.EmploymentTypeId,
            EmploymentStatusName = value.EmploymentStatus != null ? value.EmploymentStatus.ValueName : (value.IsActive ? "Active" : "Inactive"),
            StatusId = value.StatusId,
            SuperiorId = value.SuperiorId,
            DateOfJoining = value.DateOfJoining,
            ConfirmationDate = value.ConfirmationDate,
            ProbationEndDate = value.ProbationEndDate,
            IsActive = value.IsActive,
            WorkEmail = db.Users.Where(user => user.EmployeeId == value.Id && user.DeletedAt == null)
                .Select(user => user.Email).FirstOrDefault(),
            RowVersion = value.RowVersion
        });

    private async Task LoadListAsync(CancellationToken cancellationToken)
    {
        if (!IsTeamScope)
            IntegrityIssues = await db.Database.SqlQuery<string>($"SELECT CONCAT(e.employee_no, ': ', i.issue) AS [Value] FROM dbo.hrms_employee_integrity_issues i JOIN dbo.employees e ON e.id=i.employee_id WHERE i.company_id={_companyId}").ToListAsync(cancellationToken);
        var all = ScopedEmployees();
        TotalEmployees = await all.CountAsync(cancellationToken);
        ActiveEmployees = await all.CountAsync(value => value.IsActive, cancellationToken);
        var threshold = DateOnly.FromDateTime(DateTime.Today.AddDays(-30));
        NewJoiners = await all.CountAsync(value => value.DateOfJoining >= threshold, cancellationToken);

        var filtered = ApplyFilters(all);
        FilteredCount = await filtered.CountAsync(cancellationToken);
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        Employees = await ProjectRows(filtered
                .OrderBy(value => value.FullName)
                .ThenBy(value => value.EmployeeNo)
                .Skip((PageNumber - 1) * _pageSize)
                .Take(_pageSize))
            .ToListAsync(cancellationToken);
    }

    private async Task LoadReferenceDataAsync(CancellationToken cancellationToken)
    {
        Branches = await db.BranchSites.AsNoTracking().Where(value => value.CompanyId == _companyId && value.DeletedAt == null)
            .OrderBy(value => value.SiteName).ToListAsync(cancellationToken);
        Departments = await db.Departments.AsNoTracking().Where(value => value.CompanyId == _companyId && value.DeletedAt == null)
            .OrderBy(value => value.DepartmentName).ToListAsync(cancellationToken);
        Positions = await db.Positions.AsNoTracking().Where(value => value.CompanyId == _companyId && value.DeletedAt == null)
            .OrderBy(value => value.PositionTitle).ToListAsync(cancellationToken);
        JobGrades = await db.CompanyJobGrades.AsNoTracking()
            .Where(value => value.CompanyId == _companyId && value.DeletedAt == null)
            .Select(value => value.JobGrade).Where(value => value.DeletedAt == null)
            .Distinct().OrderBy(value => value.GradeLevel).ThenBy(value => value.GradeName).ToListAsync(cancellationToken);
        EmploymentTypes = await ReferenceValuesAsync("EMPLOYMENT_TYPE", cancellationToken);
        EmploymentStatuses = await ReferenceValuesAsync("EMPLOYMENT_STATUS", cancellationToken);
        SuperiorOptions = await db.Employees.AsNoTracking()
            .Where(value => value.CompanyId == _companyId && value.DeletedAt == null && value.IsActive)
            .OrderBy(value => value.FullName).ToListAsync(cancellationToken);
    }

    private Task<List<ReferenceValue>> ReferenceValuesAsync(string typeCode, CancellationToken cancellationToken) =>
        db.ReferenceValues.AsNoTracking()
            .Where(value => value.DeletedAt == null && value.IsActive
                && (value.CompanyId == null || value.CompanyId == _companyId)
                && value.ReferenceType.TypeCode == typeCode)
            .OrderBy(value => value.SortOrder).ThenBy(value => value.ValueName).ToListAsync(cancellationToken);

    private async Task<EmployeeDirectoryRow?> FindRowAsync(long? id, CancellationToken cancellationToken)
    {
        if (!id.HasValue) return null;
        return await ProjectRows(ScopedEmployees().Where(value => value.Id == id.Value)).SingleOrDefaultAsync(cancellationToken);
    }

    private EmployeeInput BuildNewInput()
    {
        var defaultStatus = EmploymentStatuses.FirstOrDefault(value => value.ValueCode.Equals("PROBATION", StringComparison.OrdinalIgnoreCase));
        return new EmployeeInput
        {
            EmployeeNo = "Generated on save",
            ProbationEndDate = DateOnly.FromDateTime(DateTime.Today.AddMonths(3)),
            DateOfJoining = DateOnly.FromDateTime(DateTime.Today),
            BranchId = Branches.FirstOrDefault(value => value.IsActive)?.Id ?? 0,
            EmploymentTypeId = EmploymentTypes.FirstOrDefault()?.Id,
            StatusId = defaultStatus?.Id ?? EmploymentStatuses.FirstOrDefault()?.Id,
            IsActive = true
        };
    }

    private void NormalizeInput()
    {
        Input.EmployeeNo = Input.EmployeeNo?.Trim().ToUpperInvariant() ?? string.Empty;
        Input.FullName = Input.FullName?.Trim() ?? string.Empty;
        Input.PreferredName = string.IsNullOrWhiteSpace(Input.PreferredName) ? null : Input.PreferredName.Trim();
    }

    private RedirectToPageResult RedirectToDirectory(string roleDashboard, string? scope) =>
        RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard, scope = IsTeamScope ? "team" : "company" });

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
        public long? SuperiorId { get; init; }
        public DateOnly DateOfJoining { get; init; }
        public DateOnly? ConfirmationDate { get; init; }
        public DateOnly? ProbationEndDate { get; init; }
        public bool IsActive { get; init; }
        public string? WorkEmail { get; init; }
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
