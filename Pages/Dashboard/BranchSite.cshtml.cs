using System.ComponentModel.DataAnnotations;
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
public sealed class BranchSiteModel(
    HrmsDbContext db,
    IRoleDashboardCatalog catalog,
    IRoleDashboardResolver dashboardResolver,
    INavigationPermissionService navigation,
    IBranchSiteSchemaService branchSiteSchema,
    ISystemParameterService systemParameters,
    HrSetupWriteService setupWriter,
    ICompanyTimeService companyTime
) : PageModel
{
    private int _pageSize = SystemParameterRuntimeValues.Defaults.DefaultPageSize;
    private SystemParameterRuntimeValues _runtimeParameters = SystemParameterRuntimeValues.Defaults;
    private string _roleCode = string.Empty;
    private long? _companyId;
    private long? _ownBranchId;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public IReadOnlyList<BranchSite> Sites { get; private set; } = [];
    public IReadOnlyList<Company> Companies { get; private set; } = [];
    public IReadOnlyList<Employee> SiteManagers { get; private set; } = [];
    public BranchSite? SelectedSite { get; private set; }
    public string SelectedMode { get; private set; } = string.Empty;
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanManage => CanCreate || CanEdit;
    public string AccessLabel { get; private set; } = "View only";
    public bool IsSupportOnly { get; private set; }
    public bool IsOwnSiteOnly { get; private set; }
    public int TotalSites { get; private set; }
    public int ActiveSites { get; private set; }
    public int InactiveSites { get; private set; }
    public int FilteredCount { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)_pageSize));

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public long? CompanyFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty]
    public BranchSiteInput Input { get; set; } = new();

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

        await branchSiteSchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        await LoadReferenceDataAsync(cancellationToken);
        await LoadListAsync(cancellationToken);

        SelectedMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (SelectedMode == "add")
        {
            if (!CanCreate)
                return Forbid();
            var defaultCompanyId =
                CompanyFilter
                ?? Companies
                    .FirstOrDefault(company =>
                        company.Id == _runtimeParameters.DefaultCompanyId && company.IsActive
                    )
                    ?.Id
                ?? Companies.FirstOrDefault(company => company.IsActive)?.Id
                ?? 0;
            Input = new BranchSiteInput
            {
                IsActive = true,
                Country = _runtimeParameters.DefaultCountry,
                EffectiveDate = await companyTime.GetTodayForCompanyAsync(
                    defaultCompanyId,
                    cancellationToken
                ),
                CompanyId = defaultCompanyId,
            };
        }
        else if (SelectedMode is "edit" or "details")
        {
            if (SelectedMode == "edit" && !CanEdit)
                return Forbid();
            SelectedSite = await FindSiteAsync(id, cancellationToken);
            if (SelectedSite is null)
                return NotFound();
            Input = BranchSiteInput.From(SelectedSite);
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

        await branchSiteSchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        NormalizeInput();
        await ValidateBusinessRulesAsync(cancellationToken);

        if (!ModelState.IsValid)
        {
            SelectedMode = Input.Id.HasValue ? "edit" : "add";
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            if (Input.Id.HasValue)
                SelectedSite = await FindSiteAsync(Input.Id, cancellationToken);
            return Page();
        }

        var now = DateTimeOffset.UtcNow;
        var userId = GetAuthenticatedUserId();
        var isNew = !Input.Id.HasValue;
        BranchSite site;

        if (isNew)
        {
            long nextId;

            await db.Database.OpenConnectionAsync(cancellationToken);

            try
            {
                await using var command = db.Database.GetDbConnection().CreateCommand();

                command.CommandText = "SELECT NEXT VALUE FOR dbo.seq_branches";

                var currentTransaction = db.Database.CurrentTransaction;

                if (currentTransaction is not null)
                {
                    command.Transaction = currentTransaction.GetDbTransaction();
                }

                var result = await command.ExecuteScalarAsync(cancellationToken);
                nextId = Convert.ToInt64(result);
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }

            site = new BranchSite
            {
                Id = nextId,
                CreatedAt = now,
                CreatedBy = userId,
            };

            db.BranchSites.Add(site);
        }
        else
        {
            site =
                await FindSiteAsync(Input.Id, cancellationToken)
                ?? throw new InvalidOperationException("Branch / Site no longer exists.");
            if (!TrySetSubmittedRowVersion(site))
            {
                await LoadReferenceDataAsync(cancellationToken);
                await LoadListAsync(cancellationToken);
                SelectedMode = "edit";
                SelectedSite = site;
                return Page();
            }
        }

        ApplyInput(site);
        site.UpdatedAt = now;
        site.UpdatedBy = userId;

        try
        {
            await setupWriter.SaveAsync(cancellationToken);
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear();
            ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/BranchSite", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError(
                string.Empty,
                "This branch / site was updated by another user. Refresh and try again."
            );
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            SelectedMode = "edit";
            SelectedSite = await FindSiteAsync(site.Id, cancellationToken);
            return Page();
        }
        catch (DbUpdateException exception) when (IsDuplicateSiteCode(exception))
        {
            ModelState.AddModelError(
                "Input.SiteCode",
                "This Site Code already exists for the selected company."
            );
            await LoadReferenceDataAsync(cancellationToken);
            await LoadListAsync(cancellationToken);
            SelectedMode = isNew ? "add" : "edit";
            SelectedSite = isNew ? null : site;
            return Page();
        }

        SuccessMessage = isNew
            ? $"{site.SiteName} was added successfully."
            : $"{site.SiteName} was updated successfully.";
        return RedirectToPage("/Dashboard/BranchSite", new { roleDashboard });
    }

    public async Task<IActionResult> OnPostToggleStatusAsync(
        string roleDashboard,
        long siteId,
        string? rowVersion,
        CancellationToken cancellationToken
    )
    {
        var accessResult = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (accessResult is not null)
            return accessResult;
        if (!CanEdit)
            return Forbid();

        await branchSiteSchema.EnsureReadyAsync(cancellationToken);
        var site = await FindSiteAsync(siteId, cancellationToken);
        if (site is null)
            return NotFound();

        if (string.IsNullOrWhiteSpace(rowVersion))
        {
            ErrorMessage = "Refresh this record before changing its status.";
            return RedirectToPage("/Dashboard/BranchSite", new { roleDashboard });
        }
        if (!string.IsNullOrWhiteSpace(rowVersion))
        {
            try
            {
                db.Entry(site).Property(value => value.RowVersion).OriginalValue =
                    Convert.FromBase64String(rowVersion);
            }
            catch (FormatException)
            {
                ErrorMessage = "The branch / site record is out of date. Refresh and try again.";
                return RedirectToPage("/Dashboard/BranchSite", new { roleDashboard });
            }
        }

        site.IsActive = !site.IsActive;
        site.UpdatedAt = DateTimeOffset.UtcNow;
        site.UpdatedBy = GetAuthenticatedUserId();

        try
        {
            await setupWriter.SaveAsync(cancellationToken);
            SuccessMessage = $"{site.SiteName} is now {(site.IsActive ? "active" : "inactive")}.";
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear();
            ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/BranchSite", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = "The branch / site was changed by another user. Refresh and try again.";
        }

        return RedirectToPage("/Dashboard/BranchSite", new { roleDashboard });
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
        {
            return LocalRedirect(dashboardResolver.Resolve(_roleCode));
        }

        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(
                User,
                "branch-site",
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
        IsOwnSiteOnly = _roleCode == "MANAGER_SUPERVISOR";
        AccessLabel =
            CanManage ? "View / Manage"
            : IsSupportOnly ? "Technical support / View"
            : IsOwnSiteOnly ? "Own site / View"
            : "View only";

        _companyId = User.GetCompanyId();
        if (!_companyId.HasValue)
            return Forbid();
        if (_companyId.HasValue)
            CompanyFilter = _companyId.Value;

        if (IsOwnSiteOnly)
        {
            var employeeId = GetAuthenticatedEmployeeId();
            _ownBranchId = employeeId.HasValue
                ? await db
                    .Employees.AsNoTracking()
                    .Where(employee =>
                        employee.Id == employeeId.Value && employee.DeletedAt == null
                    )
                    .Select(employee => (long?)employee.BranchId)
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

        SiteManagers = await db
            .Employees.AsNoTracking()
            .Where(employee =>
                employee.DeletedAt == null
                && employee.IsActive
                && (_companyId == null || employee.CompanyId == _companyId)
            )
            .OrderBy(employee => employee.FullName)
            .ToListAsync(cancellationToken);
    }

    private IQueryable<BranchSite> ApplyRoleScope(IQueryable<BranchSite> query)
    {
        if (_companyId.HasValue)
            query = query.Where(site => site.CompanyId == _companyId.Value);
        if (IsOwnSiteOnly)
        {
            query = _ownBranchId.HasValue
                ? query.Where(site => site.Id == _ownBranchId.Value)
                : query.Where(site => false);
        }

        return query;
    }

    private async Task LoadListAsync(CancellationToken cancellationToken)
    {
        var allSites = ApplyRoleScope(
            db.BranchSites.AsNoTracking()
                .Include(site => site.Company)
                .Include(site => site.SiteManager)
                .Where(site => site.DeletedAt == null)
        );

        TotalSites = await allSites.CountAsync(cancellationToken);
        ActiveSites = await allSites.CountAsync(site => site.IsActive, cancellationToken);
        InactiveSites = TotalSites - ActiveSites;

        var query = allSites;
        var normalizedSearch = Search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            var pattern = $"%{normalizedSearch}%";
            query = query.Where(site =>
                EF.Functions.Like(site.SiteCode, pattern)
                || EF.Functions.Like(site.SiteName, pattern)
                || (site.City != null && EF.Functions.Like(site.City, pattern))
                || (site.State != null && EF.Functions.Like(site.State, pattern))
                || (site.Email != null && EF.Functions.Like(site.Email, pattern))
                || EF.Functions.Like(site.Company.CompanyName, pattern)
            );
        }

        if (string.Equals(Status, "active", StringComparison.OrdinalIgnoreCase))
            query = query.Where(site => site.IsActive);
        else if (string.Equals(Status, "inactive", StringComparison.OrdinalIgnoreCase))
            query = query.Where(site => !site.IsActive);
        else
            Status = "all";

        if (CompanyFilter.HasValue)
            query = query.Where(site => site.CompanyId == CompanyFilter.Value);

        FilteredCount = await query.CountAsync(cancellationToken);
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        Sites = await query
            .OrderBy(site => site.Company.CompanyName)
            .ThenBy(site => site.SiteName)
            .Skip((PageNumber - 1) * _pageSize)
            .Take(_pageSize)
            .ToListAsync(cancellationToken);
    }

    private async Task LoadRuntimeParametersAsync(CancellationToken cancellationToken)
    {
        _runtimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        _pageSize = _runtimeParameters.DefaultPageSize;
    }

    private Task<BranchSite?> FindSiteAsync(long? id, CancellationToken cancellationToken)
    {
        if (!id.HasValue)
            return Task.FromResult<BranchSite?>(null);
        return ApplyRoleScope(
                db.BranchSites.Include(site => site.Company)
                    .Include(site => site.SiteManager)
                    .Where(site => site.DeletedAt == null)
            )
            .FirstOrDefaultAsync(site => site.Id == id.Value, cancellationToken);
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
                "New sites can only be added to an active company."
            );

        if (
            await db.BranchSites.AnyAsync(
                site =>
                    site.DeletedAt == null
                    && site.CompanyId == Input.CompanyId
                    && site.SiteCode == Input.SiteCode
                    && site.Id != Input.Id,
                cancellationToken
            )
        )
        {
            ModelState.AddModelError(
                "Input.SiteCode",
                "This Site Code already exists for the selected company."
            );
        }

        if (Input.SiteManagerId.HasValue)
        {
            var validManager = await db
                .Employees.AsNoTracking()
                .AnyAsync(
                    employee =>
                        employee.Id == Input.SiteManagerId.Value
                        && employee.CompanyId == Input.CompanyId
                        && employee.IsActive
                        && employee.DeletedAt == null,
                    cancellationToken
                );
            if (!validManager)
                ModelState.AddModelError(
                    "Input.SiteManagerId",
                    "Select an active employee from the chosen company."
                );
        }
    }

    private void NormalizeInput()
    {
        Input.SiteCode = Input.SiteCode?.Trim().ToUpperInvariant() ?? string.Empty;
        Input.SiteName = Input.SiteName?.Trim() ?? string.Empty;
        Input.SiteType = Input.SiteType?.Trim() ?? string.Empty;
        Input.Address = Input.Address?.Trim() ?? string.Empty;
        Input.Country = Input.Country?.Trim() ?? string.Empty;
        Input.State = Input.State?.Trim() ?? string.Empty;
        Input.City = Input.City?.Trim() ?? string.Empty;
        Input.Phone = Input.Phone?.Trim() ?? string.Empty;
        Input.Email = Input.Email?.Trim().ToLowerInvariant() ?? string.Empty;
    }

    private void ApplyInput(BranchSite site)
    {
        site.CompanyId = Input.CompanyId;
        site.SiteCode = Input.SiteCode;
        site.SiteName = Input.SiteName;
        site.SiteType = Input.SiteType;
        site.Address = Input.Address;
        site.Country = Input.Country;
        site.State = Input.State;
        site.City = Input.City;
        site.Phone = Input.Phone;
        site.Email = Input.Email;
        site.SiteManagerId = Input.SiteManagerId;
        site.EffectiveDate = Input.EffectiveDate;
        site.IsHeadOffice = Input.SiteType.Equals(
            "Head Office",
            StringComparison.OrdinalIgnoreCase
        );
        site.IsActive = Input.IsActive;
    }

    private bool TrySetSubmittedRowVersion(BranchSite site)
    {
        if (string.IsNullOrWhiteSpace(Input.RowVersion))
        {
            ModelState.AddModelError(string.Empty, "Refresh this record before saving.");
            return false;
        }
        try
        {
            db.Entry(site).Property(value => value.RowVersion).OriginalValue =
                Convert.FromBase64String(Input.RowVersion);
            return true;
        }
        catch (FormatException)
        {
            ModelState.AddModelError(
                string.Empty,
                "The branch / site record is out of date. Refresh and try again."
            );
            return false;
        }
    }

    private long? GetAuthenticatedUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var value) ? value : null;

    private long? GetAuthenticatedEmployeeId() =>
        long.TryParse(User.FindFirstValue("employee_id"), out var value) ? value : null;

    private static bool IsDuplicateSiteCode(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains(
            "UQ_branches_company_code",
            StringComparison.OrdinalIgnoreCase
        ) == true
        || exception.InnerException?.Message.Contains(
            "duplicate",
            StringComparison.OrdinalIgnoreCase
        ) == true;

    public sealed class BranchSiteInput
    {
        public long? Id { get; set; }

        [Required(ErrorMessage = "Site Code is required.")]
        [StringLength(50)]
        [RegularExpression(
            "^[A-Za-z0-9][A-Za-z0-9-]*$",
            ErrorMessage = "Use letters, numbers and hyphens only."
        )]
        public string SiteCode { get; set; } = string.Empty;

        [Required(ErrorMessage = "Site Name is required.")]
        [StringLength(200)]
        public string SiteName { get; set; } = string.Empty;

        [Range(1, long.MaxValue, ErrorMessage = "Select a company.")]
        public long CompanyId { get; set; }

        [Required(ErrorMessage = "Site Type is required.")]
        [StringLength(100)]
        public string SiteType { get; set; } = string.Empty;

        [Required(ErrorMessage = "Address is required.")]
        [StringLength(500)]
        public string Address { get; set; } = string.Empty;

        [Required(ErrorMessage = "Country is required.")]
        [StringLength(100)]
        public string Country { get; set; } = string.Empty;

        [Required(ErrorMessage = "State is required.")]
        [StringLength(100)]
        public string State { get; set; } = string.Empty;

        [Required(ErrorMessage = "City is required.")]
        [StringLength(100)]
        public string City { get; set; } = string.Empty;

        [Required(ErrorMessage = "Phone is required.")]
        [StringLength(50)]
        [RegularExpression("^[0-9+().\\s-]{7,50}$", ErrorMessage = "Enter a valid phone number.")]
        public string Phone { get; set; } = string.Empty;

        [Required(ErrorMessage = "Email is required.")]
        [StringLength(320)]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        public string Email { get; set; } = string.Empty;

        public long? SiteManagerId { get; set; }

        [Required(ErrorMessage = "Effective Date is required.")]
        public DateOnly? EffectiveDate { get; set; }

        public bool IsActive { get; set; } = true;
        public string? RowVersion { get; set; }

        public static BranchSiteInput From(BranchSite site) =>
            new()
            {
                Id = site.Id,
                SiteCode = site.SiteCode,
                SiteName = site.SiteName,
                CompanyId = site.CompanyId,
                SiteType = site.SiteType ?? string.Empty,
                Address = site.Address ?? string.Empty,
                Country = site.Country ?? string.Empty,
                State = site.State ?? string.Empty,
                City = site.City ?? string.Empty,
                Phone = site.Phone ?? string.Empty,
                Email = site.Email ?? string.Empty,
                SiteManagerId = site.SiteManagerId,
                EffectiveDate = site.EffectiveDate,
                IsActive = site.IsActive,
                RowVersion = Convert.ToBase64String(site.RowVersion),
            };
    }
}
