using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class SystemParameterSetupModel(
    HrmsDbContext db,
    IRoleDashboardCatalog catalog,
    IRoleDashboardResolver dashboardResolver,
    INavigationPermissionService navigation,
    ISystemParameterService parameters,
    IHrmsAuditWriter audit,
    ICompanyEmailSettingsService? companyEmailSettings = null,
    IHrmsEmailSender? emailSender = null,
    ISettingsCacheSignal? settingsCacheSignal = null) : PageModel
{
    private string _roleCode = string.Empty;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public IReadOnlyList<SystemParameterView> Parameters { get; private set; } = [];
    public IReadOnlyList<string> Categories => parameters.Categories;
    public IReadOnlyList<string> VisibleCategories => parameters.Categories
        .Where(value => !IsHrManager || parameters.HrCategories.Contains(value)).ToArray();
    public SystemParameterView? SelectedParameter { get; private set; }
    public string SelectedMode { get; private set; } = string.Empty;
    public IReadOnlyList<TimeZoneOption> TimeZoneOptions =>
        CompanyTimeService.GetSelectableOptions(SelectedParameter?.DataType == "Time Zone"
            ? (string.IsNullOrWhiteSpace(Input.Value) ? SelectedParameter.Value : Input.Value)
            : null);
    public bool CanEdit { get; private set; }
    public bool CanViewGlobalParameters { get; private set; }
    public bool CanViewCompanyParameters { get; private set; }
    public string CurrentModuleSlug => db.CompanyAuthorizationEnabled
        ? ParameterScope == "global" ? "system-parameter-global" : "system-parameter-company"
        : "system-parameter-setup";
    public string PageTitle => db.CompanyAuthorizationEnabled
        ? ParameterScope == "global" ? Loc.T("Global System Parameters") : Loc.T("Company System Parameters") : Loc.T("System Parameter Setup");
    public bool IsHrManager => !db.CompanyAuthorizationEnabled && _roleCode == "HR_MANAGER";
    public bool IsGlobalDefaults { get; private set; }
    public CompanyEmailSettingsView? EmailSettings { get; private set; }
    public bool EmailSettingsVisible { get; private set; }
    public bool CanManageEmailSettings => companyEmailSettings is not null && CanEdit && !IsHrManager;
    public string ParameterScopeLabel => IsGlobalDefaults
        ? Loc.T("Global defaults")
        : User.FindFirstValue(CompanyClaims.CompanyName) ?? Loc.T("Company workspace");
    public string AccessLabel => CanEdit ? IsHrManager ? Loc.T("Manage HR parameters") : Loc.T("Full access") : Loc.T("View only");
    public int TotalCount { get; private set; }
    public int ActiveCount { get; private set; }
    public int EditableCount { get; private set; }

    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? Category { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public string ParameterScope { get; set; } = "company";
    [BindProperty] public ParameterInput Input { get; set; } = new();
    [BindProperty, ValidateNever] public EmailSenderSettingsInput EmailInput { get; set; } = new();
    [BindProperty, ValidateNever] public string? TestEmailRecipient { get; set; }

    [TempData] public string? SuccessMessage { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(
        string roleDashboard, string? mode, long? id, CancellationToken cancellationToken)
    {
        var access = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (access is not null) return access;
        ResolveParameterScope();
        await parameters.EnsureReadyForScopeAsync(ParameterCompanyId, cancellationToken);
        await LoadAsync(cancellationToken);

        SelectedMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (SelectedMode == "edit-email")
        {
            if (!CanManageEmailSettings || EmailSettings is null) return Forbid();
            EmailInput = EmailSenderSettingsInput.From(EmailSettings, IsGlobalDefaults);
        }
        else if (SelectedMode is "edit" or "details")
        {
            SelectedParameter = (await parameters.GetSafeParametersForScopeAsync(ParameterCompanyId, cancellationToken))
                .FirstOrDefault(value => value.Id == id);
            if (SelectedParameter is null) return NotFound();
            if (!CanAccessCategory(SelectedParameter.Category)) return Forbid();
            if (SelectedMode == "edit" && (!CanEdit || !SelectedParameter.Editable)) return Forbid();
            Input = ParameterInput.From(SelectedParameter);
        }
        else
        {
            SelectedMode = string.Empty;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSavePaletteAsync(
        string roleDashboard, long companyId, string? theme, string? customColor,
        [FromServices] ISystemThemeService themes, CancellationToken cancellationToken)
    {
        var access = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (access is not null) return access;
        ResolveParameterScope();
        if (!CanEdit || IsGlobalDefaults || ParameterCompanyId is not { } selectedCompanyId) return Forbid();
        string? error = null;
        if (companyId != selectedCompanyId)
            error = Loc.T("Your active company changed. Reload this page before saving.");
        else if (!SystemThemes.IsAllowed(theme) ||
            (SystemThemes.Normalize(theme) == SystemThemes.Custom && !SystemThemes.IsValidColor(customColor)))
            error = Loc.T("Choose an available palette and a valid custom colour.");

        if (error is null)
            await themes.SetCompanyThemeAsync(selectedCompanyId, theme!, customColor, CurrentUserId(), cancellationToken);

        if (Request.Headers.Accept.Any(value => value?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true))
        {
            if (error is not null) return BadRequest(new { message = error });
            return new JsonResult(new
            {
                theme = SystemThemes.Normalize(theme),
                customColor = SystemThemes.NormalizeColor(customColor),
                message = Loc.T("Company palette updated.")
            });
        }

        if (error is not null) ErrorMessage = error;
        else SuccessMessage = Loc.T("Company palette updated.");
        return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = "company" });
    }

    public async Task<IActionResult> OnPostSaveEmailSettingsAsync(
        string roleDashboard, CancellationToken cancellationToken)
    {
        var access = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (access is not null) return access;
        ResolveParameterScope();
        if (!CanManageEmailSettings || companyEmailSettings is null) return Forbid();
        if (!IsGlobalDefaults && ParameterCompanyId is null) return Forbid();

        ModelState.Clear();
        byte[]? rowVersionBytes = null;
        if (!string.IsNullOrWhiteSpace(EmailInput.RowVersion))
        {
            try { rowVersionBytes = Convert.FromBase64String(EmailInput.RowVersion); }
            catch (FormatException)
            {
                ModelState.AddModelError(string.Empty, Loc.T("The email settings version is invalid. Refresh and try again."));
            }
        }

        var writeInput = new CompanyEmailSettingsWriteInput(
            FromEmail: EmailInput.FromEmail,
            FromName: EmailInput.FromName,
            ReplyTo: EmailInput.ReplyTo,
            UseCustomSmtp: IsGlobalDefaults ? !string.IsNullOrWhiteSpace(EmailInput.SmtpHost) : EmailInput.UseCustomSmtp,
            SmtpHost: EmailInput.SmtpHost,
            SmtpPort: EmailInput.SmtpPort,
            EnableSsl: EmailInput.EnableSsl,
            SmtpUsername: EmailInput.SmtpUsername,
            SmtpPassword: EmailInput.SmtpPassword,
            RowVersion: rowVersionBytes);

        if (ModelState.IsValid)
        {
            var validationErrors = await companyEmailSettings.ValidateForScopeAsync(ParameterCompanyId, writeInput, cancellationToken);
            foreach (var err in validationErrors)
                ModelState.AddModelError($"EmailInput.{err.Field}", err.Message);
        }

        if (!ModelState.IsValid)
        {
            EmailInput.SmtpPassword = string.Empty;
            SelectedMode = "edit-email";
            await LoadAsync(cancellationToken);
            return Page();
        }

        try
        {
            await companyEmailSettings.SaveAsync(ParameterCompanyId, writeInput, CurrentUserId(), cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError(string.Empty, Loc.T("Email settings were changed by another user. Refresh and try again."));
            EmailInput.SmtpPassword = string.Empty;
            SelectedMode = "edit-email";
            db.ChangeTracker.Clear();
            await LoadAsync(cancellationToken);
            if (EmailSettings is not null)
                EmailInput.RowVersion = Convert.ToBase64String(EmailSettings.RowVersion);
            return Page();
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            EmailInput.SmtpPassword = string.Empty;
            SelectedMode = "edit-email";
            await LoadAsync(cancellationToken);
            return Page();
        }

        SuccessMessage = IsGlobalDefaults
            ? Loc.T("Global outgoing sender email settings were updated.")
            : Loc.T("Company outgoing sender email settings were updated for {0}.", ParameterScopeLabel);
        return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope });
    }

    public async Task<IActionResult> OnPostResetEmailSettingsAsync(
        string roleDashboard, string? rowVersion, CancellationToken cancellationToken)
    {
        var access = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (access is not null) return access;
        ResolveParameterScope();
        if (!CanManageEmailSettings || companyEmailSettings is null || IsGlobalDefaults || ParameterCompanyId is null)
            return Forbid();

        byte[]? rowVersionBytes = null;
        if (!string.IsNullOrWhiteSpace(rowVersion))
        {
            try { rowVersionBytes = Convert.FromBase64String(rowVersion); }
            catch (FormatException)
            {
                ErrorMessage = Loc.T("The email settings version is invalid. Refresh and try again.");
                return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope });
            }
        }

        try
        {
            await companyEmailSettings.ResetToGlobalAsync(ParameterCompanyId.Value, rowVersionBytes, CurrentUserId(), cancellationToken);
            SuccessMessage = Loc.T("Outgoing sender email now inherits the Global default.");
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = Loc.T("Email settings were changed by another user. Refresh and try again.");
        }

        return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope });
    }

    public async Task<IActionResult> OnPostSendTestEmailAsync(
        string roleDashboard, CancellationToken cancellationToken)
    {
        var access = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (access is not null) return access;
        ResolveParameterScope();
        if (!CanManageEmailSettings || companyEmailSettings is null || emailSender is null) return Forbid();
        if (!IsGlobalDefaults && ParameterCompanyId is null) return Forbid();

        var recipient = TestEmailRecipient?.Trim() ?? string.Empty;
        if (!CompanyEmailSettingsService.IsValidEmail(recipient))
        {
            ErrorMessage = Loc.T("Enter a valid recipient email address to send a test email.");
            return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope, mode = "edit-email" });
        }

        var effective = await companyEmailSettings.ResolveEffectiveAsync(ParameterCompanyId, preferAccountingFallback: false, cancellationToken);
        if (effective is null)
        {
            ErrorMessage = Loc.T("Save a valid sender email and SMTP host before sending a test email.");
            return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope, mode = "edit-email" });
        }

        try
        {
            var subject = Loc.T("[TEST] Outgoing email check · {0}", ParameterScopeLabel);
            var body = Loc.T("This is a test email from HQ HRMS verifying outgoing mail delivery for {0}.\nSender: {1} <{2}>\nSMTP server: {3}:{4}",
                ParameterScopeLabel, effective.FromName, effective.FromEmail, effective.Host, effective.Port);
            await emailSender.SendAsync(new EmailMessage(recipient, subject, body, CompanyId: ParameterCompanyId), cancellationToken);
            SuccessMessage = Loc.T("Test email sent to {0} from {1}.", recipient, effective.FromEmail);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ErrorMessage = ex switch
            {
                MailKit.Security.SslHandshakeException => Loc.T("Test email failed: the mail server's SSL/TLS certificate is expired or untrusted."),
                _ when ex.GetBaseException() is System.Security.Authentication.AuthenticationException => Loc.T("Test email failed: the mail server's SSL/TLS certificate is expired or untrusted."),
                MailKit.Security.AuthenticationException => Loc.T("Test email failed: the SMTP server rejected the mailbox username or password."),
                _ when ex.GetBaseException() is System.Net.Sockets.SocketException or TimeoutException => Loc.T("Test email failed: could not connect to the SMTP server. Check the host, port, and firewall."),
                _ => Loc.T("Test email failed ({0}). Check the SMTP host, port, mailbox credentials, and sender address.", ex.GetType().Name)
            };
        }

        return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope, mode = "edit-email" });
    }

    public async Task<IActionResult> OnPostSaveAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var access = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (access is not null) return access;
        if (!CanEdit) return Forbid();
        ResolveParameterScope();
        await parameters.EnsureReadyForScopeAsync(ParameterCompanyId, cancellationToken);

        ModelState.Clear();
        TryValidateModel(Input, nameof(Input));

        var setting = await parameters.FindSafeSettingForScopeAsync(Input.Id, ParameterCompanyId, cancellationToken);
        if (setting is null) return NotFound();
        var parameter = (await parameters.GetSafeParametersForScopeAsync(ParameterCompanyId, cancellationToken))
            .FirstOrDefault(value => value.Id == setting.Id);
        if (parameter is null || !CanAccessCategory(parameter.Category) || !parameter.Editable) return Forbid();

        var validationError = parameters.ValidateValue(parameter, Input.Value);
        if (validationError is not null) ModelState.AddModelError("Input.Value", validationError);
        if (!TryApplyRowVersion(setting, Input.RowVersion))
            ModelState.AddModelError(string.Empty, Loc.T("The parameter version is invalid. Refresh and try again."));

        if (!ModelState.IsValid)
        {
            SelectedMode = "edit";
            SelectedParameter = parameter;
            await LoadAsync(cancellationToken);
            return Page();
        }

        var savedAt = DateTimeOffset.UtcNow;
        var userId = CurrentUserId();
        var oldValue = parameter.Value;
        var normalized = parameters.NormalizeValue(parameter, Input.Value);
        setting.ValueJson = parameters.ReplaceValue(setting, normalized);
        setting.IsOverride = !IsGlobalDefaults;
        setting.IsActive = parameter.IsActive;
        setting.UpdatedAt = savedAt;
        setting.UpdatedBy = userId;
        audit.Record("SystemSetting", AuditAction.Update, setting.Id,
            $"Updated safe system parameter {parameter.Code}.",
            new { parameter.Code, OldValue = oldValue, NewValue = normalized, parameter.Category });

        if (parameter.Code == SystemParameterService.TimeZoneCode)
        {
            if (!IsGlobalDefaults && ParameterCompanyId is { } targetCompanyId)
            {
                if (setting.IsActive)
                {
                    var company = await db.Companies.FirstOrDefaultAsync(
                        c => c.Id == targetCompanyId && c.DeletedAt == null,
                        cancellationToken);
                    if (company is not null)
                    {
                        company.Timezone = normalized;
                        company.UpdatedAt = savedAt;
                        company.UpdatedBy = userId;
                    }
                }
            }
            else if (IsGlobalDefaults && setting.IsActive)
            {
                var overriddenCompanyIds = await db.SystemSettings.AsNoTracking()
                    .Where(s => s.CompanyId != null
                        && s.SettingKey == SystemParameterService.TimeZoneSettingKey
                        && s.IsOverride
                        && s.DeletedAt == null)
                    .Select(s => s.CompanyId!.Value)
                    .Distinct()
                    .ToListAsync(cancellationToken);
                var inheritingCompanies = await db.Companies
                    .Where(c => c.DeletedAt == null && !overriddenCompanyIds.Contains(c.Id))
                    .ToListAsync(cancellationToken);
                foreach (var company in inheritingCompanies)
                {
                    if (string.IsNullOrWhiteSpace(company.Timezone)
                        || string.Equals(company.Timezone.Trim(), oldValue, StringComparison.OrdinalIgnoreCase))
                    {
                        company.Timezone = normalized;
                        company.UpdatedAt = savedAt;
                        company.UpdatedBy = userId;
                    }
                }
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            settingsCacheSignal?.Invalidate();
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError(string.Empty, Loc.T("This parameter was changed by another user. Refresh and try again."));
            db.ChangeTracker.Clear();
            await LoadFailedEditorAsync(setting.Id, cancellationToken);
            return Page();
        }

        if (parameter.Code == "SESSION_TIMEOUT" && int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out var newTimeoutMinutes))
        {
            var auth = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (auth.Succeeded && auth.Principal is not null)
            {
                var now = DateTimeOffset.UtcNow;
                auth.Properties.AllowRefresh = true;
                auth.Properties.IssuedUtc = now;
                auth.Properties.ExpiresUtc = now.AddMinutes(newTimeoutMinutes);
                auth.Properties.Items[SessionStamp.SessionTimeoutItemKey] = newTimeoutMinutes.ToString(CultureInfo.InvariantCulture);
                await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, auth.Principal, auth.Properties);
            }
        }

        SuccessMessage = Loc.T("{0} was updated successfully.", Loc.T(parameter.Name));
        return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope });
    }

    public async Task<IActionResult> OnPostToggleStatusAsync(
        string roleDashboard, long parameterId, string rowVersion, CancellationToken cancellationToken)
    {
        var access = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (access is not null) return access;
        if (!CanEdit) return Forbid();
        ResolveParameterScope();
        await parameters.EnsureReadyForScopeAsync(ParameterCompanyId, cancellationToken);

        var setting = await parameters.FindSafeSettingForScopeAsync(parameterId, ParameterCompanyId, cancellationToken);
        if (setting is null) return NotFound();
        var parameter = (await parameters.GetSafeParametersForScopeAsync(ParameterCompanyId, cancellationToken))
            .FirstOrDefault(value => value.Id == setting.Id);
        if (parameter is null || !parameter.Editable || !CanAccessCategory(parameter.Category)) return Forbid();
        if (!TryApplyRowVersion(setting, rowVersion))
        {
            ErrorMessage = Loc.T("The parameter changed before your request completed. Refresh and try again.");
            return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope });
        }

        setting.ValueJson = parameters.ReplaceValue(setting, parameter.Value);
        setting.IsActive = !parameter.IsActive;
        setting.IsOverride = !IsGlobalDefaults;
        setting.UpdatedAt = DateTimeOffset.UtcNow;
        setting.UpdatedBy = CurrentUserId();
        audit.Record("SystemSetting", AuditAction.Update, setting.Id,
            $"{(setting.IsActive ? "Activated" : "Deactivated")} safe system parameter {parameter.Code}.",
            new { parameter.Code, IsActive = setting.IsActive, parameter.Category });
        if (!IsGlobalDefaults
            && parameter.Code == SystemParameterService.TimeZoneCode
            && ParameterCompanyId is { } targetCompanyId)
        {
            var company = await db.Companies.FirstOrDefaultAsync(
                c => c.Id == targetCompanyId && c.DeletedAt == null,
                cancellationToken);
            if (company is not null)
            {
                company.Timezone = setting.IsActive
                    ? CompanyTimeService.NormalizeTimeZoneId(parameter.Value)
                    : await parameters.GetGlobalTimeZoneAsync(cancellationToken);
                company.UpdatedAt = setting.UpdatedAt;
                company.UpdatedBy = setting.UpdatedBy;
            }
        }
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            settingsCacheSignal?.Invalidate();
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = Loc.T("The parameter was changed by another user. Refresh and try again.");
            return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope });
        }

        SuccessMessage = setting.IsActive ? Loc.T("{0} is now active.", Loc.T(parameter.Name)) : Loc.T("{0} is now inactive.", Loc.T(parameter.Name));
        return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope });
    }

    public async Task<IActionResult> OnPostResetToGlobalAsync(
        string roleDashboard, long parameterId, string rowVersion, CancellationToken cancellationToken)
    {
        var access = await ValidateDashboardAccessAsync(roleDashboard, cancellationToken);
        if (access is not null) return access;
        ResolveParameterScope();
        if (!CanEdit || IsGlobalDefaults) return Forbid();
        await parameters.EnsureReadyForScopeAsync(ParameterCompanyId, cancellationToken);

        var setting = await parameters.FindSafeSettingForScopeAsync(parameterId, ParameterCompanyId, cancellationToken);
        if (setting is null) return NotFound();
        var parameter = (await parameters.GetSafeParametersForScopeAsync(ParameterCompanyId, cancellationToken))
            .FirstOrDefault(value => value.Id == setting.Id);
        if (parameter is null || !parameter.Editable || !CanAccessCategory(parameter.Category)) return Forbid();
        if (!TryApplyRowVersion(setting, rowVersion))
        {
            ErrorMessage = Loc.T("The parameter changed before your request completed. Refresh and try again.");
            return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope });
        }

        setting.IsOverride = false;
        setting.UpdatedAt = DateTimeOffset.UtcNow;
        setting.UpdatedBy = CurrentUserId();
        if (parameter.Code == SystemParameterService.TimeZoneCode && ParameterCompanyId is { } targetCompanyId)
        {
            var globalTz = await parameters.GetGlobalTimeZoneAsync(cancellationToken);
            setting.ValueJson = parameters.ReplaceValue(setting, globalTz);
            var company = await db.Companies.FirstOrDefaultAsync(
                c => c.Id == targetCompanyId && c.DeletedAt == null,
                cancellationToken);
            if (company is not null)
            {
                company.Timezone = globalTz;
                company.UpdatedAt = setting.UpdatedAt;
                company.UpdatedBy = setting.UpdatedBy;
            }
        }
        audit.Record("SystemSetting", AuditAction.Update, setting.Id,
            $"Reset safe system parameter {parameter.Code} to its Global value.",
            new { parameter.Code, parameter.Category, Scope = "InheritedFromGlobal" });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            settingsCacheSignal?.Invalidate();
            SuccessMessage = Loc.T("{0} now inherits the Global value.", Loc.T(parameter.Name));
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = Loc.T("The parameter was changed by another user. Refresh and try again.");
        }

        return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard, parameterScope = ParameterScope });
    }

    private async Task<IActionResult?> ValidateDashboardAccessAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        _roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))
            ?? catalog.FindByRoleCode(_roleCode)!;
        if (Definition is null) return Forbid();
        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
            return LocalRedirect(dashboardResolver.Resolve(_roleCode));

        if (navigation.IsDatabaseDriven)
        {
            if (ParameterScope is not ("company" or "global")) return Forbid();
            var permissionSlug = db.CompanyAuthorizationEnabled
                ? ParameterScope == "global" ? "system-parameter-global" : "system-parameter-company"
                : "system-parameter-setup";
            var moduleAccess = await navigation.GetModuleAccessAsync(User, permissionSlug, cancellationToken);
            if (moduleAccess is null) return Forbid();
            CanEdit = moduleAccess.CanEdit;
            CanViewGlobalParameters = db.CompanyAuthorizationEnabled
                ? await navigation.GetModuleAccessAsync(User, "system-parameter-global", cancellationToken) != null : !IsHrManager;
            CanViewCompanyParameters = !db.CompanyAuthorizationEnabled
                || await navigation.GetModuleAccessAsync(User, "system-parameter-company", cancellationToken) != null;
        }
        else
        {
            if (_roleCode is not ("SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER")) return Forbid();
            CanEdit = true;
        }
        return null;
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        var all = (await parameters.GetSafeParametersForScopeAsync(ParameterCompanyId, cancellationToken))
            .Where(value => CanAccessCategory(value.Category)).ToArray();
        TotalCount = all.Length;
        ActiveCount = all.Count(value => value.IsActive);
        EditableCount = all.Count(value => value.Editable && CanEdit);

        IEnumerable<SystemParameterView> query = all;
        if (!string.IsNullOrWhiteSpace(Search))
        {
            var search = Search.Trim();
            query = query.Where(value => value.Code.Contains(search, StringComparison.OrdinalIgnoreCase)
                || value.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || value.Description.Contains(search, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(Category))
            query = query.Where(value => value.Category.Equals(Category, StringComparison.OrdinalIgnoreCase));
        if (Status == "active") query = query.Where(value => value.IsActive);
        if (Status == "inactive") query = query.Where(value => !value.IsActive);
        Parameters = query.ToArray();

        EmailSettings = companyEmailSettings is not null && !IsHrManager
            ? await companyEmailSettings.GetViewAsync(ParameterCompanyId, cancellationToken)
            : null;
        if (EmailSettings is not null)
        {
            TotalCount++;
            if (EmailSettings.IsConfigured) ActiveCount++;
            if (CanManageEmailSettings) EditableCount++;
            var searchTerm = Search?.Trim();
            var matchesSearch = string.IsNullOrWhiteSpace(searchTerm)
                || CompanyEmailSettingsService.ParameterCode.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                || CompanyEmailSettingsService.DisplayName.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                || (EmailSettings.FromEmail?.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) ?? false)
                || (EmailSettings.SmtpHost?.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) ?? false)
                || "sender email smtp".Contains(searchTerm, StringComparison.OrdinalIgnoreCase);
            var matchesCategory = string.IsNullOrWhiteSpace(Category)
                || Category.Equals(CompanyEmailSettingsService.CategoryName, StringComparison.OrdinalIgnoreCase);
            var matchesStatus = string.IsNullOrWhiteSpace(Status)
                || (Status == "active" && EmailSettings.IsConfigured)
                || (Status == "inactive" && !EmailSettings.IsConfigured);
            EmailSettingsVisible = matchesSearch && matchesCategory && matchesStatus;
        }
    }

    private async Task LoadFailedEditorAsync(long id, CancellationToken cancellationToken)
    {
        SelectedMode = "edit";
        await LoadAsync(cancellationToken);
        SelectedParameter = (await parameters.GetSafeParametersForScopeAsync(ParameterCompanyId, cancellationToken)).FirstOrDefault(value => value.Id == id);
        if (SelectedParameter is not null) Input.RowVersion = Convert.ToBase64String(SelectedParameter.RowVersion);
    }

    private bool CanAccessCategory(string category) => !IsHrManager || parameters.HrCategories.Contains(category);

    private long? ParameterCompanyId => IsGlobalDefaults ? null : User.GetCompanyId();

    private void ResolveParameterScope()
    {
        IsGlobalDefaults = string.Equals(ParameterScope, "global", StringComparison.OrdinalIgnoreCase);
        if (IsGlobalDefaults && IsHrManager) IsGlobalDefaults = false;
        ParameterScope = IsGlobalDefaults ? "global" : "company";
    }

    private bool TryApplyRowVersion(Models.SystemSetting setting, string? encoded)
    {
        try
        {
            var rowVersion = Convert.FromBase64String(encoded ?? string.Empty);
            if (rowVersion.Length == 0) return false;
            db.Entry(setting).Property(value => value.RowVersion).OriginalValue = rowVersion;
            return true;
        }
        catch (FormatException) { return false; }
    }

    private long? CurrentUserId() => long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public sealed class ParameterInput
    {
        public long Id { get; set; }
        public string RowVersion { get; set; } = string.Empty;
        [Required, StringLength(200)] public string Value { get; set; } = string.Empty;

        public static ParameterInput From(SystemParameterView value) => new()
        {
            Id = value.Id,
            RowVersion = Convert.ToBase64String(value.RowVersion),
            Value = value.Value
        };
    }

    public sealed class EmailSenderSettingsInput
    {
        public string? FromEmail { get; set; }
        public string? FromName { get; set; }
        public string? ReplyTo { get; set; }
        public bool UseCustomSmtp { get; set; }
        public string? SmtpHost { get; set; }
        public int? SmtpPort { get; set; } = 587;
        public bool EnableSsl { get; set; } = true;
        public string? SmtpUsername { get; set; }
        public string? SmtpPassword { get; set; }
        public string RowVersion { get; set; } = string.Empty;

        public static EmailSenderSettingsInput From(CompanyEmailSettingsView view, bool isGlobal) => new()
        {
            FromEmail = view.FromEmail,
            FromName = view.FromName,
            ReplyTo = view.ReplyTo,
            UseCustomSmtp = isGlobal ? !string.IsNullOrWhiteSpace(view.SmtpHost) : view.UseCustomSmtp,
            SmtpHost = isGlobal || view.UseCustomSmtp ? view.SmtpHost : string.Empty,
            SmtpPort = view.SmtpPort > 0 ? view.SmtpPort : 587,
            EnableSsl = view.EnableSsl,
            SmtpUsername = isGlobal || view.UseCustomSmtp ? view.SmtpUsername : string.Empty,
            SmtpPassword = string.Empty,
            RowVersion = Convert.ToBase64String(view.RowVersion)
        };
    }
}
