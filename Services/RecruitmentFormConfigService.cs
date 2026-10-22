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

    public static readonly IReadOnlyList<string> FormCodes = ["apply", "fillup", "offer", "prehire"];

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
            Description = "Configure fields and questionnaire prompts in the pre-interview candidate fill-up form (/Recruitment/Candidate?purpose=FILLUP).",
            Fields =
            [
                new() { Key = "Motivation", DefaultLabel = "Why are you interested in this role and company?", Section = "Role Interest & Background", IsVisible = true, IsRequired = true },
                new() { Key = "RelevantExperience", DefaultLabel = "Which experience best prepares you for this position, and why?", Section = "Role Interest & Background", IsVisible = true, IsRequired = true },
                new() { Key = "Achievement", DefaultLabel = "Describe an achievement and your personal contribution.", Section = "Competencies & Experience", IsVisible = true, IsRequired = true },
                new() { Key = "ProblemSolving", DefaultLabel = "Describe a difficult problem and how you approached it.", Section = "Competencies & Experience", IsVisible = true, IsRequired = true },
                new() { Key = "Teamwork", DefaultLabel = "Give an example of working with others to achieve a result.", Section = "Competencies & Experience", IsVisible = true, IsRequired = true },
                new() { Key = "SkillsAndTools", DefaultLabel = "Which role-relevant tools or skills have you used, and how did you apply them?", Section = "Skills & Development", IsVisible = true, IsRequired = true },
                new() { Key = "DevelopmentGoals", DefaultLabel = "Which skills would you like to improve?", Section = "Skills & Development", IsVisible = true, IsRequired = false },
                new() { Key = "WorkRequirements", DefaultLabel = "Any questions or considerations about the location, schedule, on-site or travel requirements listed for this vacancy?", Section = "Interview & Logistics", IsVisible = true, IsRequired = false },
                new() { Key = "InterviewAvailability", DefaultLabel = "Preferred interview dates and times (include your time zone)", Section = "Interview & Logistics", IsVisible = true, IsRequired = false },
                new() { Key = "InterviewArrangements", DefaultLabel = "Any arrangements needed to participate in the interview?", Section = "Interview & Logistics", IsVisible = true, IsRequired = false },
                new() { Key = "PortfolioUrl", DefaultLabel = "Portfolio or relevant work sample link", Section = "Portfolio & Supporting Info", IsVisible = true, IsRequired = false },
                new() { Key = "CandidateQuestions", DefaultLabel = "What would you like to ask the interview panel?", Section = "Portfolio & Supporting Info", IsVisible = true, IsRequired = false },
                new() { Key = "InformationDeclaration", DefaultLabel = "I confirm that these questionnaire answers are complete and accurate.", Section = "Declaration & Confirmation", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required confirmation of accuracy" }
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
        "prehire" => new FormConfigSchema
        {
            FormCode = "prehire",
            Title = "Pre-Employment Details",
            Description = "Configure statutory, bank and personal fields collected prior to employee conversion (/Recruitment/Candidate?purpose=PREHIRE).",
            Fields =
            [
                new() { Key = "IdentityNumber", DefaultLabel = "NRIC / passport number", Section = "Identity & Demographics", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required for employee conversion" },
                new() { Key = "DateOfBirth", DefaultLabel = "Date of birth", Section = "Identity & Demographics", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required for employee conversion" },
                new() { Key = "PassportExpiryDate", DefaultLabel = "Passport expiry", Section = "Identity & Demographics", IsVisible = true, IsRequired = false },
                new() { Key = "WorkPassType", DefaultLabel = "Work pass type", Section = "Work Authorisation", IsVisible = true, IsRequired = false },
                new() { Key = "WorkPassExpiryDate", DefaultLabel = "Work pass expiry", Section = "Work Authorisation", IsVisible = true, IsRequired = false },
                new() { Key = "EpfNo", DefaultLabel = "EPF number", Section = "Statutory Numbers", IsVisible = true, IsRequired = false },
                new() { Key = "SocsoNo", DefaultLabel = "SOCSO number", Section = "Statutory Numbers", IsVisible = true, IsRequired = false },
                new() { Key = "EisNo", DefaultLabel = "EIS number", Section = "Statutory Numbers", IsVisible = true, IsRequired = false },
                new() { Key = "IncomeTaxNo", DefaultLabel = "Income tax number", Section = "Statutory Numbers", IsVisible = true, IsRequired = false },
                new() { Key = "GenderId", DefaultLabel = "Gender", Section = "Personal Profile", IsVisible = true, IsRequired = false },
                new() { Key = "RaceId", DefaultLabel = "Race", Section = "Personal Profile", IsVisible = true, IsRequired = false },
                new() { Key = "ReligionId", DefaultLabel = "Religion", Section = "Personal Profile", IsVisible = true, IsRequired = false },
                new() { Key = "NationalityId", DefaultLabel = "Nationality", Section = "Personal Profile", IsVisible = true, IsRequired = false },
                new() { Key = "MaritalStatusId", DefaultLabel = "Marital status", Section = "Personal Profile", IsVisible = true, IsRequired = false },
                new() { Key = "TaxResidencyId", DefaultLabel = "Tax residency", Section = "Personal Profile", IsVisible = true, IsRequired = false },
                new() { Key = "BankId", DefaultLabel = "Bank", Section = "Bank Account for Payroll", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required for payroll disbursement" },
                new() { Key = "BankAccountNumber", DefaultLabel = "Bank account number", Section = "Bank Account for Payroll", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required for payroll disbursement" },
                new() { Key = "BankAccountHolderName", DefaultLabel = "Account holder name", Section = "Bank Account for Payroll", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required for payroll disbursement" },
                new() { Key = "EmergencyContacts", DefaultLabel = "Emergency contacts", Section = "Emergency Contacts", IsVisible = true, IsRequired = true, LockVisible = true, LockReason = "Required for employee safety records" },
                new() { Key = "DataConsent", DefaultLabel = "I confirm that these pre-employment details are accurate and authorise HRMS to set up my employee record.", Section = "Declaration & Authorization", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true, LockReason = "Required for HRMS onboarding setup" }
            ]
        },
        _ => throw new ArgumentOutOfRangeException(nameof(formCode), $"Unknown form code: {formCode}")
    };
}
