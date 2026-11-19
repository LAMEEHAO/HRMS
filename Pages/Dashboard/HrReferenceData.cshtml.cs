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
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class HrReferenceDataModel(
    HrmsDbContext db,
    IRoleDashboardCatalog catalog,
    IRoleDashboardResolver dashboardResolver,
    INavigationPermissionService navigation,
    IReferenceDataSchemaService referenceDataSchema,
    ISystemParameterService systemParameters,
    HrSetupWriteService setupWriter) : PageModel
{
    private int _pageSize = SystemParameterRuntimeValues.Defaults.DefaultPageSize;
    private string _roleCode = string.Empty;
    private long? _companyId;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public IReadOnlyList<ReferenceValue> ReferenceValues { get; private set; } = [];
    public IReadOnlyList<ReferenceType> ReferenceTypes { get; private set; } = [];
    public IReadOnlyList<ReferenceTypeGroup> ReferenceTypeGroups { get; private set; } = [];
    public ReferenceValue? SelectedReferenceValue { get; private set; }
    public string SelectedMode { get; private set; } = string.Empty;
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanManage => CanCreate || CanEdit;
    public bool CanEditReference(ReferenceValue value) => CanEdit
        && (_companyId.HasValue ? value.CompanyId == _companyId.Value : value.CompanyId == null);
    public string AccessLabel { get; private set; } = Loc.T("View only");
    public bool IsSupportOnly { get; private set; }
    public int TotalReferenceValues { get; private set; }
    public int ActiveReferenceValues { get; private set; }
    public int InactiveReferenceValues { get; private set; }
    public int ReferenceTypeCount { get; private set; }
    public int FilteredCount { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)_pageSize));

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? ReferenceTypeFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty]
    public ReferenceValueInput Input { get; set; } = new();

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

        await referenceDataSchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        await LoadPageDataAsync(cancellationToken);

        SelectedMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (SelectedMode == "add")
        {
            if (!CanCreate) return Forbid();
            Input = new ReferenceValueInput
            {
                ReferenceTypeId = ReferenceTypeFilter
                    ?? ReferenceTypes.FirstOrDefault(value => value.IsActive)?.Id
                    ?? 0,
                DisplayOrder = 1,
                IsActive = true
            };
        }
        else if (SelectedMode is "edit" or "details")
        {
            if (SelectedMode == "edit" && !CanEdit) return Forbid();
            SelectedReferenceValue = await FindReferenceValueAsync(id, cancellationToken);
            if (SelectedReferenceValue is null) return NotFound();
            if (SelectedMode == "edit" && !CanEditReference(SelectedReferenceValue)) return Forbid();
            Input = ReferenceValueInput.From(SelectedReferenceValue);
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

        await referenceDataSchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        NormalizeInput();

        ReferenceValue? referenceValue = null;
        if (Input.Id.HasValue)
        {
            referenceValue = await FindReferenceValueAsync(Input.Id, cancellationToken);
            if (referenceValue is null) return NotFound();
            if (!CanEditReference(referenceValue)) return Forbid();

            // System codes are application contracts. Their labels, order,
            // description and status remain maintainable, but code/type do not.
            if (referenceValue.IsSystem)
            {
                Input.ReferenceTypeId = referenceValue.ReferenceTypeId;
                Input.ReferenceCode = referenceValue.ValueCode;
            }
        }

        await ValidateBusinessRulesAsync(cancellationToken);
        if (!ModelState.IsValid)
        {
            await PrepareInvalidFormAsync(referenceValue, cancellationToken);
            return Page();
        }

        var now = DateTimeOffset.UtcNow;
        var userId = GetAuthenticatedUserId();
        var isNew = referenceValue is null;

        if (isNew)
        {
            referenceValue = new ReferenceValue
            {
                Id = await NextSequenceValueAsync(cancellationToken),
                CompanyId = _companyId,
                IsSystem = false,
                CreatedAt = now,
                CreatedBy = userId
            };
            db.ReferenceValues.Add(referenceValue);
        }
        else if (!TrySetSubmittedRowVersion(referenceValue!))
        {
            await PrepareInvalidFormAsync(referenceValue, cancellationToken);
            return Page();
        }

        var savedReferenceValue = referenceValue!;
        ApplyInput(savedReferenceValue);
        savedReferenceValue.UpdatedAt = now;
        savedReferenceValue.UpdatedBy = userId;

        try
        {
            await setupWriter.SaveAsync(cancellationToken);
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear(); ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/HrReferenceData", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError(string.Empty, Loc.T("This reference value was updated by another user. Refresh and try again."));
            await PrepareInvalidFormAsync(savedReferenceValue, cancellationToken);
            return Page();
        }
        catch (DbUpdateException exception) when (IsDuplicateReferenceCode(exception))
        {
            ModelState.AddModelError("Input.ReferenceCode", Loc.T("This Reference Code already exists inside the selected Reference Type."));
            await PrepareInvalidFormAsync(isNew ? null : savedReferenceValue, cancellationToken);
            return Page();
        }

        SuccessMessage = isNew
            ? Loc.T("{0} · {1} was added successfully.", savedReferenceValue.ValueCode, savedReferenceValue.ValueName)
            : Loc.T("{0} · {1} was updated successfully.", savedReferenceValue.ValueCode, savedReferenceValue.ValueName);
        return RedirectToPage("/Dashboard/HrReferenceData", new { roleDashboard });
    }

    public async Task<IActionResult> OnPostToggleStatusAsync(
        string roleDashboard,
        long referenceValueId,
        string? rowVersion,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (!CanEdit) return Forbid();

        await referenceDataSchema.EnsureReadyAsync(cancellationToken);
        var referenceValue = await FindReferenceValueAsync(referenceValueId, cancellationToken);
        if (referenceValue is null) return NotFound();
        if (!CanEditReference(referenceValue)) return Forbid();

        if (!HrMasterConcurrency.Apply(db.Entry(referenceValue), rowVersion))
        {
            ErrorMessage = Loc.T("Refresh this record before changing its status. A valid version is required.");
            return RedirectToPage("/Dashboard/HrReferenceData", new { roleDashboard });
        }

        referenceValue.IsActive = !referenceValue.IsActive;
        referenceValue.UpdatedAt = DateTimeOffset.UtcNow;
        referenceValue.UpdatedBy = GetAuthenticatedUserId();

        try
        {
            await setupWriter.SaveAsync(cancellationToken);
            SuccessMessage = referenceValue.IsActive ? Loc.T("{0} is now active.", referenceValue.ValueCode) : Loc.T("{0} is now inactive.", referenceValue.ValueCode);
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear(); ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/HrReferenceData", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = Loc.T("The reference value was changed by another user. Refresh and try again.");
        }

        return RedirectToPage("/Dashboard/HrReferenceData", new { roleDashboard });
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
            var access = await navigation.GetModuleAccessAsync(User, "hr-reference-data", cancellationToken);
            if (access is null) return Forbid();
            CanCreate = access.CanCreate;
            CanEdit = access.CanEdit;
        }
        else
        {
            if (_roleCode is not ("SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER")) return Forbid();
            CanCreate = CanEdit = _roleCode is "SUPER_ADMIN" or "HR_MANAGER";
        }

        IsSupportOnly = _roleCode == "SYSTEM_DEVELOPER" && !CanManage;
        AccessLabel = CanManage ? Loc.T("View / Manage") : IsSupportOnly ? Loc.T("Technical support / View") : Loc.T("View only");
        _companyId = User.GetCompanyId();
        if (!_companyId.HasValue) return Forbid();
        return null;
    }

    private async Task LoadPageDataAsync(CancellationToken cancellationToken)
    {
        ReferenceTypes = await db.ReferenceTypes.AsNoTracking()
            .Where(value => value.DeletedAt == null)
            .OrderBy(value => value.Name)
            .ThenBy(value => value.TypeCode)
            .ToListAsync(cancellationToken);
        ReferenceTypeGroups = ReferenceTypes
            .GroupBy(value => GetReferenceTypeCategory(value.TypeCode))
            .OrderBy(group => group.Key.Order)
            .Select(group => new ReferenceTypeGroup(
                group.Key.Name,
                group.Key.Description,
                group.OrderBy(value => value.Name).ToArray()))
            .ToArray();

        var allValues = db.ReferenceValues.AsNoTracking()
            .Include(value => value.ReferenceType)
            .Where(value => value.DeletedAt == null && value.ReferenceType.DeletedAt == null
                && (_companyId == null
                    || value.CompanyId == _companyId
                    || (value.CompanyId == null && value.IsSystem)));

        TotalReferenceValues = await allValues.CountAsync(cancellationToken);
        ActiveReferenceValues = await allValues.CountAsync(value => value.IsActive, cancellationToken);
        InactiveReferenceValues = TotalReferenceValues - ActiveReferenceValues;
        ReferenceTypeCount = ReferenceTypes.Count;

        var query = allValues;
        var normalizedSearch = Search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            var pattern = $"%{normalizedSearch}%";
            query = query.Where(value =>
                EF.Functions.Like(value.ValueCode, pattern)
                || EF.Functions.Like(value.ValueName, pattern)
                || (value.Description != null && EF.Functions.Like(value.Description, pattern))
                || EF.Functions.Like(value.ReferenceType.Name, pattern)
                || EF.Functions.Like(value.ReferenceType.TypeCode, pattern));
        }

        if (ReferenceTypeFilter.HasValue)
            query = query.Where(value => value.ReferenceTypeId == ReferenceTypeFilter.Value);

        Status = (Status ?? "all").Trim().ToLowerInvariant();
        query = Status switch
        {
            "active" => query.Where(value => value.IsActive),
            "inactive" => query.Where(value => !value.IsActive),
            _ => query
        };

        FilteredCount = await query.CountAsync(cancellationToken);
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        ReferenceValues = await query
            .OrderBy(value => value.ReferenceType.Name)
            .ThenBy(value => value.SortOrder)
            .ThenBy(value => value.ValueName)
            .Skip((PageNumber - 1) * _pageSize)
            .Take(_pageSize)
            .ToListAsync(cancellationToken);
    }

    private async Task LoadRuntimeParametersAsync(CancellationToken cancellationToken) =>
        _pageSize = (await systemParameters.GetRuntimeValuesAsync(cancellationToken)).DefaultPageSize;

    private Task<ReferenceValue?> FindReferenceValueAsync(long? id, CancellationToken cancellationToken)
    {
        if (!id.HasValue) return Task.FromResult<ReferenceValue?>(null);
        return db.ReferenceValues
            .Include(value => value.ReferenceType)
            .Where(value => value.DeletedAt == null && value.ReferenceType.DeletedAt == null
                && (_companyId == null
                    || value.CompanyId == _companyId
                    || (value.CompanyId == null && value.IsSystem)))
            .FirstOrDefaultAsync(value => value.Id == id.Value, cancellationToken);
    }

    private async Task ValidateBusinessRulesAsync(CancellationToken cancellationToken)
    {
        var typeExists = await db.ReferenceTypes.AsNoTracking().AnyAsync(value =>
            value.Id == Input.ReferenceTypeId
            && value.DeletedAt == null,
            cancellationToken);
        if (!typeExists)
            ModelState.AddModelError("Input.ReferenceTypeId", Loc.T("Select an available Reference Type."));

        if (await db.ReferenceValues.AsNoTracking().AnyAsync(value =>
                value.DeletedAt == null
                && value.ReferenceTypeId == Input.ReferenceTypeId
                && (_companyId.HasValue
                    ? value.CompanyId == _companyId || (value.CompanyId == null && value.IsSystem)
                    : value.CompanyId == null)
                && value.ValueCode == Input.ReferenceCode
                && value.Id != Input.Id,
                cancellationToken))
        {
            ModelState.AddModelError("Input.ReferenceCode", Loc.T("This Reference Code already exists inside the selected Reference Type."));
        }
    }

    private async Task PrepareInvalidFormAsync(ReferenceValue? referenceValue, CancellationToken cancellationToken)
    {
        SelectedMode = Input.Id.HasValue ? "edit" : "add";
        SelectedReferenceValue = referenceValue;
        await LoadPageDataAsync(cancellationToken);
    }

    private async Task<long> NextSequenceValueAsync(CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose) await connection.OpenAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = "SELECT NEXT VALUE FOR dbo.seq_reference_values;";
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
        Input.ReferenceCode = Input.ReferenceCode?.Trim().ToUpperInvariant().Replace(' ', '_') ?? string.Empty;
        Input.ReferenceValue = Input.ReferenceValue?.Trim() ?? string.Empty;
        Input.Description = string.IsNullOrWhiteSpace(Input.Description) ? null : Input.Description.Trim();
    }

    private void ApplyInput(ReferenceValue referenceValue)
    {
        if (!referenceValue.IsSystem)
        {
            referenceValue.ReferenceTypeId = Input.ReferenceTypeId;
            referenceValue.ValueCode = Input.ReferenceCode;
        }

        referenceValue.ValueName = Input.ReferenceValue;
        referenceValue.Description = Input.Description;
        referenceValue.SortOrder = Input.DisplayOrder;
        referenceValue.IsActive = Input.IsActive;
    }

    private bool TrySetSubmittedRowVersion(ReferenceValue referenceValue)
    {
        if (HrMasterConcurrency.Apply(db.Entry(referenceValue), Input.RowVersion)) return true;
        ModelState.AddModelError(string.Empty, Loc.T("Refresh this record before saving. A valid version is required."));
        return false;
    }

    private long? GetAuthenticatedUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var value) ? value : null;

    private static bool IsDuplicateReferenceCode(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains("UQ_reference_values_type_code", StringComparison.OrdinalIgnoreCase) == true
        || exception.InnerException?.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) == true;

    private static (int Order, string Name, string Description) GetReferenceTypeCategory(string typeCode)
    {
        if (typeCode.StartsWith("APPRAISAL_", StringComparison.OrdinalIgnoreCase))
            return (4, Loc.T("Performance & appraisal"), Loc.T("Goals, reviews, outcomes and HR actions"));

        if (typeCode.StartsWith("APPLICATION_", StringComparison.OrdinalIgnoreCase)
            || typeCode.StartsWith("INTERVIEW_", StringComparison.OrdinalIgnoreCase)
            || typeCode is "OFFER_STATUS" or "VACANCY_STATUS" or "ONBOARDING_STATUS" or "TASK_STATUS")
            return (3, Loc.T("Recruitment"), Loc.T("Candidates, interviews and offers; retained legacy reference values"));

        if (typeCode.StartsWith("EMPLOYMENT_", StringComparison.OrdinalIgnoreCase)
            || typeCode.StartsWith("EMPLOYEE_", StringComparison.OrdinalIgnoreCase)
            || typeCode.StartsWith("SALARY_", StringComparison.OrdinalIgnoreCase))
            return (1, Loc.T("Employment & organisation"), Loc.T("Employment, employee changes and salary classifications"));

        if (typeCode is "LEAVE_TYPE" or "EXIT_TYPE" or "EXIT_REASON" or "CLEARANCE_STATUS")
            return (5, Loc.T("Leave & employee exit"), Loc.T("Time off, resignations, terminations and clearance"));

        if (typeCode.StartsWith("SENSITIVE_", StringComparison.OrdinalIgnoreCase)
            || typeCode == "AUDIT_ACTION_TYPE")
            return (6, Loc.T("Security & audit"), Loc.T("Sensitive data handling and audit activity"));

        if (typeCode is "GENDER" or "MARITAL_STATUS" or "NATIONALITY" or "RACE" or "RELIGION"
            or "RELATIONSHIP" or "DOCUMENT_TYPE" or "BANK" or "TAX_RESIDENCY" or "EDUCATION_LEVEL")
            return (2, Loc.T("Personal & profile"), Loc.T("Personal particulars, documents, education and banking"));

        return (7, Loc.T("Other HR lookups"), Loc.T("Additional reusable HRMS reference values"));
    }

    public sealed record ReferenceTypeGroup(
        string Name,
        string Description,
        IReadOnlyList<ReferenceType> Types);

    public sealed class ReferenceValueInput
    {
        public long? Id { get; set; }

        [Range(1, long.MaxValue, ErrorMessage = "Reference Type is required.")]
        public long ReferenceTypeId { get; set; }

        [Required(ErrorMessage = "Reference Code is required.")]
        [StringLength(100)]
        [RegularExpression("^[A-Za-z0-9][A-Za-z0-9_-]*$", ErrorMessage = "Use letters, numbers, underscores and hyphens only.")]
        public string ReferenceCode { get; set; } = string.Empty;

        [Required(ErrorMessage = "Reference Value is required.")]
        [StringLength(200)]
        public string ReferenceValue { get; set; } = string.Empty;

        [StringLength(1000)]
        public string? Description { get; set; }

        [Range(0, 99999, ErrorMessage = "Display Order must be between 0 and 99,999.")]
        public int DisplayOrder { get; set; }

        public bool IsActive { get; set; } = true;
        public string? RowVersion { get; set; }

        public static ReferenceValueInput From(ReferenceValue referenceValue) => new()
        {
            Id = referenceValue.Id,
            ReferenceTypeId = referenceValue.ReferenceTypeId,
            ReferenceCode = referenceValue.ValueCode,
            ReferenceValue = referenceValue.ValueName,
            Description = referenceValue.Description,
            DisplayOrder = referenceValue.SortOrder,
            IsActive = referenceValue.IsActive,
            RowVersion = Convert.ToBase64String(referenceValue.RowVersion)
        };
    }
}
