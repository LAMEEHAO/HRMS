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
public sealed class CompanyModel(
    HrmsDbContext db,
    IRoleDashboardCatalog catalog,
    IRoleDashboardResolver dashboardResolver,
    INavigationPermissionService navigation,
    ICompanyContextService companyContext,
    ICompanySchemaService companySchema,
    ISystemParameterService systemParameters,
    HrSetupWriteService setupWriter,
    CompanyAccessInitialization? accessInitialization = null,
    ISettingsCacheSignal? settingsCacheSignal = null) : PageModel
{
    private HashSet<long> _authorizedCompanyIds = [];
    private int _pageSize = SystemParameterRuntimeValues.Defaults.DefaultPageSize;
    private SystemParameterRuntimeValues _runtimeParameters = SystemParameterRuntimeValues.Defaults;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public IReadOnlyList<Company> Companies { get; private set; } = [];
    public IReadOnlyList<string> CompanyTypes { get; private set; } = [];
    public bool UsesScopedAuthorization => db.CompanyAuthorizationEnabled;
    public IReadOnlyList<Company> CopySources { get; private set; } = [];
    [BindProperty] public string? AccessInitialization { get; set; }
    [BindProperty] public long? CopySourceCompanyId { get; set; }
    public Company? SelectedCompany { get; private set; }
    public string SelectedMode { get; private set; } = string.Empty;
    public IReadOnlyList<TimeZoneOption> TimeZoneOptions => CompanyTimeService.GetSelectableOptions(Input.Timezone);
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanManage => CanCreate || CanEdit;
    public string AccessLabel { get; private set; } = Loc.T("View only");
    public bool IsSupportOnly { get; private set; }
    public int TotalCompanies { get; private set; }
    public int ActiveCompanies { get; private set; }
    public int InactiveCompanies { get; private set; }
    public int FilteredCount { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(FilteredCount / (double)_pageSize));

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string? Type { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty]
    public CompanyInput Input { get; set; } = new();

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

        await companySchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        await LoadListAsync(cancellationToken);

        SelectedMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (SelectedMode == "add")
        {
            if (!CanCreate) return Forbid();
            Input = new CompanyInput
            {
                IsActive = true,
                Country = _runtimeParameters.DefaultCountry,
                Timezone = await systemParameters.GetGlobalTimeZoneAsync(cancellationToken)
            };
        }
        else if (SelectedMode is "edit" or "details")
        {
            if (SelectedMode == "edit" && !CanEdit) return Forbid();
            SelectedCompany = await FindCompanyAsync(id, cancellationToken);
            if (SelectedCompany is null) return NotFound();
            Input = CompanyInput.From(SelectedCompany);
        }
        else
        {
            SelectedMode = string.Empty;
        }

        return Page();
    }

    public Task<IActionResult> OnPostSaveAsync(string roleDashboard, CancellationToken cancellationToken) =>
        ScopedAdministrationSafety.ChangeAsync(db, ct => SaveCoreAsync(roleDashboard, ct),
            result => result is RedirectToPageResult && SuccessMessage != null, cancellationToken);

    private async Task<IActionResult> SaveCoreAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var accessResult = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (Input.Id.HasValue ? !CanEdit : !CanCreate) return Forbid();

        await companySchema.EnsureReadyAsync(cancellationToken);
        await LoadRuntimeParametersAsync(cancellationToken);
        NormalizeInput();
        if (db.CompanyAuthorizationEnabled && !Input.Id.HasValue)
        {
            if (AccessInitialization is not ("empty" or "copy")) ModelState.AddModelError(nameof(AccessInitialization), Loc.T("Choose Start empty or Copy access rights."));
            if (AccessInitialization == "copy" && !CopySourceCompanyId.HasValue) ModelState.AddModelError(nameof(CopySourceCompanyId), Loc.T("Choose an authorized source company."));
        }
        ValidateLogoUrl();
        if (!string.IsNullOrWhiteSpace(Input.Timezone)
                ? !CompanyTimeService.IsValidTimeZoneId(Input.Timezone)
                : !ModelState.ContainsKey("Input.Timezone"))
        {
            ModelState.AddModelError("Input.Timezone", Loc.T("Select a valid time zone."));
        }
        if (ProfileImageService.IsManaged(Input.LogoUrl) && (!Input.Id.HasValue || !await db.Companies.AnyAsync(x => x.Id == Input.Id && x.LogoUrl == Input.LogoUrl && x.DeletedAt == null, cancellationToken)))
            ModelState.AddModelError("Input.LogoUrl", Loc.T("Upload a logo for this company using Change logo; managed images cannot be copied between companies."));

        if (!Input.IsActive && Input.Id is { } companyToDeactivateId
            && !await CanDeactivateAsync(companyToDeactivateId, cancellationToken))
        {
            ModelState.AddModelError("Input.IsActive",
                Loc.T("This company is still in use by active employees or is the last active company. Reassign those records first."));
        }

        if (await db.Companies.AnyAsync(
                company => company.DeletedAt == null
                    && company.CompanyCode == Input.CompanyCode
                    && company.Id != Input.Id,
                cancellationToken))
        {
            ModelState.AddModelError("Input.CompanyCode", Loc.T("Company Code already exists."));
        }

        if (!ModelState.IsValid)
        {
            SelectedMode = Input.Id.HasValue ? "edit" : "add";
            if (Input.Id.HasValue)
            {
                SelectedCompany = await FindCompanyAsync(Input.Id, cancellationToken);
            }
            await LoadListAsync(cancellationToken);
            return Page();
        }

        var now = DateTimeOffset.UtcNow;
        var userId = GetAuthenticatedUserId();
        Company company;
        var isNew = !Input.Id.HasValue;
        var previousCompanyName = string.Empty;

        if (isNew)
        {
            // Id is left unset: dbo.companies has DF_companies_id (NEXT VALUE FOR
            // seq_companies) and EF maps it as store-generated. Composing NEXT VALUE
            // FOR through SqlQueryRaw(...).SingleAsync() wrapped it in a derived
            // table, which SQL Server rejects (Msg 11719) - that broke Add company.
            company = new Company
            {
                CreatedAt = now,
                CreatedBy = userId,
                DefaultCurrencyCode = _runtimeParameters.DefaultCurrency,
                Timezone = Input.Timezone
            };
            db.Companies.Add(company);
            if (userId.HasValue)
            {
                db.UserCompanyAccesses.Add(new UserCompanyAccess
                {
                    UserId = userId.Value,
                    // Linked through the navigation so EF fills company_id after insert.
                    Company = company,
                    ValidFrom = DateOnly.FromDateTime(
                        TimeZoneInfo.ConvertTime(now, CompanyTimeService.Resolve(company.Timezone)).DateTime)
                });
            }
        }
        else
        {
            company = await FindCompanyAsync(Input.Id, cancellationToken) ?? throw new InvalidOperationException("Company no longer exists.");
            previousCompanyName = company.CompanyName;
            if (!TrySetSubmittedRowVersion(company))
            {
                await LoadListAsync(cancellationToken);
                SelectedMode = "edit";
                SelectedCompany = company;
                return Page();
            }
        }

        ApplyInput(company);
        company.UpdatedAt = now;
        company.UpdatedBy = userId;

        if (!isNew)
        {
            var existingTzSetting = await db.SystemSettings.FirstOrDefaultAsync(
                s => s.CompanyId == company.Id
                    && s.SettingKey == SystemParameterService.TimeZoneSettingKey
                    && s.DeletedAt == null,
                cancellationToken);
            if (existingTzSetting is not null)
            {
                var globalTz = await systemParameters.GetGlobalTimeZoneAsync(cancellationToken);
                existingTzSetting.ValueJson = systemParameters.ReplaceValue(existingTzSetting, company.Timezone);
                existingTzSetting.IsOverride = !string.Equals(company.Timezone, globalTz, StringComparison.OrdinalIgnoreCase);
                existingTzSetting.IsActive = true;
                existingTzSetting.UpdatedAt = now;
                existingTzSetting.UpdatedBy = userId;
            }

            if (!string.Equals(previousCompanyName, company.CompanyName, StringComparison.Ordinal))
            {
                var careerSettings = await db.CompanyCareerSettings.FirstOrDefaultAsync(
                    s => s.CompanyId == company.Id && s.DeletedAt == null,
                    cancellationToken);
                if (careerSettings is not null)
                {
                    var changed = false;
                    if (!string.IsNullOrWhiteSpace(careerSettings.IntroHeadline)
                        && (string.Equals(careerSettings.IntroHeadline.Trim(), $"Careers at {previousCompanyName}", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(careerSettings.IntroHeadline.Trim(), $"Build your career at {previousCompanyName}", StringComparison.OrdinalIgnoreCase)))
                    {
                        careerSettings.IntroHeadline = null;
                        changed = true;
                    }
                    if (!string.IsNullOrWhiteSpace(careerSettings.IntroText)
                        && string.Equals(careerSettings.IntroText.Trim(), $"Explore exciting career opportunities and grow with our team at {previousCompanyName}.", StringComparison.OrdinalIgnoreCase))
                    {
                        careerSettings.IntroText = null;
                        changed = true;
                    }
                    if (changed)
                    {
                        careerSettings.UpdatedAt = now;
                        careerSettings.UpdatedBy = userId;
                    }
                }
            }
        }

        try
        {
            if (isNew && db.CompanyAuthorizationEnabled)
            {
                if (accessInitialization == null || !userId.HasValue) throw new EmployeeRuleException(Loc.T("Company initialization is unavailable."));
                await accessInitialization.SaveAsync(company, userId.Value, AccessInitialization!, CopySourceCompanyId,
                    ct => setupWriter.SaveAsync(ct), cancellationToken);
            }
            else await setupWriter.SaveAsync(cancellationToken);
            settingsCacheSignal?.Invalidate();
            var careerCache = HttpContext?.RequestServices.GetService<Microsoft.AspNetCore.OutputCaching.IOutputCacheStore>();
            if (careerCache is not null)
                await careerCache.EvictByTagAsync("careers-cache", cancellationToken);
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear(); ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/Company", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError(string.Empty, Loc.T("This company was updated by another user. Refresh the page and try again."));
            await LoadListAsync(cancellationToken);
            SelectedMode = "edit";
            SelectedCompany = await FindCompanyAsync(company.Id, cancellationToken);
            return Page();
        }
        catch (DbUpdateException exception) when (IsDuplicateCompanyCode(exception))
        {
            ModelState.AddModelError("Input.CompanyCode", Loc.T("Company Code already exists."));
            await LoadListAsync(cancellationToken);
            SelectedMode = isNew ? "add" : "edit";
            SelectedCompany = isNew ? null : company;
            return Page();
        }

        SuccessMessage = isNew
            ? Loc.T("{0} was added successfully.", company.CompanyName)
            : Loc.T("{0} was updated successfully.", company.CompanyName);

        return RedirectToPage("/Dashboard/MyCompanies", new { roleDashboard });
    }

    public Task<IActionResult> OnPostToggleStatusAsync(string roleDashboard, long companyId, string? rowVersion, CancellationToken cancellationToken) =>
        ScopedAdministrationSafety.ChangeAsync(db, ct => ToggleStatusCoreAsync(roleDashboard, companyId, rowVersion, ct),
            result => result is RedirectToPageResult && SuccessMessage != null, cancellationToken);

    private async Task<IActionResult> ToggleStatusCoreAsync(
        string roleDashboard,
        long companyId,
        string? rowVersion,
        CancellationToken cancellationToken)
    {
        var accessResult = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (accessResult is not null) return accessResult;
        if (!CanEdit) return Forbid();

        await companySchema.EnsureReadyAsync(cancellationToken);
        var company = await FindCompanyAsync(companyId, cancellationToken);
        if (company is null) return NotFound();

        if (company.IsActive && !await CanDeactivateAsync(company.Id, cancellationToken))
        {
            ErrorMessage = Loc.T("This company is still in use by active employees or is the last active company. Reassign those records first.");
            return RedirectToPage("/Dashboard/Company", new { roleDashboard });
        }

        if (!HrMasterConcurrency.Apply(db.Entry(company), rowVersion))
        {
            ErrorMessage = Loc.T("Refresh this record before changing its status. A valid version is required.");
            return RedirectToPage("/Dashboard/Company", new { roleDashboard });
        }

        company.IsActive = !company.IsActive;
        company.UpdatedAt = DateTimeOffset.UtcNow;
        company.UpdatedBy = GetAuthenticatedUserId();

        try
        {
            await setupWriter.SaveAsync(cancellationToken);
            SuccessMessage = company.IsActive ? Loc.T("{0} is now active.", company.CompanyName) : Loc.T("{0} is now inactive.", company.CompanyName);
        }
        catch (EmployeeRuleException ex)
        {
            db.ChangeTracker.Clear(); ErrorMessage = ex.Message;
            return RedirectToPage("/Dashboard/Company", new { roleDashboard });
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = Loc.T("The company was changed by another user. Refresh the page and try again.");
        }

        return RedirectToPage("/Dashboard/Company", new { roleDashboard });
    }

    private async Task<IActionResult?> ValidateDashboardAccessAsync(
        string roleDashboard,
        CancellationToken cancellationToken)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))
            ?? catalog.FindByRoleCode(roleCode)!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(User, "company", cancellationToken);
            if (access is null) return Forbid();
            CanCreate = access.CanCreate;
            CanEdit = access.CanEdit;
        }
        else
        {
            if (roleCode is not ("SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER")) return Forbid();
            CanCreate = CanEdit = roleCode is "SUPER_ADMIN" or "HR_MANAGER";
        }

        var userId = GetAuthenticatedUserId();
        if (!userId.HasValue) return Forbid();
        _authorizedCompanyIds = (await companyContext.GetAuthorizedCompanyIdsAsync(
                userId.Value, includeInactive: true, cancellationToken))
            .ToHashSet();
        if (_authorizedCompanyIds.Count == 0) return Forbid();

        IsSupportOnly = roleCode == "SYSTEM_DEVELOPER" && !CanManage;
        AccessLabel = CanManage ? Loc.T("View / Manage") : IsSupportOnly ? Loc.T("Technical support / View") : Loc.T("View only");
        return null;
    }

    private async Task LoadListAsync(CancellationToken cancellationToken)
    {
        if (db.CompanyAuthorizationEnabled && accessInitialization != null)
            CopySources = await accessInitialization.CopySourcesAsync(cancellationToken);
        // Company is a small master-data set. Loading it once avoids five sequential
        // round-trips to the remote SQL Server every time this page is opened.
        var allCompanies = await db.Companies.AsNoTracking()
            .Where(company => company.DeletedAt == null && _authorizedCompanyIds.Contains(company.Id))
            .ToListAsync(cancellationToken);

        TotalCompanies = allCompanies.Count;
        ActiveCompanies = allCompanies.Count(company => company.IsActive);
        InactiveCompanies = TotalCompanies - ActiveCompanies;

        CompanyTypes = allCompanies
            .Where(company => company.CompanyType != null && company.CompanyType != "")
            .Select(company => company.CompanyType!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value)
            .ToArray();

        IEnumerable<Company> query = allCompanies;
        var normalizedSearch = Search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            query = query.Where(company =>
                company.CompanyCode.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase)
                || company.CompanyName.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase)
                || (company.RegistrationNumber?.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase) ?? false)
                || (company.Email?.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        if (string.Equals(Status, "active", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(company => company.IsActive);
        }
        else if (string.Equals(Status, "inactive", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(company => !company.IsActive);
        }
        else
        {
            Status = "all";
        }

        if (!string.IsNullOrWhiteSpace(Type))
        {
            query = query.Where(company => company.CompanyType == Type);
        }

        var filteredCompanies = query
            .OrderBy(company => company.CompanyName)
            .ThenBy(company => company.CreatedAt)
            .ToList();

        FilteredCount = filteredCompanies.Count;
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        Companies = filteredCompanies
            .Skip((PageNumber - 1) * _pageSize)
            .Take(_pageSize)
            .ToArray();
    }

    private async Task LoadRuntimeParametersAsync(CancellationToken cancellationToken)
    {
        _runtimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        _pageSize = _runtimeParameters.DefaultPageSize;
    }

    private Task<Company?> FindCompanyAsync(long? id, CancellationToken cancellationToken) =>
        !id.HasValue
            ? Task.FromResult<Company?>(null)
            : db.Companies.FirstOrDefaultAsync(company => company.Id == id.Value
                && company.DeletedAt == null
                && _authorizedCompanyIds.Contains(company.Id), cancellationToken);

    private async Task<bool> CanDeactivateAsync(long companyId, CancellationToken cancellationToken)
    {
        if (db.CompanyAuthorizationEnabled && !await ScopedAdministrationSafety.CanDeactivateCompanyAsync(db, companyId, cancellationToken)) return false;
        var otherActiveCompanyExists = await db.Companies.AsNoTracking().AnyAsync(company =>
            company.Id != companyId && company.DeletedAt == null && company.IsActive,
            cancellationToken);
        if (!otherActiveCompanyExists) return false;

        return !await db.Employees.AsNoTracking().AnyAsync(employee =>
            employee.CompanyId == companyId && employee.DeletedAt == null && employee.IsActive,
            cancellationToken);
    }

    private long? GetAuthenticatedUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ? userId : null;

    private void NormalizeInput()
    {
        Input.CompanyCode = Input.CompanyCode?.Trim().ToUpperInvariant() ?? string.Empty;
        Input.CompanyName = Input.CompanyName?.Trim() ?? string.Empty;
        Input.RegistrationNumber = Input.RegistrationNumber?.Trim() ?? string.Empty;
        Input.CompanyType = Input.CompanyType?.Trim() ?? string.Empty;
        Input.Address = Input.Address?.Trim() ?? string.Empty;
        Input.Country = Input.Country?.Trim() ?? string.Empty;
        Input.State = Input.State?.Trim() ?? string.Empty;
        Input.Timezone = Input.Timezone?.Trim() ?? string.Empty;
        if (CompanyTimeService.IsValidTimeZoneId(Input.Timezone))
        {
            Input.Timezone = CompanyTimeService.NormalizeTimeZoneId(Input.Timezone);
        }
        Input.Phone = Input.Phone?.Trim() ?? string.Empty;
        Input.Email = Input.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        Input.Website = string.IsNullOrWhiteSpace(Input.Website) ? null : Input.Website.Trim();
        Input.LogoUrl = string.IsNullOrWhiteSpace(Input.LogoUrl) ? null : Input.LogoUrl.Trim();
    }

    private void ApplyInput(Company company)
    {
        company.CompanyCode = Input.CompanyCode;
        company.CompanyName = Input.CompanyName;
        company.RegistrationNumber = Input.RegistrationNumber;
        company.CompanyType = Input.CompanyType;
        company.Address = Input.Address;
        company.Country = Input.Country;
        company.State = Input.State;
        company.Timezone = Input.Timezone;
        company.Phone = Input.Phone;
        company.Email = Input.Email;
        company.Website = Input.Website;
        company.LogoUrl = Input.LogoUrl;
        company.IsActive = Input.IsActive;
    }

    private bool TrySetSubmittedRowVersion(Company company)
    {
        if (HrMasterConcurrency.Apply(db.Entry(company), Input.RowVersion)) return true;
        ModelState.AddModelError(string.Empty, Loc.T("Refresh this record before saving. A valid version is required."));
        return false;
    }

    /// <summary>
    /// The logo is a link to an image hosted elsewhere. Only absolute http/https
    /// URLs are accepted so the value can never become a javascript: or data: URI
    /// in the img src. Logos saved by the old file upload (/uploads/company-logos/...)
    /// stay valid so existing companies can still be edited.
    /// </summary>
    private void ValidateLogoUrl()
    {
        if (Input.LogoUrl is null) return;
        if (ProfileImageService.IsManaged(Input.LogoUrl)) return;
        if (Input.LogoUrl.StartsWith("/uploads/company-logos/", StringComparison.OrdinalIgnoreCase)
            && !Input.LogoUrl.Contains("..", StringComparison.Ordinal)) return;

        if (!Uri.TryCreate(Input.LogoUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            ModelState.AddModelError("Input.LogoUrl",
                Loc.T("Enter a complete image link starting with https://, for example https://company.com/logo.png."));
        }
    }

    private static bool IsDuplicateCompanyCode(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains("UQ_companies", StringComparison.OrdinalIgnoreCase) == true
        || exception.InnerException?.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) == true;

    public sealed class CompanyInput
    {
        public long? Id { get; set; }

        [Required(ErrorMessage = "Company Code is required.")]
        [StringLength(50)]
        [RegularExpression("^[A-Za-z0-9][A-Za-z0-9-]*$", ErrorMessage = "Use letters, numbers and hyphens only.")]
        public string CompanyCode { get; set; } = string.Empty;

        [Required(ErrorMessage = "Company Name is required.")]
        [StringLength(200)]
        public string CompanyName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Registration Number is required.")]
        [StringLength(100)]
        public string RegistrationNumber { get; set; } = string.Empty;

        [Required(ErrorMessage = "Company Type is required.")]
        [StringLength(100)]
        public string CompanyType { get; set; } = string.Empty;

        [Required(ErrorMessage = "Address is required.")]
        [StringLength(500)]
        public string Address { get; set; } = string.Empty;

        [Required(ErrorMessage = "Country is required.")]
        [StringLength(100)]
        public string Country { get; set; } = string.Empty;

        [Required(ErrorMessage = "State is required.")]
        [StringLength(100)]
        public string State { get; set; } = string.Empty;

        [Required(ErrorMessage = "Time Zone is required.")]
        [StringLength(100)]
        public string Timezone { get; set; } = CompanyTimeService.DefaultTimeZoneId;

        [Required(ErrorMessage = "Phone is required.")]
        [StringLength(50)]
        [RegularExpression("^[0-9+().\\s-]{7,50}$", ErrorMessage = "Enter a valid phone number.")]
        public string Phone { get; set; } = string.Empty;

        [Required(ErrorMessage = "Email is required.")]
        [StringLength(320)]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        public string Email { get; set; } = string.Empty;

        [StringLength(500)]
        [Url(ErrorMessage = "Enter a complete website URL, for example https://company.com.")]
        public string? Website { get; set; }

        // Format (absolute http/https link) is checked in ValidateLogoUrl.
        [StringLength(500, ErrorMessage = "The logo link cannot exceed 500 characters.")]
        public string? LogoUrl { get; set; }

        public bool IsActive { get; set; } = true;
        public string? RowVersion { get; set; }

        public static CompanyInput From(Company company) => new()
        {
            Id = company.Id,
            CompanyCode = company.CompanyCode,
            CompanyName = company.CompanyName,
            RegistrationNumber = company.RegistrationNumber ?? string.Empty,
            CompanyType = company.CompanyType ?? string.Empty,
            Address = company.Address ?? string.Empty,
            Country = company.Country ?? string.Empty,
            State = company.State ?? string.Empty,
            Timezone = string.IsNullOrWhiteSpace(company.Timezone)
                ? CompanyTimeService.DefaultTimeZoneId
                : CompanyTimeService.NormalizeTimeZoneId(company.Timezone),
            Phone = company.Phone ?? string.Empty,
            Email = company.Email ?? string.Empty,
            Website = company.Website,
            LogoUrl = company.LogoUrl,
            IsActive = company.IsActive,
            RowVersion = Convert.ToBase64String(company.RowVersion)
        };
    }
}
