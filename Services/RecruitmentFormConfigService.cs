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

    public string DisplayLabel => !string.IsNullOrWhiteSpace(CustomLabel) ? CustomLabel : DefaultLabel;
}

public sealed class FormConfigSchema
{
    public string FormCode { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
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

public sealed class RecruitmentFormConfigService(HrmsDbContext db, IMemoryCache cache) : IRecruitmentFormConfigService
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
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.SettingKey == settingKey && s.IsActive && s.DeletedAt == null, ct);

        if (setting != null && !string.IsNullOrWhiteSpace(setting.ValueJson))
        {
            try
            {
                var savedOverrides = JsonSerializer.Deserialize<List<FormFieldDefinition>>(setting.ValueJson);
                if (savedOverrides != null)
                {
                    foreach (var saved in savedOverrides)
                    {
                        var def = defaults.GetField(saved.Key);
                        if (def != null)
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
        var sanitized = new List<FormFieldDefinition>();
        foreach (var input in fields)
        {
            var def = defaultSchema.GetField(input.Key);
            if (def == null) continue;

            sanitized.Add(new FormFieldDefinition
            {
                Key = def.Key,
                DefaultLabel = def.DefaultLabel,
                CustomLabel = input.CustomLabel?.Trim() ?? "",
                IsVisible = def.LockVisible || input.IsVisible,
                IsRequired = def.LockRequired || input.IsRequired,
                HelpText = input.HelpText?.Trim()
            });
        }

        var json = JsonSerializer.Serialize(sanitized);
        var settingKey = SettingPrefix + formCode.ToLowerInvariant();
        var setting = await db.SystemSettings
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.SettingKey == settingKey && s.DeletedAt == null, ct);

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
            setting.UpdatedAt = now;
            setting.UpdatedBy = actorId;
        }

        await db.SaveChangesAsync(ct);
        cache.Remove($"recruitment_form_{companyId}_{formCode}");
    }

    public async Task ResetFormConfigAsync(long companyId, string formCode, long? actorId = null, CancellationToken ct = default)
    {
        var settingKey = SettingPrefix + formCode.ToLowerInvariant();
        var setting = await db.SystemSettings
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.SettingKey == settingKey && s.DeletedAt == null, ct);

        if (setting != null)
        {
            setting.IsActive = false;
            setting.DeletedAt = DateTimeOffset.UtcNow;
            setting.UpdatedBy = actorId;
            await db.SaveChangesAsync(ct);
        }

        cache.Remove($"recruitment_form_{companyId}_{formCode}");
    }

    public static FormConfigSchema GetDefaultSchema(string formCode) => formCode.ToLowerInvariant() switch
    {
        "apply" => new FormConfigSchema
        {
            FormCode = "apply",
            Title = "Candidate Application Link",
            Description = "Configure fields shown to candidates when applying online via the public vacancy application link (/Recruitment/Apply).",
            Fields =
            [
                new() { Key = "FullName", DefaultLabel = "Full name", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true },
                new() { Key = "PersonalEmail", DefaultLabel = "Personal email", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true },
                new() { Key = "MobileNo", DefaultLabel = "Mobile number", IsVisible = true, IsRequired = true, LockVisible = true },
                new() { Key = "SourceId", DefaultLabel = "How did you hear about this role?", IsVisible = true, IsRequired = false },
                new() { Key = "ExpectedSalary", DefaultLabel = "Expected monthly salary (RM)", IsVisible = true, IsRequired = false },
                new() { Key = "NoticePeriodDays", DefaultLabel = "Notice period (days)", IsVisible = true, IsRequired = false },
                new() { Key = "CoverNote", DefaultLabel = "Cover note", IsVisible = true, IsRequired = false },
                new() { Key = "DataConsent", DefaultLabel = "I consent to this company using my information for recruitment. Identity, statutory and bank details are not collected at this stage.", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true }
            ]
        },
        "fillup" => new FormConfigSchema
        {
            FormCode = "fillup",
            Title = "Employee Fill-Up Form",
            Description = "Configure fields and questionnaire prompts in the pre-interview candidate fill-up form (/Recruitment/Candidate?purpose=FILLUP).",
            Fields =
            [
                new() { Key = "Motivation", DefaultLabel = "Why are you interested in this role and company?", IsVisible = true, IsRequired = true },
                new() { Key = "RelevantExperience", DefaultLabel = "Which experience best prepares you for this position, and why?", IsVisible = true, IsRequired = true },
                new() { Key = "Achievement", DefaultLabel = "Describe an achievement and your personal contribution.", IsVisible = true, IsRequired = true },
                new() { Key = "ProblemSolving", DefaultLabel = "Describe a difficult problem and how you approached it.", IsVisible = true, IsRequired = true },
                new() { Key = "Teamwork", DefaultLabel = "Give an example of working with others to achieve a result.", IsVisible = true, IsRequired = true },
                new() { Key = "SkillsAndTools", DefaultLabel = "Which role-relevant tools or skills have you used, and how did you apply them?", IsVisible = true, IsRequired = true },
                new() { Key = "DevelopmentGoals", DefaultLabel = "Which skills would you like to improve?", IsVisible = true, IsRequired = false },
                new() { Key = "WorkRequirements", DefaultLabel = "Any questions or considerations about the location, schedule, on-site or travel requirements listed for this vacancy?", IsVisible = true, IsRequired = false },
                new() { Key = "InterviewAvailability", DefaultLabel = "Preferred interview dates and times (include your time zone)", IsVisible = true, IsRequired = false },
                new() { Key = "InterviewArrangements", DefaultLabel = "Any arrangements needed to participate in the interview?", IsVisible = true, IsRequired = false },
                new() { Key = "PortfolioUrl", DefaultLabel = "Portfolio or relevant work sample link", IsVisible = true, IsRequired = false },
                new() { Key = "CandidateQuestions", DefaultLabel = "What would you like to ask the interview panel?", IsVisible = true, IsRequired = false },
                new() { Key = "InformationDeclaration", DefaultLabel = "I confirm that these questionnaire answers are complete and accurate.", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true }
            ]
        },
        "offer" => new FormConfigSchema
        {
            FormCode = "offer",
            Title = "Employment Offer Letter",
            Description = "Configure labels and response terms presented to candidates reviewing their job offer (/Recruitment/Candidate?purpose=OFFER).",
            Fields =
            [
                new() { Key = "Position", DefaultLabel = "Position", IsVisible = true, IsRequired = true, LockVisible = true },
                new() { Key = "EmploymentType", DefaultLabel = "Employment type", IsVisible = true, IsRequired = true, LockVisible = true },
                new() { Key = "Salary", DefaultLabel = "Monthly basic salary", IsVisible = true, IsRequired = true, LockVisible = true },
                new() { Key = "StartDate", DefaultLabel = "Proposed start", IsVisible = true, IsRequired = true, LockVisible = true },
                new() { Key = "OfferExpiry", DefaultLabel = "Respond by", IsVisible = true, IsRequired = true, LockVisible = true },
                new() { Key = "DeclineReason", DefaultLabel = "Reason (required if declining)", IsVisible = true, IsRequired = true, LockVisible = true },
                new() { Key = "DataConsent", DefaultLabel = "I have reviewed this offer and confirm my response.", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true }
            ]
        },
        "prehire" => new FormConfigSchema
        {
            FormCode = "prehire",
            Title = "Pre-Employment Details",
            Description = "Configure statutory, bank and personal fields collected prior to employee conversion (/Recruitment/Candidate?purpose=PREHIRE).",
            Fields =
            [
                new() { Key = "IdentityNumber", DefaultLabel = "NRIC / passport number", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true },
                new() { Key = "DateOfBirth", DefaultLabel = "Date of birth", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true },
                new() { Key = "PassportExpiryDate", DefaultLabel = "Passport expiry", IsVisible = true, IsRequired = false },
                new() { Key = "WorkPassType", DefaultLabel = "Work pass type", IsVisible = true, IsRequired = false },
                new() { Key = "WorkPassExpiryDate", DefaultLabel = "Work pass expiry", IsVisible = true, IsRequired = false },
                new() { Key = "EpfNo", DefaultLabel = "EPF number", IsVisible = true, IsRequired = false },
                new() { Key = "SocsoNo", DefaultLabel = "SOCSO number", IsVisible = true, IsRequired = false },
                new() { Key = "EisNo", DefaultLabel = "EIS number", IsVisible = true, IsRequired = false },
                new() { Key = "IncomeTaxNo", DefaultLabel = "Income tax number", IsVisible = true, IsRequired = false },
                new() { Key = "GenderId", DefaultLabel = "Gender", IsVisible = true, IsRequired = false },
                new() { Key = "RaceId", DefaultLabel = "Race", IsVisible = true, IsRequired = false },
                new() { Key = "ReligionId", DefaultLabel = "Religion", IsVisible = true, IsRequired = false },
                new() { Key = "NationalityId", DefaultLabel = "Nationality", IsVisible = true, IsRequired = false },
                new() { Key = "MaritalStatusId", DefaultLabel = "Marital status", IsVisible = true, IsRequired = false },
                new() { Key = "TaxResidencyId", DefaultLabel = "Tax residency", IsVisible = true, IsRequired = false },
                new() { Key = "BankId", DefaultLabel = "Bank", IsVisible = true, IsRequired = true, LockVisible = true },
                new() { Key = "BankAccountNumber", DefaultLabel = "Bank account number", IsVisible = true, IsRequired = true, LockVisible = true },
                new() { Key = "BankAccountHolderName", DefaultLabel = "Account holder name", IsVisible = true, IsRequired = true, LockVisible = true },
                new() { Key = "EmergencyContacts", DefaultLabel = "Emergency contacts", IsVisible = true, IsRequired = true, LockVisible = true },
                new() { Key = "DataConsent", DefaultLabel = "I confirm that these pre-employment details are accurate and authorise HRMS to set up my employee record and onboarding.", IsVisible = true, IsRequired = true, LockVisible = true, LockRequired = true }
            ]
        },
        _ => throw new ArgumentOutOfRangeException(nameof(formCode), $"Unknown form code: {formCode}")
    };
}
