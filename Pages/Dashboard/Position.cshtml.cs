using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class PositionModel(
    HrmsDbContext db,
    IRoleDashboardCatalog catalog,
    IRoleDashboardResolver dashboardResolver,
    INavigationPermissionService navigation,
    IPositionSchemaService positionSchema,
    ISystemParameterService systemParameters,
    HrSetupWriteService setupWriter) : PageModel
{
    private int _pageSize = SystemParameterRuntimeValues.Defaults.DefaultPageSize;
    private SystemParameterRuntimeValues _runtimeParameters = SystemParameterRuntimeValues.Defaults;
    private string _roleCode = string.Empty;
    private long? _companyId;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public IReadOnlyList<Position> Positions { get; private set; } = [];
    public IReadOnlyList<Department> Departments { get; private set; } = [];
    public IReadOnlyList<JobGrade> JobGrades { get; private set; } = [];
    public IReadOnlyList<CompanyJobGrade> AvailableJobGrades { get; private set; } = [];
    public IReadOnlyList<Position> ReportingPositions { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> EmploymentCategories { get; private set; } = [];
    public IReadOnlyDictionary<long, int> OccupiedHeadcounts { get; private set; } = new Dictionary<long, int>();
    public Position? SelectedPosition { get; private set; }
    public int SelectedOccupiedHeadcount { get; private set; }
    public string SelectedMode { get; private set; } = string.Empty;
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanManage => CanCreate || CanEdit;
    public string AccessLabel { get; private set; } = Loc.T("View only");
    public bool IsSupportOnly { get; private set; }
    public bool IsManagerViewOnly { get; private set; }
    public int TotalPositions { get; private set; }
    public int ActivePositions { get; private set; }
    public int InactivePositions { get; private set; }
    public int FilteredCount { get; private set; }
    public Dictionary<long, int> HighestActiveGradeByCompany { get; private set; } = [];
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)_pageSize));

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public long? DepartmentFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? JobGradeFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty]
    public PositionInput Input { get; set; } = new();

    [TempData]
    public string? SuccessMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(
        string roleDashboard,
        string? mode,
        long? id,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (accessResult is not null) return accessResult;

        await positionSchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        await LoadReferenceDataAsync(cancellationToken);
        await LoadListAsync(cancellationToken);

        SelectedMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (SelectedMode == "add")
        {
            if (!CanCreate) return Forbid();
            var department = DepartmentFilter.HasValue
                ? Departments.FirstOrDefault(value => value.Id == DepartmentFilter.Value)
                : (_companyId.HasValue
                    ? Departments.FirstOrDefault(value => value.CompanyId == _companyId.Value && value.IsActive)
                    : null)
                    ?? Departments.FirstOrDefault(value => value.IsActive);
            var category = EmploymentCategories.FirstOrDefault(value => value.ValueCode == "FULL_TIME")
                ?? EmploymentCategories.FirstOrDefault();
            Input = new PositionInput
            {
                IsActive = true,
                MinimumHeadcount = 0,
                MaximumHeadcount = 1,
                DepartmentId = department?.Id ?? 0,
                JobGradeId = department is null
                    ? 0
                    : AvailableJobGrades.FirstOrDefault(value => value.CompanyId == department.CompanyId)?.JobGradeId ?? 0,
                EmploymentCategoryId = category?.Id ?? 0
            };
        }
        else if (SelectedMode is "edit" or "details")
        {
            if (SelectedMode == "edit" && !CanEdit) return Forbid();
            SelectedPosition = await FindPositionAsync(id, cancellationToken);
            if (SelectedPosition is null) return NotFound();
            SelectedOccupiedHeadcount = await db.Employees.AsNoTracking().CountAsync(value =>
                value.PositionId == SelectedPosition.Id && value.IsActive && value.DeletedAt == null,
                cancellationToken);
            Input = PositionInput.From(SelectedPosition);
        }
        else
        {
            SelectedMode = string.Empty;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var accessResult = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (Input.Id.HasValue ? !CanEdit : !CanCreate) return Forbid();

        await positionSchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        NormalizeInput();
        var companyId = await ValidateBusinessRulesAsync(cancellationToken);

        if (!ModelState.IsValid || !companyId.HasValue)
        {
            SelectedMode = Input.Id.HasValue ? "edit" : "add";
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            if (Input.Id.HasValue) SelectedPosition = await FindPositionAsync(Input.Id, cancellationToken);
            return Page();
        }

        var now = DateTimeOffset.UtcNow;
        var userId = GetAuthenticatedUserId();
        var isNew = !Input.Id.HasValue;
        Position position;

        if (isNew)
        {
            position = new Position
            {
                CreatedAt = now,
                CreatedBy = userId
            };
            db.Positions.Add(position);
        }
        else
        {
            position = await FindPositionAsync(Input.Id, cancellationToken)
                ?? throw new InvalidOperationException("Position no longer exists.");
            if (!TrySetSubmittedRowVersion(position))
            {
                await LoadReferenceDataAsync(cancellationToken);
                await LoadListAsync(cancellationToken);
                SelectedMode = "edit";
                SelectedPosition = position;
                return Page();
            }
        }

        ApplyInput(position, companyId.Value);
        position.UpdatedAt = now;
        position.UpdatedBy = userId;

        try
        {
            await setupWriter.SaveAsync(cancellationToken);
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear(); ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/Position", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError(string.Empty, Loc.T("This position was updated by another user. Refresh and try again."));
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            SelectedMode = "edit";
            SelectedPosition = await FindPositionAsync(position.Id, cancellationToken);
            return Page();
        }
        catch (DbUpdateException exception) when (IsDuplicatePositionCode(exception))
        {
            ModelState.AddModelError("Input.PositionCode", Loc.T("This Position Code already exists for the selected company."));
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            SelectedMode = isNew ? "add" : "edit";
            SelectedPosition = isNew ? null : position;
            return Page();
        }

        SuccessMessage = isNew
            ? Loc.T("{0} was added successfully.", position.PositionTitle)
            : Loc.T("{0} was updated successfully.", position.PositionTitle);
        return RedirectToPage("/Dashboard/Position", new { roleDashboard });
    }

    public async Task<IActionResult> OnPostToggleStatusAsync(
        string roleDashboard,
        long positionId,
        string? rowVersion,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (!CanEdit) return Forbid();

        await positionSchema.EnsureReadyAsync(cancellationToken);
        var position = await FindPositionAsync(positionId, cancellationToken);
        if (position is null) return NotFound();

        if (!HrMasterConcurrency.Apply(db.Entry(position), rowVersion))
        {
            ErrorMessage = Loc.T("Refresh this record before changing its status. A valid version is required.");
            return RedirectToPage("/Dashboard/Position", new { roleDashboard });
        }

        position.IsActive = !position.IsActive;
        position.UpdatedAt = DateTimeOffset.UtcNow;
        position.UpdatedBy = GetAuthenticatedUserId();

        try
        {
            await setupWriter.SaveAsync(cancellationToken);
            SuccessMessage = position.IsActive ? Loc.T("{0} is now active.", position.PositionTitle) : Loc.T("{0} is now inactive.", position.PositionTitle);
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear(); ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/Position", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = Loc.T("The position was changed by another user. Refresh and try again.");
        }

        return RedirectToPage("/Dashboard/Position", new { roleDashboard });
    }

    private async Task<IActionResult?> ValidateDashboardAccessAsync(
        string roleDashboard,
        CancellationToken cancellationToken)
    {
        _roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))
            ?? catalog.FindByRoleCode(_roleCode)!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
            return LocalRedirect(dashboardResolver.Resolve(_roleCode));

        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(User, "position", cancellationToken);
            if (access is null) return Forbid();
            CanCreate = access.CanCreate;
            CanEdit = access.CanEdit;
        }
        else
        {
            if (_roleCode is not ("SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER" or "MANAGER_SUPERVISOR")) return Forbid();
            CanCreate = CanEdit = _roleCode is "SUPER_ADMIN" or "HR_MANAGER";
        }

        IsSupportOnly = _roleCode == "SYSTEM_DEVELOPER" && !CanManage;
        IsManagerViewOnly = _roleCode == "MANAGER_SUPERVISOR";
        AccessLabel = CanManage ? Loc.T("View / Manage") : IsSupportOnly ? Loc.T("Technical support / View") : Loc.T("View only");
        _companyId = User.GetCompanyId();
        if (!_companyId.HasValue) return Forbid();
        return null;
    }

    private async Task LoadReferenceDataAsync(CancellationToken cancellationToken)
    {
        Departments = await db.Departments.AsNoTracking()
            .Include(value => value.Company)
            .Where(value => value.DeletedAt == null
                && (_companyId == null || value.CompanyId == _companyId))
            .OrderByDescending(value => value.IsActive)
            .ThenBy(value => value.Company.CompanyName)
            .ThenBy(value => value.DepartmentName)
            .ToListAsync(cancellationToken);

        JobGrades = await db.JobGrades.AsNoTracking()
            .Where(value => value.DeletedAt == null && value.CompanyAssignments.Any(assignment =>
                (_companyId == null || assignment.CompanyId == _companyId) && assignment.DeletedAt == null))
            .OrderBy(value => value.GradeLevel)
            .ThenBy(value => value.GradeCode)
            .ToListAsync(cancellationToken);

        AvailableJobGrades = await db.CompanyJobGrades.AsNoTracking()
            .Include(value => value.JobGrade)
            .Where(value => (_companyId == null || value.CompanyId == _companyId)
                && value.DeletedAt == null && value.JobGrade.DeletedAt == null)
            .OrderBy(value => value.JobGrade.GradeLevel)
            .ToListAsync(cancellationToken);

        ReportingPositions = await db.Positions.AsNoTracking()
            .Include(value => value.Department)
            .Include(value => value.JobGrade)
            .Where(value => value.DeletedAt == null
                && (_companyId == null || value.CompanyId == _companyId))
            .OrderByDescending(value => value.IsActive)
            .ThenBy(value => value.PositionTitle)
            .ToListAsync(cancellationToken);

        var activeEmployeeMaxByCompany = await db.Employees.AsNoTracking()
            .Where(value => value.IsActive && value.DeletedAt == null
                && (_companyId == null || value.CompanyId == _companyId))
            .GroupBy(value => value.CompanyId)
            .Select(group => new { CompanyId = group.Key, MaxLevel = group.Max(x => x.JobGrade.GradeLevel) })
            .ToDictionaryAsync(x => x.CompanyId, x => x.MaxLevel, cancellationToken);

        HighestActiveGradeByCompany = AvailableJobGrades
            .Where(value => value.IsActive && value.JobGrade.IsActive)
            .GroupBy(value => value.CompanyId)
            .ToDictionary(
                group => group.Key,
                group => activeEmployeeMaxByCompany.TryGetValue(group.Key, out var maxActive) && maxActive > 0
                    ? maxActive
                    : group.Max(x => x.JobGrade.GradeLevel));

        EmploymentCategories = await db.ReferenceValues.AsNoTracking()
            .Where(value => value.ReferenceType.TypeCode == "EMPLOYMENT_TYPE"
                && value.IsActive
                && value.DeletedAt == null
                && (_companyId == null || value.CompanyId == null || value.CompanyId == _companyId))
            .OrderBy(value => value.SortOrder)
            .ThenBy(value => value.ValueName)
            .ToListAsync(cancellationToken);
    }

    private async Task LoadListAsync(CancellationToken cancellationToken)
    {
        var allPositions = db.Positions.AsNoTracking()
            .Include(value => value.Company)
            .Include(value => value.Department)
            .Include(value => value.JobGrade)
            .Include(value => value.ReportsToPosition)
            .Include(value => value.EmploymentCategory)
            .Where(value => value.DeletedAt == null
                && (_companyId == null || value.CompanyId == _companyId));

        TotalPositions = await allPositions.CountAsync(cancellationToken);
        ActivePositions = await allPositions.CountAsync(value => value.IsActive, cancellationToken);
        InactivePositions = TotalPositions - ActivePositions;

        var query = allPositions;
        var normalizedSearch = Search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            var pattern = $"%{normalizedSearch}%";
            query = query.Where(value =>
                EF.Functions.Like(value.PositionCode, pattern)
                || EF.Functions.Like(value.PositionTitle, pattern)
                || EF.Functions.Like(value.Department.DepartmentName, pattern)
                || EF.Functions.Like(value.JobGrade.GradeName, pattern)
                || (value.JobDescription != null && EF.Functions.Like(value.JobDescription, pattern)));
        }

        if (string.Equals(Status, "active", StringComparison.OrdinalIgnoreCase))
            query = query.Where(value => value.IsActive);
        else if (string.Equals(Status, "inactive", StringComparison.OrdinalIgnoreCase))
            query = query.Where(value => !value.IsActive);
        else
            Status = "all";

        if (DepartmentFilter.HasValue)
            query = query.Where(value => value.DepartmentId == DepartmentFilter.Value);
        if (JobGradeFilter.HasValue)
            query = query.Where(value => value.JobGradeId == JobGradeFilter.Value);

        FilteredCount = await query.CountAsync(cancellationToken);
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        Positions = await query
            .OrderBy(value => value.Company.CompanyName)
            .ThenBy(value => value.Department.DepartmentName)
            .ThenBy(value => value.PositionTitle)
            .Skip((PageNumber - 1) * _pageSize)
            .Take(_pageSize)
            .ToListAsync(cancellationToken);

        var positionIds = Positions.Select(value => value.Id).ToArray();
        OccupiedHeadcounts = await db.Employees.AsNoTracking()
            .Where(value => positionIds.Contains(value.PositionId) && value.IsActive && value.DeletedAt == null)
            .GroupBy(value => value.PositionId)
            .ToDictionaryAsync(group => group.Key, group => group.Count(), cancellationToken);
    }

    private async Task LoadRuntimeParametersAsync(CancellationToken cancellationToken)
    {
        _runtimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        _pageSize = _runtimeParameters.DefaultPageSize;
    }

    private Task<Position?> FindPositionAsync(long? id, CancellationToken cancellationToken)
    {
        if (!id.HasValue) return Task.FromResult<Position?>(null);
        return db.Positions
            .Include(value => value.Company)
            .Include(value => value.Department)
            .Include(value => value.JobGrade)
            .Include(value => value.ReportsToPosition)
            .Include(value => value.EmploymentCategory)
            .Where(value => value.DeletedAt == null
                && (_companyId == null || value.CompanyId == _companyId))
            .FirstOrDefaultAsync(value => value.Id == id.Value, cancellationToken);
    }

    private async Task<long?> ValidateBusinessRulesAsync(CancellationToken cancellationToken)
    {
        var department = await db.Departments.AsNoTracking()
            .FirstOrDefaultAsync(value => value.Id == Input.DepartmentId
                && (!_companyId.HasValue || value.CompanyId == _companyId.Value)
                && value.DeletedAt == null, cancellationToken);
        if (department is null)
        {
            ModelState.AddModelError("Input.DepartmentId", Loc.T("Select an existing department."));
            return null;
        }
        if (!department.IsActive && !Input.Id.HasValue)
            ModelState.AddModelError("Input.DepartmentId", Loc.T("New positions can only be added to an active department."));

        var gradeAvailable = await db.CompanyJobGrades.AsNoTracking().AnyAsync(value =>
            value.CompanyId == department.CompanyId
            && value.JobGradeId == Input.JobGradeId
            && value.IsActive
            && value.DeletedAt == null
            && value.JobGrade.IsActive
            && value.JobGrade.DeletedAt == null,
            cancellationToken);
        if (!gradeAvailable)
            ModelState.AddModelError("Input.JobGradeId", Loc.T("Select an active Job Grade available to the department's company."));

        var categoryValid = await db.ReferenceValues.AsNoTracking().AnyAsync(value =>
            value.Id == Input.EmploymentCategoryId
            && value.ReferenceType.TypeCode == "EMPLOYMENT_TYPE"
            && (value.CompanyId == null || value.CompanyId == department.CompanyId)
            && value.IsActive
            && value.DeletedAt == null,
            cancellationToken);
        if (!categoryValid)
            ModelState.AddModelError("Input.EmploymentCategoryId", Loc.T("Select an active employment category."));

        if (Input.MaximumHeadcount.HasValue && Input.MaximumHeadcount.Value < Input.MinimumHeadcount)
            ModelState.AddModelError("Input.MaximumHeadcount", Loc.T("Maximum Headcount must be greater than or equal to Minimum Headcount."));

        if (await db.Positions.AnyAsync(value =>
                value.DeletedAt == null
                && value.CompanyId == department.CompanyId
                && value.PositionCode == Input.PositionCode
                && value.Id != Input.Id,
                cancellationToken))
        {
            ModelState.AddModelError("Input.PositionCode", Loc.T("This Position Code already exists for the selected company."));
        }

        if (Input.ReportsToPositionId.HasValue)
        {
            var hierarchy = await db.Positions.AsNoTracking()
                .Where(value => value.DeletedAt == null && value.CompanyId == department.CompanyId)
                .Select(value => new { value.Id, value.ReportsToPositionId, GradeLevel = value.JobGrade.GradeLevel })
                .ToDictionaryAsync(value => value.Id, cancellationToken);

            if (!hierarchy.TryGetValue(Input.ReportsToPositionId.Value, out var reportingTarget))
            {
                ModelState.AddModelError("Input.ReportsToPositionId", Loc.T("Select a reporting position from the same company."));
            }
            else
            {
                var currentGradeLevel = await db.JobGrades.AsNoTracking()
                    .Where(g => g.Id == Input.JobGradeId && g.DeletedAt == null)
                    .Select(g => (int?)g.GradeLevel)
                    .SingleOrDefaultAsync(cancellationToken);
                if (currentGradeLevel.HasValue)
                {
                    var highestActive = await db.Employees.AsNoTracking()
                        .Where(e => e.CompanyId == department.CompanyId && e.IsActive && e.DeletedAt == null)
                        .Select(e => (int?)e.JobGrade.GradeLevel)
                        .MaxAsync(cancellationToken) ?? 0;
                    if (highestActive == 0)
                    {
                        highestActive = await db.CompanyJobGrades.AsNoTracking()
                            .Where(g => g.CompanyId == department.CompanyId && g.IsActive && g.DeletedAt == null && g.JobGrade.IsActive && g.JobGrade.DeletedAt == null)
                            .Select(g => (int?)g.JobGrade.GradeLevel)
                            .MaxAsync(cancellationToken) ?? 0;
                    }
                    if (!EmployeeLifecycleService.IsEligibleSupervisorGrade(reportingTarget.GradeLevel, currentGradeLevel.Value, highestActive))
                    {
                        ModelState.AddModelError("Input.ReportsToPositionId", reportingTarget.GradeLevel < currentGradeLevel.Value
                            ? Loc.T("Select a reporting position with a higher job grade than this position.")
                            : Loc.T("Only the highest active job grade tier can report to the same tier. Select a reporting position with a higher job grade."));
                    }
                }

                var cursor = Input.ReportsToPositionId;
                var visited = new HashSet<long>();
                while (cursor.HasValue && visited.Add(cursor.Value))
                {
                    if (Input.Id.HasValue && cursor.Value == Input.Id.Value)
                    {
                        ModelState.AddModelError("Input.ReportsToPositionId", Loc.T("A position reporting hierarchy cannot contain a cycle."));
                        break;
                    }
                    cursor = hierarchy.TryGetValue(cursor.Value, out var node) ? node.ReportsToPositionId : null;
                }
            }
        }

        return department.CompanyId;
    }

    private void NormalizeInput()
    {
        Input.PositionCode = Input.PositionCode?.Trim().ToUpperInvariant() ?? string.Empty;
        Input.PositionTitle = Input.PositionTitle?.Trim() ?? string.Empty;
        Input.JobDescription = string.IsNullOrWhiteSpace(Input.JobDescription) ? null : Input.JobDescription.Trim();
    }

    private void ApplyInput(Position position, long companyId)
    {
        position.CompanyId = companyId;
        position.DepartmentId = Input.DepartmentId;
        position.JobGradeId = Input.JobGradeId;
        position.PositionCode = Input.PositionCode;
        position.PositionTitle = Input.PositionTitle;
        position.ReportsToPositionId = Input.ReportsToPositionId;
        position.EmploymentCategoryId = Input.EmploymentCategoryId;
        position.JobDescription = Input.JobDescription;
        position.MinimumHeadcount = Input.MinimumHeadcount;
        position.MaximumHeadcount = Input.MaximumHeadcount;
        position.IsActive = Input.IsActive;
    }

    private bool TrySetSubmittedRowVersion(Position position)
    {
        if (HrMasterConcurrency.Apply(db.Entry(position), Input.RowVersion)) return true;
        ModelState.AddModelError(string.Empty, Loc.T("Refresh this record before saving. A valid version is required."));
        return false;
    }

    private long? GetAuthenticatedUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var value) ? value : null;

    private static bool IsDuplicatePositionCode(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains("UQ_positions_company_code", StringComparison.OrdinalIgnoreCase) == true
        || exception.InnerException?.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) == true;

    public sealed class PositionInput
    {
        public long? Id { get; set; }

        [Required(ErrorMessage = "Position Code is required.")]
        [StringLength(50)]
        [RegularExpression("^[A-Za-z0-9][A-Za-z0-9-]*$", ErrorMessage = "Use letters, numbers and hyphens only.")]
        public string PositionCode { get; set; } = string.Empty;

        [Required(ErrorMessage = "Position Title is required.")]
        [StringLength(200)]
        public string PositionTitle { get; set; } = string.Empty;

        [Range(1, long.MaxValue, ErrorMessage = "Select a department.")]
        public long DepartmentId { get; set; }

        [Range(1, long.MaxValue, ErrorMessage = "Select a Job Grade.")]
        public long JobGradeId { get; set; }

        public long? ReportsToPositionId { get; set; }

        [Range(1, long.MaxValue, ErrorMessage = "Select an employment category.")]
        public long EmploymentCategoryId { get; set; }

        [StringLength(4000)]
        public string? JobDescription { get; set; }

        [Range(0, 100000, ErrorMessage = "Minimum Headcount must be zero or greater.")]
        public int MinimumHeadcount { get; set; }

        [Required(ErrorMessage = "Maximum Headcount is required.")]
        [Range(1, 100000, ErrorMessage = "Maximum Headcount must be at least one.")]
        public int? MaximumHeadcount { get; set; }

        public bool IsActive { get; set; } = true;
        public string? RowVersion { get; set; }

        public static PositionInput From(Position position) => new()
        {
            Id = position.Id,
            PositionCode = position.PositionCode,
            PositionTitle = position.PositionTitle,
            DepartmentId = position.DepartmentId,
            JobGradeId = position.JobGradeId,
            ReportsToPositionId = position.ReportsToPositionId,
            EmploymentCategoryId = position.EmploymentCategoryId ?? 0,
            JobDescription = position.JobDescription,
            MinimumHeadcount = position.MinimumHeadcount,
            MaximumHeadcount = position.MaximumHeadcount,
            IsActive = position.IsActive,
            RowVersion = Convert.ToBase64String(position.RowVersion)
        };
    }
}
