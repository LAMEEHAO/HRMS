using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class JobGradeModel(
    HrmsDbContext db,
    IRoleDashboardCatalog catalog,
    IRoleDashboardResolver dashboardResolver,
    INavigationPermissionService navigation,
    IJobGradeSchemaService jobGradeSchema,
    ISystemParameterService systemParameters,
    HrSetupWriteService setupWriter) : PageModel
{
    private int _pageSize = SystemParameterRuntimeValues.Defaults.DefaultPageSize;
    private string _roleCode = string.Empty;
    private long? _companyId;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public IReadOnlyList<JobGrade> JobGrades { get; private set; } = [];
    public IReadOnlyDictionary<long, int> PositionCounts { get; private set; } = new Dictionary<long, int>();
    public JobGrade? SelectedJobGrade { get; private set; }
    public int SelectedPositionCount { get; private set; }
    public string SelectedMode { get; private set; } = string.Empty;
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanManage => CanCreate || CanEdit;
    public string AccessLabel { get; private set; } = "View only";
    public bool IsSupportOnly { get; private set; }
    public bool IsManagerViewOnly { get; private set; }
    public int TotalJobGrades { get; private set; }
    public int ActiveJobGrades { get; private set; }
    public int InactiveJobGrades { get; private set; }
    public int FilteredCount { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)_pageSize));

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty]
    public JobGradeInput Input { get; set; } = new();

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

        await jobGradeSchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        await LoadListAsync(cancellationToken);

        SelectedMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (SelectedMode == "add")
        {
            if (!CanCreate) return Forbid();
            var nextLevel = await db.JobGrades.AsNoTracking()
                .Where(value => value.DeletedAt == null && value.CompanyAssignments.Any(assignment =>
                    assignment.CompanyId == _companyId && assignment.DeletedAt == null))
                .Select(value => (int?)value.GradeLevel)
                .MaxAsync(cancellationToken) ?? 0;
            Input = new JobGradeInput
            {
                GradeLevel = Math.Min(nextLevel + 1, 999),
                IsActive = true
            };
        }
        else if (SelectedMode is "edit" or "details")
        {
            if (SelectedMode == "edit" && !CanEdit) return Forbid();
            SelectedJobGrade = await FindJobGradeAsync(id, cancellationToken);
            if (SelectedJobGrade is null) return NotFound();
            var selectedAssignments = SelectedJobGrade.CompanyAssignments
                .Where(value => (!_companyId.HasValue || value.CompanyId == _companyId.Value) && value.DeletedAt == null)
                .ToArray();
            SelectedJobGrade.IsActive = selectedAssignments.Any(value => value.IsActive);
            SelectedPositionCount = await db.Positions.AsNoTracking().CountAsync(value =>
                value.JobGradeId == SelectedJobGrade.Id
                && (!_companyId.HasValue || value.CompanyId == _companyId.Value)
                && value.DeletedAt == null,
                cancellationToken);
            Input = JobGradeInput.From(SelectedJobGrade);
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

        await jobGradeSchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        NormalizeInput();
        await ValidateBusinessRulesAsync(cancellationToken);

        if (!ModelState.IsValid)
        {
            SelectedMode = Input.Id.HasValue ? "edit" : "add";
            await LoadListAsync(cancellationToken);
            if (Input.Id.HasValue) SelectedJobGrade = await FindJobGradeAsync(Input.Id, cancellationToken);
            return Page();
        }

        var now = DateTimeOffset.UtcNow;
        var userId = GetAuthenticatedUserId();
        var isNew = !Input.Id.HasValue;
        JobGrade jobGrade;

        if (isNew)
        {
            var nextId = await NextSequenceValueAsync("seq_job_grades", cancellationToken);
            jobGrade = new JobGrade
            {
                Id = nextId,
                CreatedAt = now,
                CreatedBy = userId
            };
            db.JobGrades.Add(jobGrade);
        }
        else
        {
            jobGrade = await FindJobGradeAsync(Input.Id, cancellationToken)
                ?? throw new InvalidOperationException("Job Grade no longer exists.");
            if (!TrySetSubmittedRowVersion(jobGrade))
            {
                await LoadListAsync(cancellationToken);
                SelectedMode = "edit";
                SelectedJobGrade = jobGrade;
                return Page();
            }
        }

        ApplyInput(jobGrade, isNew);
        jobGrade.UpdatedAt = now;
        jobGrade.UpdatedBy = userId;
        await SynchronizeCompanyAssignmentsAsync(jobGrade, now, userId, cancellationToken);

        try
        {
            await setupWriter.SaveAsync(cancellationToken);
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear();
            ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/JobGrade", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError(string.Empty, "This Job Grade was updated by another user. Refresh and try again.");
            await LoadListAsync(cancellationToken);
            SelectedMode = "edit";
            SelectedJobGrade = await FindJobGradeAsync(jobGrade.Id, cancellationToken);
            return Page();
        }
        catch (DbUpdateException exception) when (IsDuplicateGradeCode(exception))
        {
            ModelState.AddModelError("Input.GradeCode", "This Grade Code already exists.");
            await LoadListAsync(cancellationToken);
            SelectedMode = isNew ? "add" : "edit";
            SelectedJobGrade = isNew ? null : jobGrade;
            return Page();
        }

        SuccessMessage = isNew
            ? $"{jobGrade.GradeCode} · {jobGrade.GradeName} was added successfully."
            : $"{jobGrade.GradeCode} · {jobGrade.GradeName} was updated successfully.";
        return RedirectToPage("/Dashboard/JobGrade", new { roleDashboard });
    }

    public async Task<IActionResult> OnPostToggleStatusAsync(
        string roleDashboard,
        long jobGradeId,
        string? rowVersion,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (!CanEdit) return Forbid();

        await jobGradeSchema.EnsureReadyAsync(cancellationToken);
        var jobGrade = await FindJobGradeAsync(jobGradeId, cancellationToken);
        if (jobGrade is null) return NotFound();

        if (string.IsNullOrWhiteSpace(rowVersion)) { ErrorMessage = "Refresh this record before changing its status."; return RedirectToPage("/Dashboard/JobGrade", new { roleDashboard }); }
        if (!string.IsNullOrWhiteSpace(rowVersion))
        {
            try
            {
                db.Entry(jobGrade).Property(value => value.RowVersion).OriginalValue = Convert.FromBase64String(rowVersion);
            }
            catch (FormatException)
            {
                ErrorMessage = "The Job Grade record is out of date. Refresh and try again.";
                return RedirectToPage("/Dashboard/JobGrade", new { roleDashboard });
            }
        }

        var now = DateTimeOffset.UtcNow;
        var userId = GetAuthenticatedUserId();
        var companyAssignment = jobGrade.CompanyAssignments
            .First(value => value.CompanyId == _companyId!.Value && value.DeletedAt == null);
        companyAssignment.IsActive = !companyAssignment.IsActive;
        jobGrade.UpdatedAt = now;
        jobGrade.UpdatedBy = userId;

        companyAssignment.UpdatedAt = now;
        companyAssignment.UpdatedBy = userId;

        try
        {
            await setupWriter.SaveAsync(cancellationToken);
            SuccessMessage = $"{jobGrade.GradeCode} is now {(companyAssignment.IsActive ? "active" : "inactive")} for the active company.";
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear();
            ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/JobGrade", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = "The Job Grade was changed by another user. Refresh and try again.";
        }

        return RedirectToPage("/Dashboard/JobGrade", new { roleDashboard });
    }

    public (decimal? Minimum, decimal? Maximum) GetSalaryRange(JobGrade jobGrade)
    {
        var assignments = jobGrade.CompanyAssignments
            .Where(value => (!_companyId.HasValue || value.CompanyId == _companyId.Value) && value.DeletedAt == null).ToArray();
        if (assignments.Length == 0 || assignments.All(value => value.MinimumSalary == 0 && value.MaximumSalary == 0))
            return (null, null);
        return (assignments.Min(value => value.MinimumSalary), assignments.Max(value => value.MaximumSalary));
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
            var access = await navigation.GetModuleAccessAsync(User, "job-grade", cancellationToken);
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
        AccessLabel = CanManage ? "View / Manage" : IsSupportOnly ? "Technical support / View" : "View only";
        _companyId = User.GetCompanyId();
        if (!_companyId.HasValue) return Forbid();
        return null;
    }

    private async Task LoadListAsync(CancellationToken cancellationToken)
    {
        var allJobGrades = db.JobGrades.AsNoTracking()
            .Include(value => value.CompanyAssignments)
            .Where(value => value.DeletedAt == null && value.CompanyAssignments.Any(assignment =>
                (!_companyId.HasValue || assignment.CompanyId == _companyId.Value) && assignment.DeletedAt == null));

        TotalJobGrades = await allJobGrades.CountAsync(cancellationToken);
        ActiveJobGrades = await allJobGrades.CountAsync(value => value.CompanyAssignments.Any(assignment =>
            (!_companyId.HasValue || assignment.CompanyId == _companyId.Value)
            && assignment.DeletedAt == null && assignment.IsActive), cancellationToken);
        InactiveJobGrades = TotalJobGrades - ActiveJobGrades;

        var query = allJobGrades;
        var normalizedSearch = Search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            var pattern = $"%{normalizedSearch}%";
            query = query.Where(value =>
                EF.Functions.Like(value.GradeCode, pattern)
                || EF.Functions.Like(value.GradeName, pattern)
                || (value.Description != null && EF.Functions.Like(value.Description, pattern)));
        }

        FilteredCount = await query.CountAsync(cancellationToken);
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        JobGrades = await query
            .OrderBy(value => value.GradeLevel)
            .ThenBy(value => value.GradeCode)
            .Skip((PageNumber - 1) * _pageSize)
            .Take(_pageSize)
            .ToListAsync(cancellationToken);

        foreach (var grade in JobGrades)
        {
            grade.IsActive = grade.CompanyAssignments.Any(value =>
                (!_companyId.HasValue || value.CompanyId == _companyId.Value)
                && value.DeletedAt == null && value.IsActive);
        }

        var gradeIds = JobGrades.Select(value => value.Id).ToArray();
        PositionCounts = await db.Positions.AsNoTracking()
            .Where(value => gradeIds.Contains(value.JobGradeId)
                && (!_companyId.HasValue || value.CompanyId == _companyId.Value)
                && value.DeletedAt == null)
            .GroupBy(value => value.JobGradeId)
            .ToDictionaryAsync(group => group.Key, group => group.Count(), cancellationToken);
    }

    private async Task LoadRuntimeParametersAsync(CancellationToken cancellationToken) =>
        _pageSize = (await systemParameters.GetRuntimeValuesAsync(cancellationToken)).DefaultPageSize;

    private async Task<JobGrade?> FindJobGradeAsync(long? id, CancellationToken cancellationToken)
    {
        if (!id.HasValue) return null;
        return await db.JobGrades
            .Include(value => value.CompanyAssignments)
            .Where(value => value.DeletedAt == null && value.CompanyAssignments.Any(assignment =>
                (!_companyId.HasValue || assignment.CompanyId == _companyId.Value)
                && assignment.DeletedAt == null))
            .FirstOrDefaultAsync(value => value.Id == id.Value, cancellationToken);
    }

    private async Task ValidateBusinessRulesAsync(CancellationToken cancellationToken)
    {
        if (Input.MinimumSalary.HasValue != Input.MaximumSalary.HasValue)
            ModelState.AddModelError("Input.MaximumSalary", "Enter both Minimum Salary and Maximum Salary, or leave both blank.");
        if (Input.MinimumSalary.HasValue && Input.MaximumSalary < Input.MinimumSalary)
            ModelState.AddModelError("Input.MaximumSalary", "Maximum Salary must be greater than or equal to Minimum Salary.");

        if (await db.JobGrades.AnyAsync(value =>
                value.DeletedAt == null
                && value.GradeCode == Input.GradeCode
                && value.Id != Input.Id,
                cancellationToken))
        {
            ModelState.AddModelError("Input.GradeCode", "This Grade Code already exists.");
        }
    }

    private async Task SynchronizeCompanyAssignmentsAsync(
        JobGrade jobGrade,
        DateTimeOffset now,
        long? userId,
        CancellationToken cancellationToken)
    {
        var assignments = jobGrade.CompanyAssignments.Where(value => value.DeletedAt == null).ToDictionary(value => value.CompanyId);
        var minimumSalary = Input.MinimumSalary ?? 0;
        var maximumSalary = Input.MaximumSalary ?? 0;

        foreach (var companyId in new[] { _companyId!.Value })
        {
            if (!assignments.TryGetValue(companyId, out var assignment))
            {
                var nextId = await NextSequenceValueAsync("seq_company_job_grades", cancellationToken);
                assignment = new CompanyJobGrade
                {
                    Id = nextId,
                    CompanyId = companyId,
                    JobGradeId = jobGrade.Id,
                    CreatedAt = now,
                    CreatedBy = userId
                };
                db.CompanyJobGrades.Add(assignment);
            }

            assignment.MinimumSalary = minimumSalary;
            assignment.MaximumSalary = maximumSalary;
            assignment.IsActive = Input.IsActive;
            assignment.UpdatedAt = now;
            assignment.UpdatedBy = userId;
        }
    }

    private async Task<long> NextSequenceValueAsync(string sequenceName, CancellationToken cancellationToken)
    {
        if (sequenceName is not ("seq_job_grades" or "seq_company_job_grades"))
            throw new ArgumentOutOfRangeException(nameof(sequenceName));

        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose) await connection.OpenAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = $"SELECT NEXT VALUE FOR dbo.{sequenceName};";
            var result = await command.ExecuteScalarAsync(cancellationToken);
            return Convert.ToInt64(result);
        }
        finally
        {
            if (shouldClose) await connection.CloseAsync();
        }
    }

    private void NormalizeInput()
    {
        Input.GradeCode = Input.GradeCode?.Trim().ToUpperInvariant() ?? string.Empty;
        Input.GradeName = Input.GradeName?.Trim() ?? string.Empty;
        Input.Description = string.IsNullOrWhiteSpace(Input.Description) ? null : Input.Description.Trim();
    }

    private void ApplyInput(JobGrade jobGrade, bool isNew)
    {
        jobGrade.GradeCode = Input.GradeCode;
        jobGrade.GradeName = Input.GradeName;
        jobGrade.GradeLevel = Input.GradeLevel;
        jobGrade.Description = Input.Description;
        if (isNew) jobGrade.IsActive = true;
    }

    private bool TrySetSubmittedRowVersion(JobGrade jobGrade)
    {
        if (string.IsNullOrWhiteSpace(Input.RowVersion)) { ModelState.AddModelError(string.Empty, "Refresh this record before saving."); return false; }
        try
        {
            db.Entry(jobGrade).Property(value => value.RowVersion).OriginalValue = Convert.FromBase64String(Input.RowVersion);
            return true;
        }
        catch (FormatException)
        {
            ModelState.AddModelError(string.Empty, "The Job Grade record is out of date. Refresh and try again.");
            return false;
        }
    }

    private long? GetAuthenticatedUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var value) ? value : null;

    private static bool IsDuplicateGradeCode(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains("UQ_job_grades_code", StringComparison.OrdinalIgnoreCase) == true
        || exception.InnerException?.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) == true;

    public sealed class JobGradeInput
    {
        public long? Id { get; set; }

        [Required(ErrorMessage = "Grade Code is required.")]
        [StringLength(50)]
        [RegularExpression("^[A-Za-z0-9][A-Za-z0-9-]*$", ErrorMessage = "Use letters, numbers and hyphens only.")]
        public string GradeCode { get; set; } = string.Empty;

        [Required(ErrorMessage = "Grade Name is required.")]
        [StringLength(200)]
        public string GradeName { get; set; } = string.Empty;

        [Range(1, 999, ErrorMessage = "Grade Level must be between 1 and 999.")]
        public int GradeLevel { get; set; }

        [StringLength(2000)]
        public string? Description { get; set; }

        [Range(typeof(decimal), "0", "999999999999.99", ErrorMessage = "Minimum Salary cannot be negative.")]
        public decimal? MinimumSalary { get; set; }

        [Range(typeof(decimal), "0", "999999999999.99", ErrorMessage = "Maximum Salary cannot be negative.")]
        public decimal? MaximumSalary { get; set; }

        public bool IsActive { get; set; } = true;
        public string? RowVersion { get; set; }

        public static JobGradeInput From(JobGrade jobGrade)
        {
            var assignments = jobGrade.CompanyAssignments.Where(value => value.DeletedAt == null).ToArray();
            var salaryUnset = assignments.Length == 0 || assignments.All(value => value.MinimumSalary == 0 && value.MaximumSalary == 0);
            return new JobGradeInput
            {
                Id = jobGrade.Id,
                GradeCode = jobGrade.GradeCode,
                GradeName = jobGrade.GradeName,
                GradeLevel = jobGrade.GradeLevel,
                Description = jobGrade.Description,
                MinimumSalary = salaryUnset ? null : assignments.Min(value => value.MinimumSalary),
                MaximumSalary = salaryUnset ? null : assignments.Max(value => value.MaximumSalary),
                IsActive = jobGrade.IsActive,
                RowVersion = Convert.ToBase64String(jobGrade.RowVersion)
            };
        }
    }
}
