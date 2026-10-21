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
public sealed class DepartmentModel(
    HrmsDbContext db,
    IRoleDashboardCatalog catalog,
    IRoleDashboardResolver dashboardResolver,
    INavigationPermissionService navigation,
    IDepartmentSchemaService departmentSchema,
    ISystemParameterService systemParameters,
    HrSetupWriteService setupWriter,
    ICompanyTimeService companyTime
) : PageModel
{
    private int _pageSize = SystemParameterRuntimeValues.Defaults.DefaultPageSize;
    private SystemParameterRuntimeValues _runtimeParameters = SystemParameterRuntimeValues.Defaults;
    private string _roleCode = string.Empty;
    private long? _companyId;
    private long? _ownDepartmentId;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public IReadOnlyList<Department> Departments { get; private set; } = [];
    public IReadOnlyList<Company> Companies { get; private set; } = [];
    public IReadOnlyList<BranchSite> Branches { get; private set; } = [];
    public IReadOnlyList<Department> ParentDepartments { get; private set; } = [];
    public IReadOnlyList<Employee> DepartmentHeads { get; private set; } = [];
    public Department? SelectedDepartment { get; private set; }
    public string SelectedMode { get; private set; } = string.Empty;
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanManage => CanCreate || CanEdit;
    public string AccessLabel { get; private set; } = "View only";
    public bool IsSupportOnly { get; private set; }
    public bool IsOwnDepartmentOnly { get; private set; }
    public int TotalDepartments { get; private set; }
    public int ActiveDepartments { get; private set; }
    public int InactiveDepartments { get; private set; }
    public int FilteredCount { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)_pageSize));

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public long? CompanyFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? BranchFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty]
    public DepartmentInput Input { get; set; } = new();

    [TempData]
    public string? SuccessMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(
        string roleDashboard,
        string? mode,
        long? id,
        CancellationToken cancellationToken
    )
    {
        var accessResult = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (accessResult is not null)
            return accessResult;

        await departmentSchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        await LoadReferenceDataAsync(cancellationToken);
        await LoadListAsync(cancellationToken);

        SelectedMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (SelectedMode == "add")
        {
            if (!CanCreate)
                return Forbid();
            var companyId =
                CompanyFilter
                ?? Companies
                    .FirstOrDefault(company =>
                        company.Id == _runtimeParameters.DefaultCompanyId && company.IsActive
                    )
                    ?.Id
                ?? Companies.FirstOrDefault(company => company.IsActive)?.Id
                ?? 0;
            Input = new DepartmentInput
            {
                IsActive = true,
                EffectiveDate = await companyTime.GetTodayForCompanyAsync(
                    companyId,
                    cancellationToken
                ),
                CompanyId = companyId,
                BranchId =
                    BranchFilter
                    ?? Branches
                        .FirstOrDefault(branch => branch.CompanyId == companyId && branch.IsActive)
                        ?.Id
                    ?? 0,
            };
        }
        else if (SelectedMode is "edit" or "details")
        {
            if (SelectedMode == "edit" && !CanEdit)
                return Forbid();
            SelectedDepartment = await FindDepartmentAsync(id, cancellationToken);
            if (SelectedDepartment is null)
                return NotFound();
            Input = DepartmentInput.From(SelectedDepartment);
        }
        else
        {
            SelectedMode = string.Empty;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(
        string roleDashboard,
        CancellationToken cancellationToken
    )
    {
        var accessResult = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (accessResult is not null)
            return accessResult;
        if (Input.Id.HasValue ? !CanEdit : !CanCreate)
            return Forbid();

        if (_companyId.HasValue)
            Input.CompanyId = _companyId.Value;

        await departmentSchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        NormalizeInput();
        await ValidateBusinessRulesAsync(cancellationToken);

        if (!ModelState.IsValid)
        {
            SelectedMode = Input.Id.HasValue ? "edit" : "add";
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            if (Input.Id.HasValue)
                SelectedDepartment = await FindDepartmentAsync(Input.Id, cancellationToken);
            return Page();
        }

        var now = DateTimeOffset.UtcNow;
        var userId = GetAuthenticatedUserId();
        var isNew = !Input.Id.HasValue;
        Department department;

        if (isNew)
        {
            department = new Department { CreatedAt = now, CreatedBy = userId };

            db.Departments.Add(department);
        }
        else
        {
            department =
                await FindDepartmentAsync(Input.Id, cancellationToken)
                ?? throw new InvalidOperationException("Department no longer exists.");
            if (!TrySetSubmittedRowVersion(department))
            {
                await LoadReferenceDataAsync(cancellationToken);
                await LoadListAsync(cancellationToken);
                SelectedMode = "edit";
                SelectedDepartment = department;
                return Page();
            }
        }

        ApplyInput(department);
        department.UpdatedAt = now;
        department.UpdatedBy = userId;

        try
        {
            await setupWriter.SaveAsync(cancellationToken);
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear();
            ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/Department", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError(
                string.Empty,
                "This department was updated by another user. Refresh and try again."
            );
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            SelectedMode = "edit";
            SelectedDepartment = await FindDepartmentAsync(department.Id, cancellationToken);
            return Page();
        }
        catch (DbUpdateException exception) when (IsDuplicateDepartmentCode(exception))
        {
            ModelState.AddModelError(
                "Input.DepartmentCode",
                "This Department Code already exists for the selected company."
            );
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            SelectedMode = isNew ? "add" : "edit";
            SelectedDepartment = isNew ? null : department;
            return Page();
        }

        SuccessMessage = isNew
            ? $"{department.DepartmentName} was added successfully."
            : $"{department.DepartmentName} was updated successfully.";
        return RedirectToPage("/Dashboard/Department", new { roleDashboard });
    }

    public async Task<IActionResult> OnPostToggleStatusAsync(
        string roleDashboard,
        long departmentId,
        string? rowVersion,
        CancellationToken cancellationToken
    )
    {
        var accessResult = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (accessResult is not null)
            return accessResult;
        if (!CanEdit)
            return Forbid();

        await departmentSchema.EnsureReadyAsync(cancellationToken);
        var department = await FindDepartmentAsync(departmentId, cancellationToken);
        if (department is null)
            return NotFound();

        if (string.IsNullOrWhiteSpace(rowVersion))
        {
            ErrorMessage = "Refresh this record before changing its status.";
            return RedirectToPage("/Dashboard/Department", new { roleDashboard });
        }
        if (!string.IsNullOrWhiteSpace(rowVersion))
        {
            try
            {
                db.Entry(department).Property(value => value.RowVersion).OriginalValue =
                    Convert.FromBase64String(rowVersion);
            }
            catch (FormatException)
            {
                ErrorMessage = "The department record is out of date. Refresh and try again.";
                return RedirectToPage("/Dashboard/Department", new { roleDashboard });
            }
        }

        department.IsActive = !department.IsActive;
        department.UpdatedAt = DateTimeOffset.UtcNow;
        department.UpdatedBy = GetAuthenticatedUserId();

        try
        {
            await setupWriter.SaveAsync(cancellationToken);
            SuccessMessage =
                $"{department.DepartmentName} is now {(department.IsActive ? "active" : "inactive")}.";
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear();
            ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/Department", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = "The department was changed by another user. Refresh and try again.";
        }

        return RedirectToPage("/Dashboard/Department", new { roleDashboard });
    }

    private async Task<IActionResult?> ValidateDashboardAccessAsync(
        string roleDashboard,
        CancellationToken cancellationToken
    )
    {
        _roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition =
            (await navigation.GetDefinitionAsync(User, cancellationToken))
            ?? catalog.FindByRoleCode(_roleCode)!;
        if (Definition is null)
            return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
            return LocalRedirect(dashboardResolver.Resolve(_roleCode));

        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(
                User,
                "department",
                cancellationToken
            );
            if (access is null)
                return Forbid();
            CanCreate = access.CanCreate;
            CanEdit = access.CanEdit;
        }
        else
        {
            if (
                _roleCode
                is not ("SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER" or "MANAGER_SUPERVISOR")
            )
                return Forbid();
            CanCreate = CanEdit = _roleCode is "SUPER_ADMIN" or "HR_MANAGER";
        }

        IsSupportOnly = _roleCode == "SYSTEM_DEVELOPER" && !CanManage;
        IsOwnDepartmentOnly = _roleCode == "MANAGER_SUPERVISOR";
        AccessLabel =
            CanManage ? "View / Manage"
            : IsSupportOnly ? "Technical support / View"
            : IsOwnDepartmentOnly ? "Own department / View"
            : "View only";

        _companyId = User.GetCompanyId();
        if (!_companyId.HasValue)
            return Forbid();
        if (_companyId.HasValue)
            CompanyFilter = _companyId.Value;

        if (IsOwnDepartmentOnly)
        {
            var employeeId = GetAuthenticatedEmployeeId();
            _ownDepartmentId = employeeId.HasValue
                ? await db
                    .Employees.AsNoTracking()
                    .Where(employee =>
                        employee.Id == employeeId.Value && employee.DeletedAt == null
                    )
                    .Select(employee => (long?)employee.DepartmentId)
                    .SingleOrDefaultAsync(cancellationToken)
                : null;
        }

        return null;
    }

    private async Task LoadReferenceDataAsync(CancellationToken cancellationToken)
    {
        Companies = await db
            .Companies.AsNoTracking()
            .Where(company =>
                company.DeletedAt == null && (_companyId == null || company.Id == _companyId)
            )
            .OrderByDescending(company => company.IsActive)
            .ThenBy(company => company.CompanyName)
            .ToListAsync(cancellationToken);

        Branches = await db
            .BranchSites.AsNoTracking()
            .Where(branch =>
                branch.DeletedAt == null && (_companyId == null || branch.CompanyId == _companyId)
            )
            .OrderByDescending(branch => branch.IsActive)
            .ThenBy(branch => branch.SiteName)
            .ToListAsync(cancellationToken);

        ParentDepartments = await db
            .Departments.AsNoTracking()
            .Where(department =>
                department.DeletedAt == null
                && (_companyId == null || department.CompanyId == _companyId)
            )
            .OrderBy(department => department.DepartmentName)
            .ToListAsync(cancellationToken);

        DepartmentHeads = await db
            .Employees.AsNoTracking()
            .Where(employee =>
                employee.DeletedAt == null
                && employee.IsActive
                && (_companyId == null || employee.CompanyId == _companyId)
            )
            .OrderBy(employee => employee.FullName)
            .ToListAsync(cancellationToken);
    }

    private IQueryable<Department> ApplyRoleScope(IQueryable<Department> query)
    {
        if (_companyId.HasValue)
            query = query.Where(department => department.CompanyId == _companyId.Value);
        if (IsOwnDepartmentOnly)
        {
            query = _ownDepartmentId.HasValue
                ? query.Where(department => department.Id == _ownDepartmentId.Value)
                : query.Where(department => false);
        }

        return query;
    }

    private async Task LoadListAsync(CancellationToken cancellationToken)
    {
        var allDepartments = ApplyRoleScope(
            db.Departments.AsNoTracking()
                .Include(department => department.Company)
                .Include(department => department.Branch)
                .Include(department => department.ParentDepartment)
                .Include(department => department.DepartmentHead)
                .Where(department => department.DeletedAt == null)
        );

        TotalDepartments = await allDepartments.CountAsync(cancellationToken);
        ActiveDepartments = await allDepartments.CountAsync(
            department => department.IsActive,
            cancellationToken
        );
        InactiveDepartments = TotalDepartments - ActiveDepartments;

        var query = allDepartments;
        var normalizedSearch = Search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            var pattern = $"%{normalizedSearch}%";
            query = query.Where(department =>
                EF.Functions.Like(department.DepartmentCode, pattern)
                || EF.Functions.Like(department.DepartmentName, pattern)
                || (
                    department.Description != null
                    && EF.Functions.Like(department.Description, pattern)
                )
                || EF.Functions.Like(department.Company.CompanyName, pattern)
                || (
                    department.Branch != null
                    && EF.Functions.Like(department.Branch.SiteName, pattern)
                )
            );
        }

        if (string.Equals(Status, "active", StringComparison.OrdinalIgnoreCase))
            query = query.Where(department => department.IsActive);
        else if (string.Equals(Status, "inactive", StringComparison.OrdinalIgnoreCase))
            query = query.Where(department => !department.IsActive);
        else
            Status = "all";

        if (CompanyFilter.HasValue)
            query = query.Where(department => department.CompanyId == CompanyFilter.Value);
        if (BranchFilter.HasValue)
            query = query.Where(department => department.BranchId == BranchFilter.Value);

        FilteredCount = await query.CountAsync(cancellationToken);
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        Departments = await query
            .OrderBy(department => department.Company.CompanyName)
            .ThenBy(department => department.Branch!.SiteName)
            .ThenBy(department => department.DepartmentName)
            .Skip((PageNumber - 1) * _pageSize)
            .Take(_pageSize)
            .ToListAsync(cancellationToken);
    }

    private async Task LoadRuntimeParametersAsync(CancellationToken cancellationToken)
    {
        _runtimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        _pageSize = _runtimeParameters.DefaultPageSize;
    }

    private Task<Department?> FindDepartmentAsync(long? id, CancellationToken cancellationToken)
    {
        if (!id.HasValue)
            return Task.FromResult<Department?>(null);
        return ApplyRoleScope(
                db.Departments.Include(department => department.Company)
                    .Include(department => department.Branch)
                    .Include(department => department.ParentDepartment)
                    .Include(department => department.DepartmentHead)
                    .Where(department => department.DeletedAt == null)
            )
            .FirstOrDefaultAsync(department => department.Id == id.Value, cancellationToken);
    }

    private async Task ValidateBusinessRulesAsync(CancellationToken cancellationToken)
    {
        var company = await db
            .Companies.AsNoTracking()
            .FirstOrDefaultAsync(
                value =>
                    (!_companyId.HasValue || value.Id == _companyId.Value)
                    && value.Id == Input.CompanyId
                    && value.DeletedAt == null,
                cancellationToken
            );
        if (company is null)
            ModelState.AddModelError("Input.CompanyId", "Select an existing company.");
        else if (!company.IsActive && !Input.Id.HasValue)
            ModelState.AddModelError(
                "Input.CompanyId",
                "New departments can only be added to an active company."
            );

        var branchIsValid = await db
            .BranchSites.AsNoTracking()
            .AnyAsync(
                branch =>
                    branch.Id == Input.BranchId
                    && branch.CompanyId == Input.CompanyId
                    && branch.DeletedAt == null
                    && (branch.IsActive || Input.Id.HasValue),
                cancellationToken
            );
        if (!branchIsValid)
            ModelState.AddModelError(
                "Input.BranchId",
                "Select a branch / site that belongs to the selected company."
            );

        if (
            await db.Departments.AnyAsync(
                department =>
                    department.DeletedAt == null
                    && department.CompanyId == Input.CompanyId
                    && department.DepartmentCode == Input.DepartmentCode
                    && department.Id != Input.Id,
                cancellationToken
            )
        )
        {
            ModelState.AddModelError(
                "Input.DepartmentCode",
                "This Department Code already exists for the selected company."
            );
        }

        if (Input.ParentDepartmentId.HasValue)
        {
            var hierarchy = await db
                .Departments.AsNoTracking()
                .Where(department =>
                    department.DeletedAt == null
                    && department.CompanyId == Input.CompanyId
                    && department.BranchId == Input.BranchId
                )
                .Select(department => new { department.Id, department.ParentDepartmentId })
                .ToDictionaryAsync(
                    department => department.Id,
                    department => department.ParentDepartmentId,
                    cancellationToken
                );

            if (!hierarchy.ContainsKey(Input.ParentDepartmentId.Value))
            {
                ModelState.AddModelError(
                    "Input.ParentDepartmentId",
                    "Select a department from the same company and branch / site."
                );
            }
            else
            {
                var cursor = Input.ParentDepartmentId;
                var visited = new HashSet<long>();
                while (cursor.HasValue && visited.Add(cursor.Value))
                {
                    if (Input.Id.HasValue && cursor.Value == Input.Id.Value)
                    {
                        ModelState.AddModelError(
                            "Input.ParentDepartmentId",
                            "A department hierarchy cannot contain a cycle."
                        );
                        break;
                    }
                    cursor = hierarchy.GetValueOrDefault(cursor.Value);
                }
            }
        }

        if (Input.DepartmentHeadId.HasValue)
        {
            var validHead = await db
                .Employees.AsNoTracking()
                .AnyAsync(
                    employee =>
                        employee.Id == Input.DepartmentHeadId.Value
                        && employee.CompanyId == Input.CompanyId
                        && employee.BranchId == Input.BranchId
                        && employee.IsActive
                        && employee.DeletedAt == null,
                    cancellationToken
                );
            if (!validHead)
                ModelState.AddModelError(
                    "Input.DepartmentHeadId",
                    "Select an active employee from the chosen company and branch / site."
                );
        }
    }

    private void NormalizeInput()
    {
        Input.DepartmentCode = Input.DepartmentCode?.Trim().ToUpperInvariant() ?? string.Empty;
        Input.DepartmentName = Input.DepartmentName?.Trim() ?? string.Empty;
        Input.Description = string.IsNullOrWhiteSpace(Input.Description)
            ? null
            : Input.Description.Trim();
    }

    private void ApplyInput(Department department)
    {
        department.CompanyId = Input.CompanyId;
        department.BranchId = Input.BranchId;
        department.DepartmentCode = Input.DepartmentCode;
        department.DepartmentName = Input.DepartmentName;
        department.ParentDepartmentId = Input.ParentDepartmentId;
        department.DepartmentHeadId = Input.DepartmentHeadId;
        department.Description = Input.Description;
        department.EffectiveDate = Input.EffectiveDate;
        department.IsActive = Input.IsActive;
    }

    private bool TrySetSubmittedRowVersion(Department department)
    {
        if (string.IsNullOrWhiteSpace(Input.RowVersion))
        {
            ModelState.AddModelError(string.Empty, "Refresh this record before saving.");
            return false;
        }
        try
        {
            db.Entry(department).Property(value => value.RowVersion).OriginalValue =
                Convert.FromBase64String(Input.RowVersion);
            return true;
        }
        catch (FormatException)
        {
            ModelState.AddModelError(
                string.Empty,
                "The department record is out of date. Refresh and try again."
            );
            return false;
        }
    }

    private long? GetAuthenticatedUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var value) ? value : null;

    private long? GetAuthenticatedEmployeeId() =>
        long.TryParse(User.FindFirstValue("employee_id"), out var value) ? value : null;

    private static bool IsDuplicateDepartmentCode(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains(
            "UQ_departments_company_code",
            StringComparison.OrdinalIgnoreCase
        ) == true
        || exception.InnerException?.Message.Contains(
            "duplicate",
            StringComparison.OrdinalIgnoreCase
        ) == true;

    public sealed class DepartmentInput
    {
        public long? Id { get; set; }

        [Required(ErrorMessage = "Department Code is required.")]
        [StringLength(50)]
        [RegularExpression(
            "^[A-Za-z0-9][A-Za-z0-9-]*$",
            ErrorMessage = "Use letters, numbers and hyphens only."
        )]
        public string DepartmentCode { get; set; } = string.Empty;

        [Required(ErrorMessage = "Department Name is required.")]
        [StringLength(200)]
        public string DepartmentName { get; set; } = string.Empty;

        [Range(1, long.MaxValue, ErrorMessage = "Select a company.")]
        public long CompanyId { get; set; }

        [Range(1, long.MaxValue, ErrorMessage = "Select a branch / site.")]
        public long BranchId { get; set; }

        public long? ParentDepartmentId { get; set; }
        public long? DepartmentHeadId { get; set; }

        [StringLength(1000)]
        public string? Description { get; set; }

        [Required(ErrorMessage = "Effective Date is required.")]
        public DateOnly? EffectiveDate { get; set; }

        public bool IsActive { get; set; } = true;
        public string? RowVersion { get; set; }

        public static DepartmentInput From(Department department) =>
            new()
            {
                Id = department.Id,
                DepartmentCode = department.DepartmentCode,
                DepartmentName = department.DepartmentName,
                CompanyId = department.CompanyId,
                BranchId = department.BranchId ?? 0,
                ParentDepartmentId = department.ParentDepartmentId,
                DepartmentHeadId = department.DepartmentHeadId,
                Description = department.Description,
                EffectiveDate = department.EffectiveDate,
                IsActive = department.IsActive,
                RowVersion = Convert.ToBase64String(department.RowVersion),
            };
    }
}
