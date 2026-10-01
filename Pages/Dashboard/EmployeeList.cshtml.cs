using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using System.Text;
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
    IRoleDashboardResolver dashboardResolver,
    INavigationPermissionService navigation,
    ISystemParameterService systemParameters,
    IHrmsAuditWriter audit,
    ILeaveBalanceService leaveBalanceService
) : PageModel
{
    private int _pageSize = SystemParameterRuntimeValues.Defaults.DefaultPageSize;
    private long _companyId;
    private long? _managerEmployeeId;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public SystemParameterRuntimeValues RuntimeParameters { get; private set; } =
        SystemParameterRuntimeValues.Defaults;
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
    public string AccessLabel { get; private set; } = "View only";
    public int TotalEmployees { get; private set; }
    public int ActiveEmployees { get; private set; }
    public int InactiveEmployees => TotalEmployees - ActiveEmployees;
    public int NewJoiners { get; private set; }
    public int FilteredCount { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)_pageSize));

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string Status { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public long? BranchFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? DepartmentFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? PositionFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? JobGradeFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? EmploymentTypeFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty]
    public EmployeeInput Input { get; set; } = new();

    [TempData]
    public string? SuccessMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(
        string roleDashboard,
        string? scope,
        string? mode,
        long? id,
        CancellationToken cancellationToken
    )
    {
        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null)
            return accessResult;

        RuntimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        _pageSize = RuntimeParameters.DefaultPageSize;
        await LoadReferenceDataAsync(cancellationToken);
        await LoadListAsync(cancellationToken);

        SelectedMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (SelectedMode == "add")
        {
            if (!CanCreate || IsTeamScope)
                return Forbid();
            Input = BuildNewInput();
        }
        else if (SelectedMode is "edit" or "details")
        {
            if (SelectedMode == "edit" && !CanEdit)
                return Forbid();
            SelectedEmployee = await FindRowAsync(id, cancellationToken);
            if (SelectedEmployee is null)
                return NotFound();
            Input = EmployeeInput.From(SelectedEmployee);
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
        CancellationToken cancellationToken
    )
    {
        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null)
            return accessResult;
        if (IsTeamScope || (Input.Id.HasValue ? !CanEdit : !CanCreate))
            return Forbid();

        RuntimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        _pageSize = RuntimeParameters.DefaultPageSize;
        NormalizeInput();
        await ValidateBusinessRulesAsync(cancellationToken);

        if (!ModelState.IsValid)
        {
            SelectedMode = Input.Id.HasValue ? "edit" : "add";
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            if (Input.Id.HasValue)
                SelectedEmployee = await FindRowAsync(Input.Id, cancellationToken);
            return Page();
        }

        var now = DateTimeOffset.UtcNow;
        var userId = CurrentUserId();
        var isNew = !Input.Id.HasValue;
        Employee employee;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (isNew)
        {
            var employeeId = await NextIdAsync("seq_employees", cancellationToken);
            employee = new Employee
            {
                Id = employeeId,
                CompanyId = _companyId,
                CreatedAt = now,
                CreatedBy = userId,
            };
            ApplyCreateInput(employee);
            employee.UpdatedAt = now;
            employee.UpdatedBy = userId;
            db.Employees.Add(employee);

            db.EmployeeAssignmentHistories.Add(
                new EmployeeAssignmentHistory
                {
                    Id = await NextIdAsync("seq_employee_assignment_history", cancellationToken),
                    EmployeeId = employee.Id,
                    CompanyId = employee.CompanyId,
                    BranchId = employee.BranchId,
                    DepartmentId = employee.DepartmentId,
                    PositionId = employee.PositionId,
                    JobGradeId = employee.JobGradeId,
                    SuperiorId = employee.SuperiorId,
                    EffectiveFrom = employee.DateOfJoining,
                    Remarks = "Initial employment assignment",
                    CreatedAt = now,
                    CreatedBy = userId,
                }
            );
            audit.Record(
                "Employee",
                AuditAction.Create,
                employee.Id,
                "Employee created from Employee List.",
                new { employee.EmployeeNo, companyId = _companyId }
            );
        }
        else
        {
            employee =
                await ScopedEmployees(tracked: true)
                    .FirstOrDefaultAsync(value => value.Id == Input.Id!.Value, cancellationToken)
                ?? throw new InvalidOperationException(
                    "Employee no longer exists or is outside the active company."
                );

            if (!TrySetSubmittedRowVersion(employee))
            {
                await transaction.RollbackAsync(cancellationToken);
                SelectedMode = "edit";
                await LoadReferenceDataAsync(cancellationToken);
                await LoadListAsync(cancellationToken);
                SelectedEmployee = await FindRowAsync(employee.Id, cancellationToken);
                return Page();
            }

            // Organisation assignment fields deliberately remain unchanged here.
            // They belong to the Assignment / Transfer workflow so history is not lost.
            employee.FullName = Input.FullName;
            employee.PreferredName = Input.PreferredName;
            employee.EmploymentTypeId = Input.EmploymentTypeId;
            employee.StatusId = Input.StatusId;
            employee.ConfirmationDate = Input.ConfirmationDate;
            employee.IsActive = Input.IsActive;
            employee.UpdatedAt = now;
            employee.UpdatedBy = userId;
            audit.Record(
                "Employee",
                AuditAction.Update,
                employee.Id,
                "Employee directory information updated.",
                new { employee.EmployeeNo, companyId = _companyId }
            );
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);

            // ---------------------------------------------------------
            // NEW EMPLOYEE: CREATE CURRENT-YEAR LEAVE BALANCES
            // ---------------------------------------------------------
            if (isNew)
            {
                await leaveBalanceService.EnsureBalancesAsync(
                    employee.Id,
                    employee.DateOfJoining.Year,
                    cancellationToken
                );
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            ModelState.AddModelError(
                string.Empty,
                "This employee was updated by another user. Refresh and try again."
            );
            SelectedMode = isNew ? "add" : "edit";
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            return Page();
        }
        catch (DbUpdateException exception) when (IsDuplicateEmployeeNumber(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            ModelState.AddModelError("Input.EmployeeNo", "This Employee ID already exists.");
            SelectedMode = isNew ? "add" : "edit";
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            return Page();
        }

        SuccessMessage = isNew
            ? $"{employee.FullName} was added successfully. A login account was not created automatically."
            : $"{employee.FullName} was updated successfully.";
        return RedirectToDirectory(roleDashboard, scope);
    }

    public async Task<IActionResult> OnGetExportAsync(
        string roleDashboard,
        string? scope,
        CancellationToken cancellationToken
    )
    {
        var accessResult = await ValidateAccessAsync(roleDashboard, scope, cancellationToken);
        if (accessResult is not null)
            return accessResult;
        if (!CanExport)
            return Forbid();

        var query = ApplyFilters(ScopedEmployees());
        var rows = await ProjectRows(query.OrderBy(value => value.EmployeeNo))
            .ToListAsync(cancellationToken);
        var builder = new StringBuilder();
        builder.AppendLine(
            "Employee ID,Full Name,Preferred Name,Branch,Department,Position,Job Grade,Employment Type,Status,Join Date,Work Email"
        );
        foreach (var row in rows)
        {
            builder.AppendLine(
                string.Join(
                    ',',
                    new[]
                    {
                        Csv(row.EmployeeNo),
                        Csv(row.FullName),
                        Csv(row.PreferredName),
                        Csv(row.BranchName),
                        Csv(row.DepartmentName),
                        Csv(row.PositionTitle),
                        Csv(row.JobGradeName),
                        Csv(row.EmploymentTypeName),
                        Csv(row.EmploymentStatusName),
                        Csv(row.DateOfJoining.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                        Csv(row.WorkEmail),
                    }
                )
            );
        }

        var filename = IsTeamScope ? "my-team-employees.csv" : "employees.csv";
        return File(
            Encoding
                .UTF8.GetPreamble()
                .Concat(Encoding.UTF8.GetBytes(builder.ToString()))
                .ToArray(),
            "text/csv",
            filename
        );
    }

    private async Task<IActionResult?> ValidateAccessAsync(
        string roleDashboard,
        string? scope,
        CancellationToken cancellationToken
    )
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition =
            (await navigation.GetDefinitionAsync(User, cancellationToken))
            ?? catalog.FindByRoleCode(roleCode)!;
        if (Definition is null)
            return Forbid();
        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
            return LocalRedirect(dashboardResolver.Resolve(roleCode));

        IsTeamScope = string.Equals(scope, "team", StringComparison.OrdinalIgnoreCase);
        var moduleSlug = IsTeamScope ? "team-employee-list" : "employee-list";
        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(User, moduleSlug, cancellationToken);
            if (access is null)
                return Forbid();
            CanCreate = access.CanCreate && !IsTeamScope;
            CanEdit = access.CanEdit && !IsTeamScope;
            CanExport = access.CanExport;
        }
        else
        {
            if (IsTeamScope)
            {
                if (roleCode != "MANAGER_SUPERVISOR")
                    return Forbid();
                CanExport = true;
            }
            else
            {
                if (roleCode is not ("SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER"))
                    return Forbid();
                CanCreate = CanEdit = roleCode is "SUPER_ADMIN" or "HR_MANAGER";
                CanExport = true;
            }
        }

        var companyId = User.GetCompanyId();
        if (!companyId.HasValue)
            return Forbid();
        _companyId = companyId.Value;
        if (IsTeamScope)
        {
            _managerEmployeeId = CurrentEmployeeId();
            if (!_managerEmployeeId.HasValue)
                return Forbid();
        }

        AccessLabel =
            IsTeamScope ? "Direct reports / View"
            : CanCreate || CanEdit ? "View / Manage"
            : "Technical support / View";
        return null;
    }

    private IQueryable<Employee> ScopedEmployees(bool tracked = false)
    {
        var query = tracked ? db.Employees.AsQueryable() : db.Employees.AsNoTracking();
        query = query.Where(value => value.CompanyId == _companyId && value.DeletedAt == null);
        if (IsTeamScope)
            query = query.Where(value => value.SuperiorId == _managerEmployeeId);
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
                || db.Users.Any(user =>
                    user.EmployeeId == value.Id
                    && user.DeletedAt == null
                    && EF.Functions.Like(user.Email, pattern)
                )
            );
        }

        if (string.Equals(Status, "active", StringComparison.OrdinalIgnoreCase))
            query = query.Where(value => value.IsActive);
        else if (string.Equals(Status, "inactive", StringComparison.OrdinalIgnoreCase))
            query = query.Where(value => !value.IsActive);
        else
            Status = "all";
        if (BranchFilter.HasValue)
            query = query.Where(value => value.BranchId == BranchFilter);
        if (DepartmentFilter.HasValue)
            query = query.Where(value => value.DepartmentId == DepartmentFilter);
        if (PositionFilter.HasValue)
            query = query.Where(value => value.PositionId == PositionFilter);
        if (JobGradeFilter.HasValue)
            query = query.Where(value => value.JobGradeId == JobGradeFilter);
        if (EmploymentTypeFilter.HasValue)
            query = query.Where(value => value.EmploymentTypeId == EmploymentTypeFilter);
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
            EmploymentTypeName =
                value.EmploymentType != null ? value.EmploymentType.ValueName : "Not assigned",
            EmploymentTypeId = value.EmploymentTypeId,
            EmploymentStatusName =
                value.EmploymentStatus != null
                    ? value.EmploymentStatus.ValueName
                    : (value.IsActive ? "Active" : "Inactive"),
            StatusId = value.StatusId,
            SuperiorId = value.SuperiorId,
            DateOfJoining = value.DateOfJoining,
            ConfirmationDate = value.ConfirmationDate,
            IsActive = value.IsActive,
            WorkEmail = db
                .Users.Where(user => user.EmployeeId == value.Id && user.DeletedAt == null)
                .Select(user => user.Email)
                .FirstOrDefault(),
            RowVersion = value.RowVersion,
        });

    private async Task LoadListAsync(CancellationToken cancellationToken)
    {
        var all = ScopedEmployees();
        TotalEmployees = await all.CountAsync(cancellationToken);
        ActiveEmployees = await all.CountAsync(value => value.IsActive, cancellationToken);
        var threshold = DateOnly.FromDateTime(DateTime.Today.AddDays(-30));
        NewJoiners = await all.CountAsync(
            value => value.DateOfJoining >= threshold,
            cancellationToken
        );

        var filtered = ApplyFilters(all);
        FilteredCount = await filtered.CountAsync(cancellationToken);
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        Employees = await ProjectRows(
                filtered
                    .OrderBy(value => value.FullName)
                    .ThenBy(value => value.EmployeeNo)
                    .Skip((PageNumber - 1) * _pageSize)
                    .Take(_pageSize)
            )
            .ToListAsync(cancellationToken);
    }

    private async Task LoadReferenceDataAsync(CancellationToken cancellationToken)
    {
        Branches = await db
            .BranchSites.AsNoTracking()
            .Where(value => value.CompanyId == _companyId && value.DeletedAt == null)
            .OrderBy(value => value.SiteName)
            .ToListAsync(cancellationToken);
        Departments = await db
            .Departments.AsNoTracking()
            .Where(value => value.CompanyId == _companyId && value.DeletedAt == null)
            .OrderBy(value => value.DepartmentName)
            .ToListAsync(cancellationToken);
        Positions = await db
            .Positions.AsNoTracking()
            .Where(value => value.CompanyId == _companyId && value.DeletedAt == null)
            .OrderBy(value => value.PositionTitle)
            .ToListAsync(cancellationToken);
        JobGrades = await db
            .CompanyJobGrades.AsNoTracking()
            .Where(value => value.CompanyId == _companyId && value.DeletedAt == null)
            .Select(value => value.JobGrade)
            .Where(value => value.DeletedAt == null)
            .Distinct()
            .OrderBy(value => value.GradeLevel)
            .ThenBy(value => value.GradeName)
            .ToListAsync(cancellationToken);
        EmploymentTypes = await ReferenceValuesAsync("EMPLOYMENT_TYPE", cancellationToken);
        EmploymentStatuses = await ReferenceValuesAsync("EMPLOYMENT_STATUS", cancellationToken);
        SuperiorOptions = await db
            .Employees.AsNoTracking()
            .Where(value =>
                value.CompanyId == _companyId && value.DeletedAt == null && value.IsActive
            )
            .OrderBy(value => value.FullName)
            .ToListAsync(cancellationToken);
    }

    private Task<List<ReferenceValue>> ReferenceValuesAsync(
        string typeCode,
        CancellationToken cancellationToken
    ) =>
        db
            .ReferenceValues.AsNoTracking()
            .Where(value =>
                value.DeletedAt == null
                && value.IsActive
                && (value.CompanyId == null || value.CompanyId == _companyId)
                && value.ReferenceType.TypeCode == typeCode
            )
            .OrderBy(value => value.SortOrder)
            .ThenBy(value => value.ValueName)
            .ToListAsync(cancellationToken);

    private async Task<EmployeeDirectoryRow?> FindRowAsync(
        long? id,
        CancellationToken cancellationToken
    )
    {
        if (!id.HasValue)
            return null;
        return await ProjectRows(ScopedEmployees().Where(value => value.Id == id.Value))
            .SingleOrDefaultAsync(cancellationToken);
    }

    private EmployeeInput BuildNewInput()
    {
        var defaultStatus = EmploymentStatuses.FirstOrDefault(value =>
            value.ValueCode.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase)
        );
        return new EmployeeInput
        {
            EmployeeNo = RuntimeParameters.EmployeeIdPrefix,
            DateOfJoining = DateOnly.FromDateTime(DateTime.Today),
            BranchId = Branches.FirstOrDefault(value => value.IsActive)?.Id ?? 0,
            EmploymentTypeId = EmploymentTypes.FirstOrDefault()?.Id,
            StatusId = defaultStatus?.Id ?? EmploymentStatuses.FirstOrDefault()?.Id,
            IsActive = true,
        };
    }

    private async Task ValidateBusinessRulesAsync(CancellationToken cancellationToken)
    {
        if (
            await db
                .Employees.AsNoTracking()
                .AnyAsync(
                    value =>
                        value.DeletedAt == null
                        && value.EmployeeNo == Input.EmployeeNo
                        && value.Id != Input.Id,
                    cancellationToken
                )
        )
            ModelState.AddModelError("Input.EmployeeNo", "This Employee ID already exists.");

        if (!Input.Id.HasValue)
        {
            var branch = await db
                .BranchSites.AsNoTracking()
                .SingleOrDefaultAsync(
                    value =>
                        value.Id == Input.BranchId
                        && value.CompanyId == _companyId
                        && value.DeletedAt == null
                        && value.IsActive,
                    cancellationToken
                );
            if (branch is null)
                ModelState.AddModelError(
                    "Input.BranchId",
                    "Select an active branch from the current company."
                );

            var department = await db
                .Departments.AsNoTracking()
                .SingleOrDefaultAsync(
                    value =>
                        value.Id == Input.DepartmentId
                        && value.CompanyId == _companyId
                        && value.DeletedAt == null
                        && value.IsActive,
                    cancellationToken
                );
            if (
                department is null
                || (department.BranchId.HasValue && department.BranchId != Input.BranchId)
            )
                ModelState.AddModelError(
                    "Input.DepartmentId",
                    "Select a department available for the chosen branch."
                );

            var position = await db
                .Positions.AsNoTracking()
                .SingleOrDefaultAsync(
                    value =>
                        value.Id == Input.PositionId
                        && value.CompanyId == _companyId
                        && value.DepartmentId == Input.DepartmentId
                        && value.DeletedAt == null
                        && value.IsActive,
                    cancellationToken
                );
            if (position is null)
                ModelState.AddModelError(
                    "Input.PositionId",
                    "Select a position from the chosen department."
                );
            else if (position.JobGradeId != Input.JobGradeId)
                ModelState.AddModelError(
                    "Input.JobGradeId",
                    "The selected job grade does not match the position."
                );

            var gradeValid = await db
                .CompanyJobGrades.AsNoTracking()
                .AnyAsync(
                    value =>
                        value.CompanyId == _companyId
                        && value.JobGradeId == Input.JobGradeId
                        && value.DeletedAt == null
                        && value.IsActive,
                    cancellationToken
                );
            if (!gradeValid)
                ModelState.AddModelError(
                    "Input.JobGradeId",
                    "Select an active job grade for the current company."
                );

            if (Input.SuperiorId.HasValue)
            {
                var validSuperior = await db
                    .Employees.AsNoTracking()
                    .AnyAsync(
                        value =>
                            value.Id == Input.SuperiorId
                            && value.CompanyId == _companyId
                            && value.DeletedAt == null
                            && value.IsActive,
                        cancellationToken
                    );
                if (!validSuperior)
                    ModelState.AddModelError(
                        "Input.SuperiorId",
                        "Select an active supervisor from the current company."
                    );
            }
        }

        await ValidateReferenceAsync(
            Input.EmploymentTypeId,
            "EMPLOYMENT_TYPE",
            "Input.EmploymentTypeId",
            cancellationToken
        );
        await ValidateReferenceAsync(
            Input.StatusId,
            "EMPLOYMENT_STATUS",
            "Input.StatusId",
            cancellationToken
        );
        if (Input.DateOfJoining < new DateOnly(1900, 1, 1))
            ModelState.AddModelError("Input.DateOfJoining", "Enter a valid join date.");
        if (Input.ConfirmationDate.HasValue && Input.ConfirmationDate < Input.DateOfJoining)
            ModelState.AddModelError(
                "Input.ConfirmationDate",
                "Confirmation date cannot be before the join date."
            );
    }

    private async Task ValidateReferenceAsync(
        long? id,
        string typeCode,
        string field,
        CancellationToken cancellationToken
    )
    {
        if (!id.HasValue)
            return;
        var valid = await db
            .ReferenceValues.AsNoTracking()
            .AnyAsync(
                value =>
                    value.Id == id.Value
                    && value.DeletedAt == null
                    && value.IsActive
                    && (value.CompanyId == null || value.CompanyId == _companyId)
                    && value.ReferenceType.TypeCode == typeCode,
                cancellationToken
            );
        if (!valid)
            ModelState.AddModelError(field, "Select a valid value.");
    }

    private void ApplyCreateInput(Employee employee)
    {
        employee.EmployeeNo = Input.EmployeeNo;
        employee.FullName = Input.FullName;
        employee.PreferredName = Input.PreferredName;
        employee.BranchId = Input.BranchId;
        employee.DepartmentId = Input.DepartmentId;
        employee.PositionId = Input.PositionId;
        employee.JobGradeId = Input.JobGradeId;
        employee.EmploymentTypeId = Input.EmploymentTypeId;
        employee.StatusId = Input.StatusId;
        employee.SuperiorId = Input.SuperiorId;
        employee.DateOfJoining = Input.DateOfJoining;
        employee.ConfirmationDate = Input.ConfirmationDate;
        employee.IsActive = Input.IsActive;
    }

    private void NormalizeInput()
    {
        Input.EmployeeNo = Input.EmployeeNo?.Trim().ToUpperInvariant() ?? string.Empty;
        Input.FullName = Input.FullName?.Trim() ?? string.Empty;
        Input.PreferredName = string.IsNullOrWhiteSpace(Input.PreferredName)
            ? null
            : Input.PreferredName.Trim();
    }

    private bool TrySetSubmittedRowVersion(Employee employee)
    {
        if (string.IsNullOrWhiteSpace(Input.RowVersion))
            return true;
        try
        {
            db.Entry(employee).Property(value => value.RowVersion).OriginalValue =
                Convert.FromBase64String(Input.RowVersion);
            return true;
        }
        catch (FormatException)
        {
            ModelState.AddModelError(
                string.Empty,
                "The employee record is out of date. Refresh and try again."
            );
            return false;
        }
    }

    private async Task<long> NextIdAsync(string sequence, CancellationToken cancellationToken)
    {
        // Sequence names are selected from this fixed allow-list; request data is
        // never interpolated into SQL identifiers.
        var query = sequence switch
        {
            "seq_employees" => "SELECT NEXT VALUE FOR dbo.seq_employees AS [Value]",
            "seq_employee_assignment_history" =>
                "SELECT NEXT VALUE FOR dbo.seq_employee_assignment_history AS [Value]",
            _ => throw new ArgumentOutOfRangeException(nameof(sequence)),
        };
        return await db.Database.SqlQueryRaw<long>(query).SingleAsync(cancellationToken);
    }

    private RedirectToPageResult RedirectToDirectory(string roleDashboard, string? scope) =>
        RedirectToPage(
            "/Dashboard/EmployeeList",
            new { roleDashboard, scope = IsTeamScope ? "team" : "company" }
        );

    private long? CurrentUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private long? CurrentEmployeeId() =>
        long.TryParse(User.FindFirstValue("employee_id"), out var id) ? id : null;

    private static bool IsDuplicateEmployeeNumber(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains(
            "UQ_employees_employee_no",
            StringComparison.OrdinalIgnoreCase
        ) == true
        || exception.InnerException?.Message.Contains(
            "duplicate",
            StringComparison.OrdinalIgnoreCase
        ) == true;

    private static string Csv(string? value) =>
        $"\"{(value ?? string.Empty).Replace("\"", "\"\"")}\"";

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
        public bool IsActive { get; init; }
        public string? WorkEmail { get; init; }
        public byte[] RowVersion { get; init; } = [];
    }

    public sealed class EmployeeInput
    {
        public long? Id { get; set; }

        [Required(ErrorMessage = "Employee ID is required.")]
        [StringLength(50)]
        [RegularExpression(
            "^[A-Za-z0-9][A-Za-z0-9_-]*$",
            ErrorMessage = "Use letters, numbers, hyphens or underscores only."
        )]
        public string EmployeeNo { get; set; } = string.Empty;

        [Required(ErrorMessage = "Full Name is required.")]
        [StringLength(200)]
        public string FullName { get; set; } = string.Empty;

        [StringLength(200)]
        public string? PreferredName { get; set; }

        [Range(1, long.MaxValue, ErrorMessage = "Select a branch / site.")]
        public long BranchId { get; set; }

        [Range(1, long.MaxValue, ErrorMessage = "Select a department.")]
        public long DepartmentId { get; set; }

        [Range(1, long.MaxValue, ErrorMessage = "Select a position.")]
        public long PositionId { get; set; }

        [Range(1, long.MaxValue, ErrorMessage = "Select a job grade.")]
        public long JobGradeId { get; set; }
        public long? EmploymentTypeId { get; set; }
        public long? StatusId { get; set; }
        public long? SuperiorId { get; set; }

        [Required(ErrorMessage = "Join Date is required.")]
        public DateOnly DateOfJoining { get; set; }
        public DateOnly? ConfirmationDate { get; set; }
        public bool IsActive { get; set; } = true;
        public string? RowVersion { get; set; }

        public static EmployeeInput From(EmployeeDirectoryRow employee) =>
            new()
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
                IsActive = employee.IsActive,
                RowVersion = Convert.ToBase64String(employee.RowVersion),
            };
    }
}
