using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HrmsLogin.Services;

/// <summary>Field-addressable feedback for public forms; service rules remain authoritative.</summary>
public static class RecruitmentPublicValidation
{
    public static string LabelFor(string key)
    {
        var row = Regex.Match(key, @"^Input\.(Education|Employment|References|EmergencyContacts)\[(\d+)\]\.(.+)$");
        var field = row.Success ? row.Groups[3].Value : key.Split('.').Last();
        if (key.StartsWith("Input.PreInterview.", StringComparison.Ordinal))
            return typeof(PreInterviewInput).GetProperty(field)?.GetCustomAttributes(typeof(DisplayAttribute), false)
                .OfType<DisplayAttribute>().FirstOrDefault()?.GetName() ?? field;
        var label = field switch
        {
            "Cv" => "CV / document", "DocumentKind" => "Document type", "PersonalEmail" => "Personal email",
            "MobileNo" => "Mobile number", "ExpectedSalary" => "Expected monthly salary", "NoticePeriodDays" => "Notice period",
            "Address" => "Current address", "DataConsent" => "Recruitment privacy consent",
            "InformationDeclaration" => "Information declaration", "EmergencyContacts" => "Emergency contacts",
            "EducationLevelId" => "Education level", "RelationshipId" => "Relationship", "ContactNo" => "Phone number",
            "SourceId" => "Application source", "ConsentObtained" => "Referee consent",
            "BankId" => "Bank", "BankAccountNumber" => "Bank account number", "BankAccountHolderName" => "Account holder name",
            "IdentityNumber" => "NRIC / passport number", "DateOfBirth" => "Date of birth",
            _ => Regex.Replace(field.EndsWith("Id") ? field[..^2] : field, @"(?<=[a-z])([A-Z])", " $1")
        };
        if (!row.Success) return label;
        var section = row.Groups[1].Value switch { "References" => "Reference", "EmergencyContacts" => "Emergency contact", var name => name };
        return $"{section} entry {int.Parse(row.Groups[2].Value) + 1} — {label}";
    }

    public static void IgnoreUnusedRows(RecruitmentInput input, ModelStateDictionary state)
    {
        // These are precisely the rows the existing save rules ignore/remove.
        void Ignore(string collection, int index)
        {
            var prefix = $"Input.{collection}[{index}].";
            foreach (var key in state.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray()) state.Remove(key);
        }
        for (var n = 0; n < input.Education.Count; n++) if (string.IsNullOrWhiteSpace(input.Education[n].Institution)) Ignore("Education", n);
        for (var n = 0; n < input.Employment.Count; n++) if (string.IsNullOrWhiteSpace(input.Employment[n].CompanyName)) Ignore("Employment", n);
        for (var n = 0; n < input.References.Count; n++) if (string.IsNullOrWhiteSpace(input.References[n].RefereeName)) Ignore("References", n);
        for (var n = 0; n < input.EmergencyContacts.Count; n++) if (!HasEmergencyDetails(input.EmergencyContacts[n])) Ignore("EmergencyContacts", n);
    }

    public static void NormalizeBindingErrors(ModelStateDictionary state)
    {
        foreach (var (key, entry) in state)
        {
            if (string.IsNullOrEmpty(key) || entry.Errors.Count == 0) continue;
            for (var n = 0; n < entry.Errors.Count; n++)
            {
                var error = entry.Errors[n];
                if (error.Exception == null && !error.ErrorMessage.StartsWith("The value", StringComparison.Ordinal)
                    && !error.ErrorMessage.StartsWith("The supplied value", StringComparison.Ordinal)) continue;
                var field = key.Split('.').Last();
                var message = field.EndsWith("Id") ? "Choose a valid option."
                    : field.Contains("Date") || field.EndsWith("At") ? "Enter a valid date."
                    : field.Contains("Salary") || field.EndsWith("Year") || field.EndsWith("Days") ? "Enter a valid number."
                    : "Enter a valid value.";
                entry.Errors[n] = new ModelError(message);
            }
        }
    }

    private static void Require(ModelStateDictionary state, string key, bool valid, string message)
    {
        if (!valid && (!state.TryGetValue(key, out var entry) || entry.Errors.Count == 0)) state.AddModelError(key, message);
    }
    private static bool ValidPhone(string? phone) => !string.IsNullOrWhiteSpace(phone) && Regex.IsMatch(phone, @"^[0-9+()\- ]{6,50}$");
    private static bool HasEmergencyDetails(EmergencyContactInput row) => !string.IsNullOrWhiteSpace(row.ContactName)
        || row.RelationshipId.HasValue || !string.IsNullOrWhiteSpace(row.ContactNo) || !string.IsNullOrWhiteSpace(row.Email);

    public static void ValidateStart(PublicApplicationInput input, ModelStateDictionary state, FormConfigSchema? formConfig = null)
    {
        ValidateContact(input.ToRecruitmentInput(), state, formConfig);
    }

    private static void ValidateContact(RecruitmentInput input, ModelStateDictionary state, FormConfigSchema? formConfig = null)
    {
        var nameLabel = formConfig?.Label("FullName", "full name") ?? "full name";
        Require(state, "Input.FullName", !string.IsNullOrWhiteSpace(input.FullName), $"Enter your {nameLabel.ToLowerInvariant()}.");
        var emailLabel = formConfig?.Label("PersonalEmail", "personal email") ?? "personal email";
        Require(state, "Input.PersonalEmail", !string.IsNullOrWhiteSpace(input.PersonalEmail) && new EmailAddressAttribute().IsValid(input.PersonalEmail), $"Enter a valid {emailLabel.ToLowerInvariant()} address.");

        var mobileVisible = formConfig?.IsVisible("MobileNo", true) ?? true;
        var mobileRequired = formConfig?.IsRequired("MobileNo", true) ?? true;
        if (mobileVisible && mobileRequired)
            Require(state, "Input.MobileNo", ValidPhone(input.MobileNo), "Enter a valid mobile number (6–50 digits, spaces, +, -, or parentheses).");
        else if (mobileVisible && !string.IsNullOrWhiteSpace(input.MobileNo))
            Require(state, "Input.MobileNo", ValidPhone(input.MobileNo), "Enter a valid mobile number (6–50 digits, spaces, +, -, or parentheses).");

        if (formConfig?.IsVisible("ExpectedSalary", true) == true && formConfig.IsRequired("ExpectedSalary"))
            Require(state, "Input.ExpectedSalary", input.ExpectedSalary.HasValue && input.ExpectedSalary >= 0, "Enter your expected salary.");
        else
            Require(state, "Input.ExpectedSalary", input.ExpectedSalary is null or >= 0, "Expected salary cannot be negative.");

        if (formConfig?.IsVisible("NoticePeriodDays", true) == true && formConfig.IsRequired("NoticePeriodDays"))
            Require(state, "Input.NoticePeriodDays", input.NoticePeriodDays.HasValue && input.NoticePeriodDays >= 0, "Enter your notice period in days.");
        else
            Require(state, "Input.NoticePeriodDays", input.NoticePeriodDays is null or >= 0, "Notice period cannot be negative.");

        if (formConfig?.IsVisible("SourceId", true) == true && formConfig.IsRequired("SourceId"))
            Require(state, "Input.SourceId", input.SourceId.HasValue && input.SourceId > 0, "Please select how you heard about this role.");

        if (formConfig?.IsVisible("CoverNote", true) == true && formConfig.IsRequired("CoverNote"))
            Require(state, "Input.CoverNote", !string.IsNullOrWhiteSpace(input.CoverNote), "Please enter a cover note.");

        Require(state, "Input.DataConsent", input.DataConsent, "Confirm the recruitment privacy consent.");
    }

    public static void ValidateSubmission(RecruitmentInput input, bool fillUp, ModelStateDictionary state)
    {
        if (fillUp)
        {
            foreach (var (key, message) in PreInterviewQuestionnaire.Errors(input, true)) Require(state, key, false, message);
            return;
        }
        ValidateContact(input, state);
        var address = string.Join(", ", new[] { input.Address, input.AddressCity, input.AddressPostcode, input.AddressState, input.AddressCountry }.Where(x => !string.IsNullOrWhiteSpace(x)));
        Require(state, "Input.Address", address.Length <= 500, "The complete address, including city, postcode, state and country, must be 500 characters or fewer.");
        for (var n = 0; n < input.Education.Count; n++)
        {
            var row = input.Education[n]; if (string.IsNullOrWhiteSpace(row.Institution)) continue;
            Require(state, $"Input.Education[{n}].EducationLevelId", row.EducationLevelId > 0, "Choose an education level for this institution.");
            Require(state, $"Input.Education[{n}].StartYear", row.StartYear is null or >= 1900, "Start year must be 1900 or later.");
            Require(state, $"Input.Education[{n}].EndYear", !(row.EndYear < row.StartYear) && !(row.EndYear > DateTime.UtcNow.Year + 10), "End year must not precede the start year or be more than 10 years in the future.");
        }
        for (var n = 0; n < input.Employment.Count; n++)
        {
            var row = input.Employment[n]; if (string.IsNullOrWhiteSpace(row.CompanyName)) continue;
            Require(state, $"Input.Employment[{n}].Position", !string.IsNullOrWhiteSpace(row.Position), "Enter the position held at this company.");
            Require(state, $"Input.Employment[{n}].EndDate", !(row.EndDate < row.StartDate), "End date cannot be before the start date.");
            Require(state, $"Input.Employment[{n}].LastSalary", row.LastSalary is null or >= 0, "Last salary cannot be negative.");
        }
        for (var n = 0; n < input.References.Count; n++)
            if (!string.IsNullOrWhiteSpace(input.References[n].RefereeName))
                Require(state, $"Input.References[{n}].ConsentObtained", input.References[n].ConsentObtained, "Confirm this referee's consent before sharing their details.");
    }

    public static void AddRuleError(ModelStateDictionary state, string message)
    {
        var key = message switch
        {
            "Upload your CV before submitting." or "Upload a current CV before submitting." or "Choose your CV or supporting document first." => "Cv",
            "Choose a document no larger than 5 MB." or "File type, extension and contents must match. Use PDF, DOC, DOCX, JPG or PNG." => "Cv",
            "Choose whether this file is the current CV or a supporting document." => "DocumentKind",
            "Enter a valid mobile number." => "Input.MobileNo",
            "The application email cannot be changed through this link. Contact HR." => "Input.PersonalEmail",
            "Confirm the recruitment privacy notice to continue." => "Input.DataConsent",
            _ => ""
        };
        state.AddModelError(key, message);
    }
}
