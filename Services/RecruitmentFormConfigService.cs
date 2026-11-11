using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace HrmsLogin.Services;

public sealed class FormFieldDefinition
{
    public string Key { get; set; } = "";
    public string DefaultLabel { get; set; } = "";
    public string CustomLabel { get; set; } = "";
    public bool IsVisible { get; set; } = true;
    public bool IsRequired { get; set; } = false;
    public string? HelpText { get; set; }
    public bool LockVisible { get; set; }
    public bool LockRequired { get; set; }
    public string? Section { get; set; }
    public string? LockReason { get; set; }
    public bool IsReadOnly { get; set; }

    public string DisplayLabel => !string.IsNullOrWhiteSpace(CustomLabel) ? CustomLabel : DefaultLabel;
}

public sealed class StoredFormConfig
{
    public int Version { get; set; } = 1;
    public List<FormFieldDefinition> Fields { get; set; } = [];
}

public sealed class FormConfigSchema
{
    public string FormCode { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public int Version { get; set; } = 1;
    public string? LastChangedByName { get; set; }
    public DateTimeOffset? LastChangedAt { get; set; }
    public List<FormFieldDefinition> Fields { get; set; } = [];

    public FormFieldDefinition? GetField(string key) =>
        Fields.FirstOrDefault(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    public string Label(string key, string fallback = "") =>
        GetField(key)?.DisplayLabel ?? fallback;

    public bool IsVisible(string key, bool fallback = true) =>
        GetField(key)?.IsVisible ?? fallback;

    public bool IsRequired(string key, bool fallback = false) =>
        GetField(key)?.IsRequired ?? fallback;

    public string? Help(string key) =>
        GetField(key)?.HelpText;
}

public interface IRecruitmentFormConfigService
{
    Task<FormConfigSchema> GetFormConfigAsync(long companyId, string formCode, CancellationToken ct = default);
    Task<Dictionary<string, FormConfigSchema>> GetAllFormConfigsAsync(long companyId, CancellationToken ct = default);
    Task SaveFormConfigAsync(long companyId, string formCode, List<FormFieldDefinition> fields, long? actorId = null, CancellationToken ct = default);
    Task ResetFormConfigAsync(long companyId, string formCode, long? actorId = null, CancellationToken ct = default);
}

public sealed class RecruitmentFormConfigService(
    HrmsDbContext db,
    IMemoryCache cache,
    IHrmsAuditWriter? auditWriter = null) : IRecruitmentFormConfigService
{
    private const string SettingPrefix = "recruitment_form_config_";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);

    public static readonly IReadOnlyList<string> FormCodes = ["apply", "fillup", "prehire", "offer"];

    public async Task<FormConfigSchema> GetFormConfigAsync(long companyId, string formCode, CancellationToken ct = default)
    {
        var cacheKey = $"recruitment_form_{companyId}_{formCode}";
        if (cache.TryGetValue(cacheKey, out FormConfigSchema? cached) && cached != null)
            return cached;

        var defaults = GetDefaultSchema(formCode);
        var settingKey = SettingPrefix + formCode.ToLowerInvariant();
        var setting = await db.SystemSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.SettingKey == settingKey, ct);

        var version = 1;
        if (setting != null && !string.IsNullOrWhiteSpace(setting.ValueJson))
        {
            try
            {
                var trimmed = setting.ValueJson.Trim();
                List<FormFieldDefinition>? savedOverrides = null;
                if (trimmed.StartsWith('['))
                {
                    savedOverrides = JsonSerializer.Deserialize<List<FormFieldDefinition>>(trimmed);
                    version = 1;
                }
                else if (trimmed.StartsWith('{'))
                {
                    var stored = JsonSerializer.Deserialize<StoredFormConfig>(trimmed);
                    if (stored != null)
                    {
                        version = Math.Max(1, stored.Version);
                        savedOverrides = stored.Fields;
                    }
                }

                if (setting.IsActive && setting.DeletedAt == null && savedOverrides != null)
                {
                    foreach (var saved in savedOverrides)
                    {
                        var def = defaults.GetField(saved.Key);
                        if (def != null && !def.IsReadOnly)
                        {
                            if (!string.IsNullOrWhiteSpace(saved.CustomLabel)) def.CustomLabel = saved.CustomLabel.Trim();
                            if (!def.LockVisible) def.IsVisible = saved.IsVisible;
                            if (!def.LockRequired) def.IsRequired = saved.IsRequired;
                            def.HelpText = saved.HelpText?.Trim();
                        }
                    }
                }
            }
            catch
            {
                // Fall back to defaults on corrupt JSON
            }
        }

        defaults.Version = version;

        // Populate audit information (Last changed by <name> on <date>)
        if (setting != null)
        {
            var lastAudit = await db.AuditLogs.AsNoTracking()
                .Where(a => a.CompanyId == companyId && a.EntityType == "RecruitmentFormConfig" && a.EntityId == setting.Id)
                .OrderByDescending(a => a.CreatedAt)
                .FirstOrDefaultAsync(ct);

            if (lastAudit != null)
            {
                defaults.LastChangedAt = lastAudit.CreatedAt;
                if (lastAudit.UserId.HasValue)
                {
                    var name = await (from u in db.Users.AsNoTracking()
                                      join e in db.Employees.AsNoTracking() on u.EmployeeId equals e.Id into eg
                                      from emp in eg.DefaultIfEmpty()
                                      where u.Id == lastAudit.UserId.Value
                                      select emp != null && !string.IsNullOrWhiteSpace(emp.FullName) ? emp.FullName : (!string.IsNullOrWhiteSpace(u.DisplayName) ? u.DisplayName : u.Email))
                                      .FirstOrDefaultAsync(ct);
                    defaults.LastChangedByName = name ?? $"User #{lastAudit.UserId.Value}";
                }
            }
            else if (setting.UpdatedAt.HasValue || setting.CreatedAt != default)
            {
                defaults.LastChangedAt = setting.UpdatedAt ?? setting.CreatedAt;
                var changedUserId = setting.UpdatedBy ?? setting.CreatedBy;
                if (changedUserId.HasValue)
                {
                    var name = await (from u in db.Users.AsNoTracking()
                                      join e in db.Employees.AsNoTracking() on u.EmployeeId equals e.Id into eg
                                      from emp in eg.DefaultIfEmpty()
                                      where u.Id == changedUserId.Value
                                      select emp != null && !string.IsNullOrWhiteSpace(emp.FullName) ? emp.FullName : (!string.IsNullOrWhiteSpace(u.DisplayName) ? u.DisplayName : u.Email))
                                      .FirstOrDefaultAsync(ct);
                    defaults.LastChangedByName = name ?? $"User #{changedUserId.Value}";
                }
            }
        }

        cache.Set(cacheKey, defaults, CacheDuration);
        return defaults;
    }

    public async Task<Dictionary<string, FormConfigSchema>> GetAllFormConfigsAsync(long companyId, CancellationToken ct = default)
    {
        var result = new Dictionary<string, FormConfigSchema>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in FormCodes)
        {
            result[code] = await GetFormConfigAsync(companyId, code, ct);
        }
        return result;
    }

    public async Task SaveFormConfigAsync(long companyId, string formCode, List<FormFieldDefinition> fields, long? actorId = null, CancellationToken ct = default)
    {
        var defaultSchema = GetDefaultSchema(formCode);

        // Validation: cannot be hidden AND required
        foreach (var input in fields)
        {
            var def = defaultSchema.GetField(input.Key);
            if (def == null || def.IsReadOnly) continue;

            var effectiveVisible = def.LockVisible || input.IsVisible;
            var effectiveRequired = def.LockRequired || input.IsRequired;

            if (!effectiveVisible && effectiveRequired)
            {
                var label = !string.IsNullOrWhiteSpace(input.CustomLabel) ? input.CustomLabel : def.DefaultLabel;
                throw new EmployeeRuleException($"Field '{label}' cannot be hidden and mandatory at the same time. Either make it visible or mark it optional.");
            }
        }

        var sanitized = new List<FormFieldDefinition>();
        foreach (var input in fields)
        {
            var def = defaultSchema.GetField(input.Key);
            if (def == null || def.IsReadOnly) continue;

            sanitized.Add(new FormFieldDefinition
            {
                Key = def.Key,
                DefaultLabel = def.DefaultLabel,
                CustomLabel = input.CustomLabel?.Trim() ?? "",
                IsVisible = def.LockVisible || input.IsVisible,
                IsRequired = def.LockRequired || input.IsRequired,
                HelpText = input.HelpText?.Trim(),
                LockVisible = def.LockVisible,
                LockRequired = def.LockRequired,
                Section = def.Section,
                LockReason = def.LockReason,
                IsReadOnly = false
            });
        }

        var settingKey = SettingPrefix + formCode.ToLowerInvariant();
        var setting = await db.SystemSettings
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.SettingKey == settingKey, ct);

        var currentConfig = await GetFormConfigAsync(companyId, formCode, ct);
        var currentVersion = currentConfig.Version;
        var diffList = new List<AuditChange>();

        foreach (var newField in sanitized)
        {
            var currentField = currentConfig.GetField(newField.Key) ?? defaultSchema.GetField(newField.Key)!;

            var oldLabel = currentField.CustomLabel ?? "";
            var newLabel = newField.CustomLabel ?? "";
            if (!string.Equals(oldLabel, newLabel, StringComparison.Ordinal))
            {
                diffList.Add(new AuditChange
                {
                    Field = $"{newField.Key}.CustomLabel",
                    OldValue = string.IsNullOrWhiteSpace(oldLabel) ? "(default)" : oldLabel,
                    NewValue = string.IsNullOrWhiteSpace(newLabel) ? "(default)" : newLabel
                });
            }

            if (currentField.IsVisible != newField.IsVisible)
            {
                diffList.Add(new AuditChange
                {
                    Field = $"{newField.Key}.IsVisible",
                    OldValue = currentField.IsVisible ? "Visible" : "Hidden",
                    NewValue = newField.IsVisible ? "Visible" : "Hidden"
                });
            }

            if (currentField.IsRequired != newField.IsRequired)
            {
                diffList.Add(new AuditChange
                {
                    Field = $"{newField.Key}.IsRequired",
                    OldValue = currentField.IsRequired ? "Mandatory" : "Optional",
                    NewValue = newField.IsRequired ? "Mandatory" : "Optional"
                });
            }

            var oldHelp = currentField.HelpText ?? "";
            var newHelp = newField.HelpText ?? "";
            if (!string.Equals(oldHelp, newHelp, StringComparison.Ordinal))
            {
                diffList.Add(new AuditChange
                {
                    Field = $"{newField.Key}.HelpText",
                    OldValue = string.IsNullOrWhiteSpace(oldHelp) ? "(none)" : oldHelp,
                    NewValue = string.IsNullOrWhiteSpace(newHelp) ? "(none)" : newHelp
                });
            }
        }

        // If nothing changed and setting was active, do nothing
        if (diffList.Count == 0 && setting != null && setting.IsActive && setting.DeletedAt == null)
        {
            return;
        }

        var newVersion = (setting == null) ? 1 : currentVersion + 1;
        var storedConfig = new StoredFormConfig
        {
            Version = newVersion,
            Fields = sanitized
        };
        var json = JsonSerializer.Serialize(storedConfig);
        var now = DateTimeOffset.UtcNow;

        if (setting == null)
        {
            setting = new SystemSetting
            {
                CompanyId = companyId,
                SettingKey = settingKey,
                ValueJson = json,
                Description = $"Form field customization for recruitment form: {formCode}",
                IsActive = true,
                CreatedAt = now,
                CreatedBy = actorId
            };
            db.SystemSettings.Add(setting);
        }
        else
        {
            setting.ValueJson = json;
            setting.IsActive = true;
            setting.DeletedAt = null;
            setting.UpdatedAt = now;
            setting.UpdatedBy = actorId;
        }

        await db.SaveChangesAsync(ct);
        cache.Remove($"recruitment_form_{companyId}_{formCode}");

        if (auditWriter != null && diffList.Count > 0)
        {
            var prior = db.ChangeTracker.Entries<AuditLog>().Select(e => e.Entity).ToHashSet();
            auditWriter.Record(
                "RecruitmentFormConfig",
                AuditAction.Update,
                setting.Id,
                $"Updated recruitment form configuration for '{formCode}' (version {newVersion})",
                new
                {
                    companyId,
                    formCode,
                    version = newVersion,
                    changes = diffList
                });
            foreach (var log in db.ChangeTracker.Entries<AuditLog>().Where(e => e.State == EntityState.Added && !prior.Contains(e.Entity)))
            {
                log.Entity.CompanyId = companyId;
                if (actorId.HasValue) log.Entity.UserId = actorId;
            }
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task ResetFormConfigAsync(long companyId, string formCode, long? actorId = null, CancellationToken ct = default)
    {
        var settingKey = SettingPrefix + formCode.ToLowerInvariant();
        var setting = await db.SystemSettings
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.SettingKey == settingKey, ct);

        if (setting == null || !setting.IsActive || setting.DeletedAt != null)
            return;

        var currentConfig = await GetFormConfigAsync(companyId, formCode, ct);
        var defaultSchema = GetDefaultSchema(formCode);
        var diffList = new List<AuditChange>();

        foreach (var defField in defaultSchema.Fields)
        {
            var currentField = currentConfig.GetField(defField.Key);
            if (currentField == null) continue;

            if (!string.IsNullOrEmpty(currentField.CustomLabel))
            {
                diffList.Add(new AuditChange
                {
                    Field = $"{defField.Key}.CustomLabel",
                    OldValue = currentField.CustomLabel,
                    NewValue = "(default)"
                });
            }

            if (currentField.IsVisible != defField.IsVisible)
            {
                diffList.Add(new AuditChange
                {
                    Field = $"{defField.Key}.IsVisible",
                    OldValue = currentField.IsVisible ? "Visible" : "Hidden",
                    NewValue = defField.IsVisible ? "Visible" : "Hidden"
                });
            }

            if (currentField.IsRequired != defField.IsRequired)
            {
                diffList.Add(new AuditChange
                {
                    Field = $"{defField.Key}.IsRequired",
                    OldValue = currentField.IsRequired ? "Mandatory" : "Optional",
                    NewValue = defField.IsRequired ? "Mandatory" : "Optional"
                });
            }

            if (!string.IsNullOrEmpty(currentField.HelpText))
            {
                diffList.Add(new AuditChange
                {
                    Field = $"{defField.Key}.HelpText",
                    OldValue = currentField.HelpText,
                    NewValue = "(none)"
                });
            }
        }

        if (diffList.Count == 0)
        {
            return;
        }

        var newVersion = currentConfig.Version + 1;
        var now = DateTimeOffset.UtcNow;
        setting.IsActive = false;
        setting.DeletedAt = now;
        setting.UpdatedAt = now;
        setting.UpdatedBy = actorId;
        setting.ValueJson = JsonSerializer.Serialize(new StoredFormConfig
        {
            Version = newVersion,
            Fields = []
        });

        await db.SaveChangesAsync(ct);
        cache.Remove($"recruitment_form_{companyId}_{formCode}");

        if (auditWriter != null)
        {
            var prior = db.ChangeTracker.Entries<AuditLog>().Select(e => e.Entity).ToHashSet();
            auditWriter.Record(
                "RecruitmentFormConfig",
                AuditAction.Update,
                setting.Id,
                $"Reset recruitment form configuration to defaults for '{formCode}' (version {newVersion})",
                new
                {
                    companyId,
                    formCode,
                    version = newVersion,
                    changes = diffList
                });
            foreach (var log in db.ChangeTracker.Entries<AuditLog>().Where(e => e.State == EntityState.Added && !prior.Contains(e.Entity)))
            {
                log.Entity.CompanyId = companyId;
                if (actorId.HasValue) log.Entity.UserId = actorId;
            }
            await db.SaveChangesAsync(ct);
        }
    }

    public static FormConfigSchema GetDefaultSchema(string formCode) => formCode.ToLowerInvariant() switch
    {
        "apply" => new FormConfigSchema
        {
            FormCode = "apply",
            Title = "Candidate Application Link",
            Description = "Configure fields shown to candidates when applying online via the public vacancy application link (/Recruitment/Apply). Part 2 candidate profile sections use the standardized core format.",
            Fields =
            [
                new() { Key = "FullName", DefaultLabel = "Full name", Section = "Part 1: Personal Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required candidate identification" },
                new() { Key = "PersonalEmail", DefaultLabel = "Personal email", Section = "Part 1: Personal Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required candidate contact" },
                new() { Key = "MobileNo", DefaultLabel = "Mobile number", Section = "Part 1: Personal Details", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required candidate contact" },
                new() { Key = "SourceId", DefaultLabel = "How did you hear about this role?", Section = "Part 1: Application Source", IsVisible = true, IsRequired = false },
                new() { Key = "ExpectedSalary", DefaultLabel = "Expected monthly salary (RM)", Section = "Part 1: Role & Compensation Preferences", IsVisible = true, IsRequired = false },
                new() { Key = "NoticePeriodDays", DefaultLabel = "Notice period (days)", Section = "Part 1: Role & Compensation Preferences", IsVisible = true, IsRequired = false },
                new() { Key = "CoverNote", DefaultLabel = "Cover note", Section = "Part 1: Cover Letter & Supporting Info", IsVisible = true, IsRequired = false },
                new() { Key = "DataConsent", DefaultLabel = "I consent to this company using my information for recruitment. Identity, statutory and bank details are not collected at this stage.", Section = "Part 1: Initial Privacy Consent", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required PDPA consent" },

                // Part 2: Comprehensive Candidate Profile (Standard fixed format)
                new() { Key = "Address", DefaultLabel = "Current residential address", Section = "Part 2: Contact & Residential Address", IsVisible = true, IsRequired = false, LockVisible = true, LockReason = "Part 2 standardized profile", IsReadOnly = true },
                new() { Key = "AddressCity", DefaultLabel = "City", Section = "Part 2: Contact & Residential Address", IsVisible = true, IsRequired = false, LockVisible = true, LockReason = "Part 2 standardized profile", IsReadOnly = true },
                new() { Key = "AddressState", DefaultLabel = "State", Section = "Part 2: Contact & Residential Address", IsVisible = true, IsRequired = false, LockVisible = true, LockReason = "Part 2 standardized profile", IsReadOnly = true },
                new() { Key = "AddressPostcode", DefaultLabel = "Postcode", Section = "Part 2: Contact & Residential Address", IsVisible = true, IsRequired = false, LockVisible = true, LockReason = "Part 2 standardized profile", IsReadOnly = true },
                new() { Key = "AddressCountry", DefaultLabel = "Country", Section = "Part 2: Contact & Residential Address", IsVisible = true, IsRequired = false, LockVisible = true, LockReason = "Part 2 standardized profile", IsReadOnly = true },
                new() { Key = "Education", DefaultLabel = "Education history (institution, qualification, field of study, CGPA, years)", Section = "Part 2: Education Background", IsVisible = true, IsRequired = false, LockVisible = true, LockReason = "Part 2 standardized profile", IsReadOnly = true },
                new() { Key = "Employment", DefaultLabel = "Previous employment history (company, position, dates, salary, reason for leaving)", Section = "Part 2: Previous Employment", IsVisible = true, IsRequired = false, LockVisible = true, LockReason = "Part 2 standardized profile", IsReadOnly = true },
                new() { Key = "References", DefaultLabel = "Professional references (referee name, relationship, contact details)", Section = "Part 2: Professional References", IsVisible = true, IsRequired = false, LockVisible = true, LockReason = "Part 2 standardized profile", IsReadOnly = true },
                new() { Key = "Documents", DefaultLabel = "Resume / CV upload (PDF, DOC, DOCX up to 5MB)", Section = "Part 2: CV & Supporting Documents", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required candidate CV", IsReadOnly = true },
                new() { Key = "CandidateDeclaration", DefaultLabel = "Application declaration & recruitment accuracy confirmation", Section = "Part 2: Candidate Declaration", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required candidate confirmation", IsReadOnly = true }
            ]
        },
        "fillup" => new FormConfigSchema
        {
            FormCode = "fillup",
            Title = "Employee Fill-Up Form",
            Description = "Configure fields, personal particulars, and pre-interview evaluation criteria in the candidate fill-up form (/Recruitment/Candidate?purpose=FILLUP).",
            Fields =
            [
                // Pre-Interview Evaluation Questions (Scale 1 to 10) - Unlocked so HR can configure or omit for non-technical vacancies
                new() { Key = "EvaluationProgramming", DefaultLabel = "Interest towards Programming (Scale 1 to 10)", Section = "Interview Evaluation Criteria", IsVisible = true, IsRequired = false, LockVisible = false, LockRequired = false },
                new() { Key = "EvaluationDatabaseProgramming", DefaultLabel = "Interest towards Database Programming (Scale 1 to 10)", Section = "Interview Evaluation Criteria", IsVisible = true, IsRequired = false, LockVisible = false, LockRequired = false },
                new() { Key = "EvaluationMobileAppProgramming", DefaultLabel = "Interest towards Mobile App Programming (Scale 1 to 10)", Section = "Interview Evaluation Criteria", IsVisible = true, IsRequired = false, LockVisible = false, LockRequired = false },
                new() { Key = "EvaluationCrystalReportDesign", DefaultLabel = "Interest towards Crystal Report Design (Scale 1 to 10)", Section = "Interview Evaluation Criteria", IsVisible = true, IsRequired = false, LockVisible = false, LockRequired = false },
                new() { Key = "EvaluationOvertimeTolerance", DefaultLabel = "Tolerance level towards Overtime (Scale 1 to 10)", Section = "Interview Evaluation Criteria", IsVisible = true, IsRequired = false, LockVisible = false, LockRequired = false },

                // Vacancy Discovery
                new() { Key = "VacancySource", DefaultLabel = "How did you come to know of this vacancy?", Section = "Vacancy Discovery", IsVisible = true, IsRequired = false },
                new() { Key = "VacancySourceOther", DefaultLabel = "Vacancy source details (if Others)", Section = "Vacancy Discovery", IsVisible = true, IsRequired = false },

                // Section 1: Personal Data
                new() { Key = "FullName", DefaultLabel = "Full Name (as per NRIC / Passport)", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required candidate identification" },
                new() { Key = "PreferredName", DefaultLabel = "Preferred Name / Alias", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "PersonalEmail", DefaultLabel = "Personal Email Address", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required candidate contact" },
                new() { Key = "MobileNo", DefaultLabel = "Mobile Phone Number", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required candidate contact" },
                new() { Key = "HomePhone", DefaultLabel = "Home Contact Number", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "IdentityNumber", DefaultLabel = "Identity Card No. (New) / Passport No.", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required statutory identification" },
                new() { Key = "OldIdentityCardNo", DefaultLabel = "Identity Card No. (Old, if applicable)", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "DateOfBirth", DefaultLabel = "Date of Birth", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required statutory age verification" },
                new() { Key = "PlaceOfBirth", DefaultLabel = "Place of Birth", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "Age", DefaultLabel = "Age", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "GenderId", DefaultLabel = "Gender", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "NationalityId", DefaultLabel = "Nationality", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "RaceId", DefaultLabel = "Race", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "ReligionId", DefaultLabel = "Religion", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "MaritalStatusId", DefaultLabel = "Marital Status", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "Address", DefaultLabel = "Residential Address", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required correspondence address" },
                new() { Key = "AddressPostcode", DefaultLabel = "Residential Postcode", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "AddressCity", DefaultLabel = "Residential City", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "AddressState", DefaultLabel = "Residential State", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "AddressCountry", DefaultLabel = "Residential Country", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "PermanentAddress", DefaultLabel = "Correspondence / Permanent Address", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },
                new() { Key = "CorrespondencePostcode", DefaultLabel = "Correspondence Postcode", Section = "Section 1: Personal Data", IsVisible = true, IsRequired = false },

                // Bank Account & Statutory Details
                new() { Key = "BankId", DefaultLabel = "Bank (for Salary Disbursement)", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required for payroll disbursement" },
                new() { Key = "BankAccountNumber", DefaultLabel = "Bank Account Number", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required for payroll disbursement" },
                new() { Key = "BankAccountHolderName", DefaultLabel = "Bank Account Holder Name", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required for payroll disbursement" },
                new() { Key = "EpfNo", DefaultLabel = "EPF No. (KWSP)", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = false },
                new() { Key = "SocsoNo", DefaultLabel = "SOCSO No. (PERKESO)", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = false },
                new() { Key = "IncomeTaxNo", DefaultLabel = "Income Tax No. (LHDN)", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = false },
                new() { Key = "EisNo", DefaultLabel = "EIS No. (SIP)", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = false },

                // Section 2: Family Data
                new() { Key = "FamilyParticulars", DefaultLabel = "Family particulars (Parents, Spouse, Siblings & Children)", Section = "Section 2: Family Data", IsVisible = true, IsRequired = false },

                // Section 3: Education & Qualifications
                new() { Key = "EducationHistory", DefaultLabel = "Academic education history", Section = "Section 3: Education & Qualifications", IsVisible = true, IsRequired = false },
                new() { Key = "ProfessionalMemberships", DefaultLabel = "Professional memberships & associations", Section = "Section 3: Education & Qualifications", IsVisible = true, IsRequired = false },

                // Section 4: Employment Record
                new() { Key = "CurrentEmployment", DefaultLabel = "Present employment salary & benefits breakdown", Section = "Section 4: Employment Record", IsVisible = true, IsRequired = false },
                new() { Key = "EmploymentHistory", DefaultLabel = "Previous employment record", Section = "Section 4: Employment Record", IsVisible = true, IsRequired = false },

                // Section 5: Health & Physical Disability
                new() { Key = "HealthHospitalization", DefaultLabel = "Hospitalization & major surgery record", Section = "Section 5: Health Details", IsVisible = true, IsRequired = false },
                new() { Key = "HealthIllness", DefaultLabel = "Serious illness history (TB, Asthma, Diabetes, etc.)", Section = "Section 5: Health Details", IsVisible = true, IsRequired = false },
                new() { Key = "HealthDisability", DefaultLabel = "Physical disability or impairment", Section = "Section 5: Health Details", IsVisible = true, IsRequired = false },

                // Section 6: Language Proficiency
                new() { Key = "LanguageProficiency", DefaultLabel = "Language proficiency matrix (Spoken & Written)", Section = "Section 6: Language Proficiency", IsVisible = true, IsRequired = false },

                // Section 7: Other Information
                new() { Key = "RelativesInCompany", DefaultLabel = "Relatives / friends working in this company", Section = "Section 7: Other Information", IsVisible = true, IsRequired = false },
                new() { Key = "ConvictionsAndDismissals", DefaultLabel = "Past convictions, bankruptcy or dismissals", Section = "Section 7: Other Information", IsVisible = true, IsRequired = false },
                new() { Key = "OtherDirectorships", DefaultLabel = "Other directorships, shareholdings or business interests", Section = "Section 7: Other Information", IsVisible = true, IsRequired = false },

                // Section 8: Referees
                new() { Key = "Referees", DefaultLabel = "Two (2) non-relative referees", Section = "Section 8: Referees", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required employment reference check" },

                // Emergency Contacts
                new() { Key = "EmergencyContacts", DefaultLabel = "Emergency contacts (at least one primary contact)", Section = "Emergency Contacts", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required employee safety records" },

                // Section 9: Availability & Expected Salary
                new() { Key = "NoticePeriodDays", DefaultLabel = "Resignation notice period (days)", Section = "Section 9: Availability & Expected Salary", IsVisible = true, IsRequired = false },
                new() { Key = "AvailabilityDate", DefaultLabel = "Earliest available start date", Section = "Section 9: Availability & Expected Salary", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required for recruitment scheduling" },
                new() { Key = "ExpectedSalary", DefaultLabel = "Expected minimum basic salary (RM/month)", Section = "Section 9: Availability & Expected Salary", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required compensation expectations" },

                // Section 10: Applicant's Declaration
                new() { Key = "InformationDeclaration", DefaultLabel = "Declaration of accuracy and truth of particulars", Section = "Section 10: Applicant Declaration", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required accuracy confirmation" },
                new() { Key = "DataConsent", DefaultLabel = "Consent to personal data processing under PDPA", Section = "Section 10: Applicant Declaration", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required PDPA consent" }
            ]
        },
        "prehire" => new FormConfigSchema
        {
            FormCode = "prehire",
            Title = "Pre-Employment Details",
            Description = "Configure statutory, demographic and banking fields requested from offered candidates before day one (/Recruitment/Candidate?purpose=PREHIRE).",
            Fields =
            [
                new() { Key = "FullName", DefaultLabel = "Full Name", Section = "Personal Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required candidate identification" },
                new() { Key = "MobileNo", DefaultLabel = "Mobile Number", Section = "Personal Details", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required contact number" },
                new() { Key = "Address", DefaultLabel = "Current Residential Address", Section = "Address Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required residential address" },
                new() { Key = "AddressCity", DefaultLabel = "City", Section = "Address Details", IsVisible = true, IsRequired = false },
                new() { Key = "AddressState", DefaultLabel = "State", Section = "Address Details", IsVisible = true, IsRequired = false },
                new() { Key = "AddressPostcode", DefaultLabel = "Postcode", Section = "Address Details", IsVisible = true, IsRequired = false },
                new() { Key = "AddressCountry", DefaultLabel = "Country", Section = "Address Details", IsVisible = true, IsRequired = false },
                new() { Key = "IdentityNumber", DefaultLabel = "NRIC / Passport Number", Section = "Identity & Statutory Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required statutory identification" },
                new() { Key = "DateOfBirth", DefaultLabel = "Date of Birth", Section = "Identity & Statutory Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required statutory age verification" },
                new() { Key = "TaxResidencyId", DefaultLabel = "Tax Residency Status", Section = "Identity & Statutory Details", IsVisible = true, IsRequired = false },
                new() { Key = "GenderId", DefaultLabel = "Gender", Section = "Demographics", IsVisible = true, IsRequired = false },
                new() { Key = "RaceId", DefaultLabel = "Race", Section = "Demographics", IsVisible = true, IsRequired = false },
                new() { Key = "ReligionId", DefaultLabel = "Religion", Section = "Demographics", IsVisible = true, IsRequired = false },
                new() { Key = "NationalityId", DefaultLabel = "Nationality", Section = "Demographics", IsVisible = true, IsRequired = false },
                new() { Key = "MaritalStatusId", DefaultLabel = "Marital Status", Section = "Demographics", IsVisible = true, IsRequired = false },
                new() { Key = "PassportExpiryDate", DefaultLabel = "Passport Expiry Date", Section = "Work Pass & Travel Documents", IsVisible = true, IsRequired = false },
                new() { Key = "WorkPassType", DefaultLabel = "Work Pass Type", Section = "Work Pass & Travel Documents", IsVisible = true, IsRequired = false },
                new() { Key = "WorkPassExpiryDate", DefaultLabel = "Work Pass Expiry Date", Section = "Work Pass & Travel Documents", IsVisible = true, IsRequired = false },
                new() { Key = "BankId", DefaultLabel = "Bank (for Salary Disbursement)", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required for payroll disbursement" },
                new() { Key = "BankAccountNumber", DefaultLabel = "Bank Account Number", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required for payroll disbursement" },
                new() { Key = "BankAccountHolderName", DefaultLabel = "Bank Account Holder Name", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required for payroll disbursement" },
                new() { Key = "EpfNo", DefaultLabel = "EPF No. (KWSP)", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = false },
                new() { Key = "SocsoNo", DefaultLabel = "SOCSO No. (PERKESO)", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = false },
                new() { Key = "IncomeTaxNo", DefaultLabel = "Income Tax No. (LHDN)", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = false },
                new() { Key = "EisNo", DefaultLabel = "EIS No. (SIP)", Section = "Bank & Statutory Details", IsVisible = true, IsRequired = false },
                new() { Key = "EmergencyContacts", DefaultLabel = "Emergency Contacts", Section = "Emergency Contacts", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required emergency contact details" },
                new() { Key = "DataConsent", DefaultLabel = "Consent to Personal Data Processing", Section = "Declaration & Consent", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required PDPA consent" }
            ]
        },
        "offer" => new FormConfigSchema
        {
            FormCode = "offer",
            Title = "Employment Offer Letter",
            Description = "Configure labels and response terms presented to candidates reviewing their job offer (/Recruitment/Candidate?purpose=OFFER).",
            Fields =
            [
                new() { Key = "Position", DefaultLabel = "Position", Section = "Offer Terms", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Core employment offer detail" },
                new() { Key = "EmploymentType", DefaultLabel = "Employment type", Section = "Offer Terms", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Core employment offer detail" },
                new() { Key = "Salary", DefaultLabel = "Monthly basic salary", Section = "Remuneration", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Core employment compensation detail" },
                new() { Key = "StartDate", DefaultLabel = "Proposed start", Section = "Key Dates", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required employment start date" },
                new() { Key = "OfferExpiry", DefaultLabel = "Respond by", Section = "Key Dates", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required offer response deadline" },
                new() { Key = "DeclineReason", DefaultLabel = "Reason (required if declining)", Section = "Candidate Response", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required explanation when declining offer" },
                new() { Key = "DataConsent", DefaultLabel = "I have reviewed this offer and confirm my response.", Section = "Candidate Response", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required offer confirmation" }
            ]
        },
        _ => throw new ArgumentOutOfRangeException(nameof(formCode), $"Unknown form code: {formCode}")
    };
}
