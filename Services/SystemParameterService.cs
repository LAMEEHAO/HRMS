using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

public sealed record SystemParameterDefinition(
    string Code,
    string Name,
    string Category,
    string DataType,
    string DefaultValue,
    string Description,
    bool Editable = true);

public sealed record SystemParameterView(
    long Id,
    string Code,
    string Name,
    string Category,
    string Value,
    string DataType,
    string Description,
    bool Editable,
    bool IsActive,
    DateTimeOffset UpdatedDate,
    long? UpdatedBy,
    string UpdatedByName,
    byte[] RowVersion,
    bool IsInherited,
    bool IsCompanyOverride,
    string ScopeLabel);

public sealed record SystemParameterRuntimeValues(
    string EmployeeIdPrefix,
    string DefaultCountry,
    string DefaultCurrency,
    string DateFormat,
    int DefaultPageSize,
    int SessionTimeoutMinutes,
    int DefaultLeaveYear,
    string TimeZone = CompanyTimeService.DefaultTimeZoneId)
{
    // Fixed product branding for login pages and exports, not an editable parameter.
    public string SystemName => "HQ HRMS";

    public static SystemParameterRuntimeValues Defaults { get; } = new(
        "EMP", "Malaysia", "MYR", "dd MMM yyyy", 20, 480, DateTime.UtcNow.Year, CompanyTimeService.DefaultTimeZoneId);

    public string FormatDate(DateOnly value) => value.ToString(DateFormat, CultureInfo.InvariantCulture);
    public string FormatDate(DateTime value) => value.ToString(DateFormat, CultureInfo.InvariantCulture);
    public string FormatDate(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, CompanyTimeService.Resolve(TimeZone)).ToString(DateFormat, CultureInfo.InvariantCulture);
    public string FormatDateTime(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, CompanyTimeService.Resolve(TimeZone)).ToString($"{DateFormat}, h:mm tt", CultureInfo.InvariantCulture);
    public string FormatTime(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, CompanyTimeService.Resolve(TimeZone)).ToString("h:mm tt", CultureInfo.InvariantCulture);
}

public interface ISystemParameterService
{
    IReadOnlyList<string> Categories { get; }
    IReadOnlySet<string> HrCategories { get; }
    Task EnsureReadyAsync(CancellationToken cancellationToken = default);
    Task EnsureReadyForScopeAsync(long? companyId, CancellationToken cancellationToken = default);
    Task<string> GetGlobalTimeZoneAsync(CancellationToken cancellationToken = default);
    Task<SystemParameterRuntimeValues> GetRuntimeValuesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SystemParameterView>> GetSafeParametersAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SystemParameterView>> GetSafeParametersForScopeAsync(long? companyId, CancellationToken cancellationToken = default);
    Task<SystemSetting?> FindSafeSettingAsync(long id, CancellationToken cancellationToken = default);
    Task<SystemSetting?> FindSafeSettingForScopeAsync(long id, long? companyId, CancellationToken cancellationToken = default);
    SystemParameterView? ToView(SystemSetting setting, IReadOnlyDictionary<long, string>? userNames = null);
    string? ValidateValue(SystemParameterView parameter, string? value);
    string NormalizeValue(SystemParameterView parameter, string value);
    string ReplaceValue(SystemSetting setting, string value);
}

/// <summary>
/// Owns the explicit allow-list for settings that may be shown in the browser.
/// It never reads arbitrary appsettings keys, environment variables, secrets,
/// connection strings, API keys, or rows marked sensitive.
/// </summary>
public sealed class SystemParameterService(
    HrmsDbContext db,
    ICurrentCompanyContext companyContext,
    IMemoryCache? cache = null,
    ISettingsCacheSignal? settingsCacheSignal = null,
    IOptions<NavigationOptions>? navigationOptions = null) : ISystemParameterService
{
    public const string TimeZoneCode = "TIMEZONE";
    public const string TimeZoneSettingKey = "parameter.timezone";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private SystemParameterRuntimeValues? _runtimeValues;

    private static readonly SystemParameterDefinition[] Definitions =
    [
        new("EMPLOYEE_ID_PREFIX", "Employee ID Prefix", "Employee", "Prefix", "EMP", "Employee numbers use the company code as prefix. Set a company override here to use a different prefix for that company."),
        new("DEFAULT_COUNTRY", "Default Country", "General", "Country", "Malaysia", "Country preselected for new organisation and employee records."),
        new("DEFAULT_CURRENCY", "Default Currency", "Payroll", "Currency", "MYR", "ISO currency code used for monetary values."),
        new("DATE_FORMAT", "Date Format", "General", "Date Format", "dd MMM yyyy", "Standard display format for dates across the HRMS."),
        new(TimeZoneCode, "Time Zone", "General", "Time Zone", CompanyTimeService.DefaultTimeZoneId, "IANA time zone used for company business dates, schedules, and audit timestamps."),
        new("DEFAULT_PAGE_SIZE", "Default Page Size", "General", "Integer", "20", "Default number of records shown in a list."),
        new("RECRUITMENT_INVITATION_DAYS", "Candidate invitation validity", "Recruitment", "Integer", "7", "Private invitation lifetime in days (1–30)."),
        new("RECRUITMENT_DECISION_DAYS", "Interview decision target", "Recruitment", "Integer", "3", "Working days after interview completion (1–30; weekends excluded)."),
        new("SESSION_TIMEOUT", "Session Timeout", "Security", "Minutes", "480", "Idle session duration in minutes before re-authentication is required."),
        new("DEFAULT_LEAVE_YEAR", "Default Leave Year", "Leave", "Year", DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture), "Leave year selected by default for leave administration.")
    ];

    private static readonly IReadOnlyDictionary<string, SystemParameterDefinition> ByKey = Definitions
        .ToDictionary(value => Key(value.Code), StringComparer.OrdinalIgnoreCase);
    private static readonly string[] SafeKeys = Definitions.Select(value => Key(value.Code)).ToArray();

    public IReadOnlyList<string> Categories { get; } =
        ["General", "Email", "HR", "Employee", "Leave", "Payroll", "KPI/Appraisal", "LMS", "Security"];

    public IReadOnlySet<string> HrCategories { get; } = new HashSet<string>(
        ["HR", "Employee", "Leave", "Payroll", "KPI/Appraisal", "LMS"],
        StringComparer.OrdinalIgnoreCase);

    public Task EnsureReadyAsync(CancellationToken cancellationToken = default) =>
        EnsureReadyForScopeAsync(companyContext.CompanyId, cancellationToken);

    public async Task EnsureReadyForScopeAsync(long? scopeCompanyId, CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                IF OBJECT_ID(N'dbo.system_settings', N'U') IS NULL
                    THROW 52600, 'dbo.system_settings is required for System Parameter Setup.', 1;
                IF OBJECT_ID(N'dbo.seq_system_settings', N'SO') IS NULL
                    THROW 52601, 'dbo.seq_system_settings is required for System Parameter Setup.', 1;
                """, cancellationToken);

            var existing = await db.SystemSettings
                .Where(value => value.CompanyId == scopeCompanyId && value.DeletedAt == null)
                .Select(value => value.SettingKey)
                .ToListAsync(cancellationToken);
            var existingKeys = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var now = DateTimeOffset.UtcNow;

            var globalTemplates = scopeCompanyId.HasValue
                ? await db.SystemSettings.AsNoTracking()
                    .Where(value => value.CompanyId == null && value.DeletedAt == null && SafeKeys.Contains(value.SettingKey))
                    .ToDictionaryAsync(value => value.SettingKey, StringComparer.OrdinalIgnoreCase, cancellationToken)
                : new Dictionary<string, SystemSetting>(StringComparer.OrdinalIgnoreCase);

            var companyTz = scopeCompanyId.HasValue
                ? await db.Companies.AsNoTracking()
                    .Where(value => value.Id == scopeCompanyId.Value && value.DeletedAt == null)
                    .Select(value => value.Timezone)
                    .SingleOrDefaultAsync(cancellationToken)
                : null;

            foreach (var definition in Definitions)
            {
                var key = Key(definition.Code);
                if (existingKeys.Contains(key)) continue;
                var initial = globalTemplates.TryGetValue(key, out var template)
                    ? ReadMetadata(template.ValueJson).Value ?? definition.DefaultValue
                    : definition.DefaultValue;
                var isOverride = false;
                if (definition.Code == TimeZoneCode
                    && scopeCompanyId.HasValue
                    && CompanyTimeService.IsValidTimeZoneId(companyTz))
                {
                    var normalizedCompanyTz = CompanyTimeService.NormalizeTimeZoneId(companyTz!);
                    isOverride = !string.Equals(normalizedCompanyTz, initial, StringComparison.OrdinalIgnoreCase);
                    initial = normalizedCompanyTz;
                }
                db.SystemSettings.Add(new SystemSetting
                {
                    CompanyId = scopeCompanyId,
                    SettingKey = key,
                    ValueJson = Serialize(definition, initial),
                    Description = definition.Description,
                    IsSensitive = false,
                    IsActive = true,
                    IsOverride = isOverride,
                    CreatedAt = now
                });
            }

            if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<string> GetGlobalTimeZoneAsync(CancellationToken cancellationToken = default)
    {
        var setting = await db.SystemSettings.AsNoTracking()
            .Where(value => value.CompanyId == null
                && value.SettingKey == TimeZoneSettingKey
                && !value.IsSensitive
                && value.DeletedAt == null
                && value.IsActive)
            .OrderByDescending(value => value.UpdatedAt ?? value.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var raw = setting is null ? null : ReadMetadata(setting.ValueJson).Value;
        return CompanyTimeService.IsValidTimeZoneId(raw)
            ? CompanyTimeService.NormalizeTimeZoneId(raw!)
            : CompanyTimeService.DefaultTimeZoneId;
    }

    public Task<IReadOnlyList<SystemParameterView>> GetSafeParametersAsync(CancellationToken cancellationToken = default) =>
        GetSafeParametersForScopeAsync(companyContext.CompanyId, cancellationToken);

    public async Task<IReadOnlyList<SystemParameterView>> GetSafeParametersForScopeAsync(
        long? scopeCompanyId, CancellationToken cancellationToken = default)
    {
        await EnsureReadyForScopeAsync(scopeCompanyId, cancellationToken);
        var settings = await db.SystemSettings.AsNoTracking()
            .Where(value => value.CompanyId == scopeCompanyId && !value.IsSensitive && value.DeletedAt == null)
            .ToListAsync(cancellationToken);
        var globalSettings = scopeCompanyId.HasValue
            ? await db.SystemSettings.AsNoTracking()
                .Where(value => value.CompanyId == null && !value.IsSensitive && value.DeletedAt == null)
                .ToDictionaryAsync(value => value.SettingKey, StringComparer.OrdinalIgnoreCase, cancellationToken)
            : new Dictionary<string, SystemSetting>(StringComparer.OrdinalIgnoreCase);
        var companyTz = scopeCompanyId.HasValue
            ? await db.Companies.AsNoTracking()
                .Where(value => value.Id == scopeCompanyId.Value && value.DeletedAt == null)
                .Select(value => value.Timezone)
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        var globalTz = globalSettings.TryGetValue(TimeZoneSettingKey, out var globalTzSetting)
            && ReadMetadata(globalTzSetting.ValueJson).Value is { } rawGlobalTz
            && CompanyTimeService.IsValidTimeZoneId(rawGlobalTz)
            ? CompanyTimeService.NormalizeTimeZoneId(rawGlobalTz)
            : CompanyTimeService.DefaultTimeZoneId;
        var effectiveSettings = settings.Select(value =>
                scopeCompanyId.HasValue && !value.IsOverride && globalSettings.TryGetValue(value.SettingKey, out var global)
                    ? global : value)
            .ToArray();
        var userIds = effectiveSettings.Select(value => value.UpdatedBy ?? value.CreatedBy).Where(value => value.HasValue)
            .Select(value => value!.Value).Distinct().ToArray();
        var users = await db.Users.AsNoTracking().Where(value => userIds.Contains(value.Id))
            .ToDictionaryAsync(value => value.Id, value => value.Email, cancellationToken);
        return settings.Select(value =>
            {
                SystemSetting? global = null;
                var inherited = scopeCompanyId.HasValue && !value.IsOverride
                    && globalSettings.TryGetValue(value.SettingKey, out global);
                var view = ToViewCore(value, inherited ? global! : value, users, inherited, value.IsOverride);
                if (view is not null
                    && view.Code == TimeZoneCode
                    && scopeCompanyId.HasValue
                    && view.IsActive
                    && CompanyTimeService.IsValidTimeZoneId(companyTz))
                {
                    var normalizedCompanyTz = CompanyTimeService.NormalizeTimeZoneId(companyTz!);
                    if (!string.Equals(view.Value, normalizedCompanyTz, StringComparison.OrdinalIgnoreCase))
                    {
                        var isOverride = !string.Equals(normalizedCompanyTz, globalTz, StringComparison.OrdinalIgnoreCase);
                        var isInherited = !isOverride && globalSettings.ContainsKey(TimeZoneSettingKey);
                        view = view with
                        {
                            Value = normalizedCompanyTz,
                            IsInherited = isInherited,
                            IsCompanyOverride = isOverride,
                            ScopeLabel = isInherited ? "Inherited from Global" : isOverride ? "Company override" : "Global default"
                        };
                    }
                }
                return view;
            }).Where(value => value is not null)
            .Cast<SystemParameterView>()
            .OrderBy(value => Array.IndexOf(Categories.ToArray(), value.Category))
            .ThenBy(value => value.Name)
            .ToArray();
    }

    public async Task<SystemParameterRuntimeValues> GetRuntimeValuesAsync(CancellationToken cancellationToken = default)
    {
        if (_runtimeValues is not null) return _runtimeValues;

        // Reading a dashboard/master page must not insert defaults or backfill data.
        // Missing company rows still inherit Global; explicit setup actions own initialization.
        var scope = companyContext.CompanyId;
        var cacheSeconds = navigationOptions?.Value.CacheSeconds ?? 60;
        var cacheKey = cache is not null && cacheSeconds > 0
            ? $"hrms:runtime-params:v{settingsCacheSignal?.Version ?? 0}:{scope?.ToString(CultureInfo.InvariantCulture) ?? "global"}"
            : null;
        if (cacheKey is not null && cache!.TryGetValue(cacheKey, out SystemParameterRuntimeValues? cachedValues) && cachedValues is not null)
        {
            _runtimeValues = cachedValues;
            return cachedValues;
        }

        var candidates = await db.SystemSettings.AsNoTracking()
            .Where(s => SafeKeys.Contains(s.SettingKey) && !s.IsSensitive && s.DeletedAt == null
                && (s.CompanyId == null || s.CompanyId == scope)).ToListAsync(cancellationToken);
        var active = candidates.GroupBy(s => s.SettingKey, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.FirstOrDefault(s => s.CompanyId == scope && scope.HasValue && s.IsOverride)
                ?? g.FirstOrDefault(s => s.CompanyId == null) ?? g.First())
            .Select(s => ToView(s)).Where(value => value is not null && value.IsActive).Select(value => value!)
            .ToDictionary(value => value.Code, value => value.Value, StringComparer.OrdinalIgnoreCase);

        static string Read(
            IReadOnlyDictionary<string, string> values,
            string code,
            string fallback) =>
            values.TryGetValue(code, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;

        var defaults = SystemParameterRuntimeValues.Defaults;
        var pageSizeValue = Read(active, "DEFAULT_PAGE_SIZE", defaults.DefaultPageSize.ToString(CultureInfo.InvariantCulture));
        var timeoutValue = Read(active, "SESSION_TIMEOUT", defaults.SessionTimeoutMinutes.ToString(CultureInfo.InvariantCulture));
        var leaveYearValue = Read(active, "DEFAULT_LEAVE_YEAR", defaults.DefaultLeaveYear.ToString(CultureInfo.InvariantCulture));
        var companyTz = scope.HasValue
            ? await db.Companies.AsNoTracking()
                .Where(c => c.Id == scope.Value && c.DeletedAt == null)
                .Select(c => c.Timezone)
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        var rawParamTz = Read(active, TimeZoneCode, defaults.TimeZone);
        var effectiveTz = CompanyTimeService.IsValidTimeZoneId(companyTz)
            ? CompanyTimeService.NormalizeTimeZoneId(companyTz!)
            : CompanyTimeService.IsValidTimeZoneId(rawParamTz)
                ? CompanyTimeService.NormalizeTimeZoneId(rawParamTz)
                : defaults.TimeZone;

        _runtimeValues = new SystemParameterRuntimeValues(
            Read(active, "EMPLOYEE_ID_PREFIX", defaults.EmployeeIdPrefix).ToUpperInvariant(),
            Read(active, "DEFAULT_COUNTRY", defaults.DefaultCountry),
            Read(active, "DEFAULT_CURRENCY", defaults.DefaultCurrency).ToUpperInvariant(),
            Read(active, "DATE_FORMAT", defaults.DateFormat),
            int.TryParse(pageSizeValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pageSize)
                ? Math.Clamp(pageSize, 10, 200) : defaults.DefaultPageSize,
            int.TryParse(timeoutValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var timeout)
                ? Math.Clamp(timeout, 5, 1440) : defaults.SessionTimeoutMinutes,
            int.TryParse(leaveYearValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var leaveYear)
                ? Math.Clamp(leaveYear, 2000, 2100) : defaults.DefaultLeaveYear,
            effectiveTz);
        if (cacheKey is not null)
        {
            cache!.Set(cacheKey, _runtimeValues, TimeSpan.FromSeconds(Math.Clamp(cacheSeconds, 1, 300)));
        }
        return _runtimeValues;
    }

    public Task<SystemSetting?> FindSafeSettingAsync(long id, CancellationToken cancellationToken = default) =>
        FindSafeSettingForScopeAsync(id, companyContext.CompanyId, cancellationToken);

    public Task<SystemSetting?> FindSafeSettingForScopeAsync(
        long id, long? companyId, CancellationToken cancellationToken = default) =>
        db.SystemSettings.FirstOrDefaultAsync(value => value.Id == id
            && value.CompanyId == companyId && !value.IsSensitive && value.DeletedAt == null
            && SafeKeys.Contains(value.SettingKey), cancellationToken);

    public SystemParameterView? ToView(SystemSetting setting, IReadOnlyDictionary<long, string>? userNames = null) =>
        ToViewCore(setting, setting, userNames, false, setting.CompanyId.HasValue && setting.IsOverride);

    private SystemParameterView? ToViewCore(
        SystemSetting identity,
        SystemSetting effective,
        IReadOnlyDictionary<long, string>? userNames,
        bool inherited,
        bool companyOverride)
    {
        if (effective.IsSensitive || !ByKey.TryGetValue(identity.SettingKey, out var definition)) return null;
        var metadata = ReadMetadata(effective.ValueJson);
        var actorId = effective.UpdatedBy ?? effective.CreatedBy;
        var actor = actorId.HasValue && userNames is not null && userNames.TryGetValue(actorId.Value, out var name)
            ? name : actorId.HasValue ? Loc.T("User #{0}", actorId) : Loc.T("System");
        return new SystemParameterView(
            identity.Id, definition.Code, metadata.Name ?? definition.Name,
            metadata.Category ?? definition.Category, metadata.Value ?? string.Empty,
            metadata.DataType ?? definition.DataType, effective.Description ?? definition.Description,
            metadata.Editable ?? definition.Editable, effective.IsActive,
            effective.UpdatedAt ?? effective.CreatedAt, effective.UpdatedBy, actor, identity.RowVersion,
            inherited, companyOverride,
            inherited ? "Inherited from Global" : companyOverride ? "Company override" : "Global default");
    }

    public string? ValidateValue(SystemParameterView parameter, string? value)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalized)) return Loc.T("A parameter value is required.");
        if (normalized.Length > 200) return Loc.T("The value cannot exceed 200 characters.");

        return parameter.DataType switch
        {
            "Integer" when !int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) => Loc.T("Enter a whole number."),
            "Minutes" when !int.TryParse(normalized, out var minutes) || minutes is < 5 or > 1440 => Loc.T("Enter a session timeout from 5 to 1,440 minutes."),
            "Year" when !int.TryParse(normalized, out var year) || year is < 2000 or > 2100 => Loc.T("Enter a year from 2000 to 2100."),
            "Currency" when !Regex.IsMatch(normalized, "^[A-Za-z]{3}$") => Loc.T("Enter a 3-letter ISO currency code, for example MYR."),
            "Prefix" when !Regex.IsMatch(normalized, "^[A-Za-z0-9-]{1,10}$") => Loc.T("Use 1–10 letters, numbers, or hyphens."),
            "Country" when !Regex.IsMatch(normalized, "^[\\p{L} .'-]{2,100}$") => Loc.T("Enter a valid country name."),
            "Date Format" when normalized is not ("dd MMM yyyy" or "dd/MM/yyyy" or "MM/dd/yyyy" or "yyyy-MM-dd") => Loc.T("Choose one of the supported date formats."),
            "Time Zone" when !CompanyTimeService.IsValidTimeZoneId(normalized) => Loc.T("Choose a valid time zone."),
            "Integer" when parameter.Code == "DEFAULT_PAGE_SIZE" && int.Parse(normalized, CultureInfo.InvariantCulture) is < 10 or > 200 => Loc.T("Enter a page size from 10 to 200."),
            "Integer" when parameter.Code is "RECRUITMENT_INVITATION_DAYS" or "RECRUITMENT_DECISION_DAYS" && int.Parse(normalized, CultureInfo.InvariantCulture) is < 1 or > 30 => Loc.T("Enter between 1 and 30 days."),
            _ => null
        };
    }

    public string NormalizeValue(SystemParameterView parameter, string value) => parameter.DataType switch
    {
        "Currency" or "Prefix" => value.Trim().ToUpperInvariant(),
        "Time Zone" => CompanyTimeService.NormalizeTimeZoneId(value),
        _ => value.Trim()
    };

    public string ReplaceValue(SystemSetting setting, string value)
    {
        var definition = ByKey[setting.SettingKey];
        var metadata = ReadMetadata(setting.ValueJson);
        return JsonSerializer.Serialize(new ParameterMetadata(
            metadata.Name ?? definition.Name,
            metadata.Category ?? definition.Category,
            value,
            metadata.DataType ?? definition.DataType,
            metadata.Editable ?? definition.Editable), JsonOptions);
    }

    private static string Key(string code) => "parameter." + code.ToLowerInvariant();
    private static string Serialize(SystemParameterDefinition definition, string value) => JsonSerializer.Serialize(
        new ParameterMetadata(definition.Name, definition.Category, value, definition.DataType, definition.Editable), JsonOptions);

    private static ParameterMetadata ReadMetadata(string json)
    {
        try { return JsonSerializer.Deserialize<ParameterMetadata>(json, JsonOptions) ?? new(); }
        catch (JsonException) { return new(); }
    }

    private sealed record ParameterMetadata(
        string? Name = null,
        string? Category = null,
        string? Value = null,
        string? DataType = null,
        bool? Editable = null);
}
