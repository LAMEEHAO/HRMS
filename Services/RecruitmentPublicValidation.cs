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
            "BankId" => "Bank", "BankName" => "Bank", "BankAccountNumber" => "Bank account number", "BankAccountHolderName" => "Account holder name",
            "IdentityNumber" => "NRIC / passport number", "DateOfBirth" => "Date of birth",
            _ => Regex.Replace(field.EndsWith("Id") ? field[..^2] : field, @"(?<=[a-z])([A-Z])", " $1")
        };
        if (!row.Success) return label;
        var section = row.Groups[1].Value switch { "References" => "Reference", "EmergencyContacts" => "Emergency contact", "Dependants" => "Family / dependant", var name => name };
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
        for (var n = 0; n < input.Dependants.Count; n++) if (string.IsNullOrWhiteSpace(input.Dependants[n].FullName)) Ignore("Dependants", n);
        for (var n = 0; n < input.FamilyMembers.Count; n++) if (string.IsNullOrWhiteSpace(input.FamilyMembers[n].Name)) Ignore("FamilyMembers", n);
        for (var n = 0; n < input.ProfessionalMemberships.Count; n++) if (string.IsNullOrWhiteSpace(input.ProfessionalMemberships[n].Institution)) Ignore("ProfessionalMemberships", n);
        for (var n = 0; n < input.OtherInfo.Relatives.Count; n++) if (string.IsNullOrWhiteSpace(input.OtherInfo.Relatives[n].Name)) Ignore("OtherInfo.Relatives", n);
        for (var n = 0; n < input.OtherInfo.Directorships.Count; n++) if (string.IsNullOrWhiteSpace(input.OtherInfo.Directorships[n].CompanyName)) Ignore("OtherInfo.Directorships", n);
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
        => ValidateSubmission(input, fillUp, null, state);

    public static void ValidateSubmission(RecruitmentInput input, bool fillUp, FormConfigSchema? formConfig, ModelStateDictionary state)
    {
        if (fillUp)
        {
            ValidateFillUpSubmission(input, formConfig, state);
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

    public static void ValidateFillUpSubmission(RecruitmentInput input, ModelStateDictionary state)
        => ValidateFillUpSubmission(input, null, state);

    public static void ValidateFillUpSubmission(RecruitmentInput input, FormConfigSchema? formConfig, ModelStateDictionary state)
    {
        // 1. Technical & Overtime Evaluation Ratings (1 to 10)
        // If formConfig is provided, only enforce required if the question is configured as visible and required.
        // If not required but a rating was supplied, validate range 1 to 10.
        if (formConfig == null || (formConfig.IsVisible("EvaluationProgramming", true) && formConfig.IsRequired("EvaluationProgramming")))
            Require(state, "Input.TechnicalRatings.Programming", input.TechnicalRatings.Programming is >= 1 and <= 10, "Select a rating from 1 to 10 for interest towards programming.");
        else if (input.TechnicalRatings.Programming.HasValue && input.TechnicalRatings.Programming.Value > 0)
            Require(state, "Input.TechnicalRatings.Programming", input.TechnicalRatings.Programming is >= 1 and <= 10, "Select a rating from 1 to 10 for interest towards programming.");

        if (formConfig == null || (formConfig.IsVisible("EvaluationDatabaseProgramming", true) && formConfig.IsRequired("EvaluationDatabaseProgramming")))
            Require(state, "Input.TechnicalRatings.DatabaseProgramming", input.TechnicalRatings.DatabaseProgramming is >= 1 and <= 10, "Select a rating from 1 to 10 for interest towards database programming.");
        else if (input.TechnicalRatings.DatabaseProgramming.HasValue && input.TechnicalRatings.DatabaseProgramming.Value > 0)
            Require(state, "Input.TechnicalRatings.DatabaseProgramming", input.TechnicalRatings.DatabaseProgramming is >= 1 and <= 10, "Select a rating from 1 to 10 for interest towards database programming.");

        if (formConfig == null || (formConfig.IsVisible("EvaluationMobileAppProgramming", true) && formConfig.IsRequired("EvaluationMobileAppProgramming")))
            Require(state, "Input.TechnicalRatings.MobileAppProgramming", input.TechnicalRatings.MobileAppProgramming is >= 1 and <= 10, "Select a rating from 1 to 10 for interest towards mobile application programming.");
        else if (input.TechnicalRatings.MobileAppProgramming.HasValue && input.TechnicalRatings.MobileAppProgramming.Value > 0)
            Require(state, "Input.TechnicalRatings.MobileAppProgramming", input.TechnicalRatings.MobileAppProgramming is >= 1 and <= 10, "Select a rating from 1 to 10 for interest towards mobile application programming.");

        if (formConfig == null || (formConfig.IsVisible("EvaluationCrystalReportDesign", true) && formConfig.IsRequired("EvaluationCrystalReportDesign")))
            Require(state, "Input.TechnicalRatings.CrystalReportDesign", input.TechnicalRatings.CrystalReportDesign is >= 1 and <= 10, "Select a rating from 1 to 10 for interest towards Crystal Report Design.");
        else if (input.TechnicalRatings.CrystalReportDesign.HasValue && input.TechnicalRatings.CrystalReportDesign.Value > 0)
            Require(state, "Input.TechnicalRatings.CrystalReportDesign", input.TechnicalRatings.CrystalReportDesign is >= 1 and <= 10, "Select a rating from 1 to 10 for interest towards Crystal Report Design.");

        if (formConfig == null || (formConfig.IsVisible("EvaluationOvertimeTolerance", true) && formConfig.IsRequired("EvaluationOvertimeTolerance")))
            Require(state, "Input.TechnicalRatings.OvertimeTolerance", input.TechnicalRatings.OvertimeTolerance is >= 1 and <= 10, "Select a rating from 1 to 10 for tolerance level towards overtime.");
        else if (input.TechnicalRatings.OvertimeTolerance.HasValue && input.TechnicalRatings.OvertimeTolerance.Value > 0)
            Require(state, "Input.TechnicalRatings.OvertimeTolerance", input.TechnicalRatings.OvertimeTolerance is >= 1 and <= 10, "Select a rating from 1 to 10 for tolerance level towards overtime.");

        // 2. Personal Data
        Require(state, "Input.FullName", !string.IsNullOrWhiteSpace(input.FullName), "Full name as per NRIC is required.");
        Require(state, "Input.PersonalEmail", !string.IsNullOrWhiteSpace(input.PersonalEmail) && new EmailAddressAttribute().IsValid(input.PersonalEmail), "A valid personal email address is required.");
        Require(state, "Input.MobileNo", ValidPhone(input.MobileNo), "A valid mobile phone number is required.");
        Require(state, "Input.Address", !string.IsNullOrWhiteSpace(input.Address), "Residential address is required.");
        Require(state, "Input.IdentityNumber", !string.IsNullOrWhiteSpace(input.IdentityNumber) && Regex.IsMatch(input.IdentityNumber.Trim(), "^[A-Za-z0-9-]{5,30}$"), "Identity card (New) / passport number (5–30 characters) is required.");
        Require(state, "Input.DateOfBirth", input.DateOfBirth.HasValue && input.DateOfBirth.Value < DateOnly.FromDateTime(DateTime.UtcNow) && input.DateOfBirth.Value >= new DateOnly(1900, 1, 1), "A valid date of birth is required.");

        // Additional customizable personal fields
        if (formConfig != null)
        {
            if (formConfig.IsVisible("GenderId", true) && formConfig.IsRequired("GenderId"))
                Require(state, "Input.GenderId", input.GenderId.HasValue && input.GenderId > 0, "Select your gender.");
            if (formConfig.IsVisible("NationalityId", true) && formConfig.IsRequired("NationalityId"))
                Require(state, "Input.NationalityId", input.NationalityId.HasValue && input.NationalityId > 0, "Select your nationality.");
            if (formConfig.IsVisible("RaceId", true) && formConfig.IsRequired("RaceId"))
                Require(state, "Input.RaceId", input.RaceId.HasValue && input.RaceId > 0, "Select your race.");
            if (formConfig.IsVisible("ReligionId", true) && formConfig.IsRequired("ReligionId"))
                Require(state, "Input.ReligionId", input.ReligionId.HasValue && input.ReligionId > 0, "Select your religion.");
            if (formConfig.IsVisible("MaritalStatusId", true) && formConfig.IsRequired("MaritalStatusId"))
                Require(state, "Input.MaritalStatusId", input.MaritalStatusId.HasValue && input.MaritalStatusId > 0, "Select your marital status.");
        }

        // 3. Bank Account Details (required for onboarding & conversion)
        var hasBank = !string.IsNullOrWhiteSpace(input.BankName) || (input.BankId.HasValue && input.BankId.Value > 0);
        Require(state, "Input.BankId", hasBank, "Enter your bank for salary disbursement.");
        var rawBank = input.BankAccountNumber?.Trim() ?? "";
        var bankDigits = string.Concat(rawBank.Where(char.IsDigit));
        var validBankChars = string.IsNullOrWhiteSpace(rawBank) || Regex.IsMatch(rawBank, @"^[\d\s-]+$");
        Require(state, "Input.BankAccountNumber", !string.IsNullOrWhiteSpace(rawBank) && validBankChars && bankDigits.Length is >= 4 and <= 40, "Enter a valid bank account number (4–40 digits, numbers and hyphens only).");

        // 4. Emergency Contacts (at least one contact)
        var validEmergency = input.EmergencyContacts.Any(x => !string.IsNullOrWhiteSpace(x.ContactName) && ValidPhone(x.ContactNo));
        Require(state, "Input.EmergencyContacts", validEmergency, "Add at least one emergency contact with a name and valid phone number.");

        for (var n = 0; n < input.EmergencyContacts.Count; n++)
        {
            var ec = input.EmergencyContacts[n];
            if (string.IsNullOrWhiteSpace(ec.ContactName) && string.IsNullOrWhiteSpace(ec.ContactNo) && !ec.RelationshipId.HasValue) continue;
            Require(state, $"Input.EmergencyContacts[{n}].ContactName", !string.IsNullOrWhiteSpace(ec.ContactName), "Emergency contact name is required.");
            Require(state, $"Input.EmergencyContacts[{n}].ContactNo", ValidPhone(ec.ContactNo), "Valid emergency contact phone number is required.");
        }

        // 5. Declaration & Consent
        Require(state, "Input.InformationDeclaration", input.InformationDeclaration, "Confirm that all particulars given in this application form are true and correct.");
        Require(state, "Input.DataConsent", input.DataConsent, "Confirm your consent to the Company processing your personal data for employment purposes.");

        // 6. Background items if provided
        for (var n = 0; n < input.Education.Count; n++)
        {
            var row = input.Education[n]; if (string.IsNullOrWhiteSpace(row.Institution)) continue;
            Require(state, $"Input.Education[{n}].StartYear", row.StartYear is null or >= 1900, "Start year must be 1900 or later.");
            Require(state, $"Input.Education[{n}].EndYear", !(row.EndYear < row.StartYear) && !(row.EndYear > DateTime.UtcNow.Year + 10), "End year must not precede start year.");
        }
        for (var n = 0; n < input.Employment.Count; n++)
        {
            var row = input.Employment[n]; if (string.IsNullOrWhiteSpace(row.CompanyName)) continue;
            Require(state, $"Input.Employment[{n}].EndDate", !(row.EndDate < row.StartDate), "End date cannot precede start date.");
        }
    }

    public static void ValidatePreHireSubmission(RecruitmentInput input, FormConfigSchema? formConfig, ModelStateDictionary state)
    {
        Require(state, "Input.FullName", !string.IsNullOrWhiteSpace(input.FullName), "Enter your full name.");
        Require(state, "Input.MobileNo", ValidPhone(input.MobileNo), "Enter a valid mobile number.");
        Require(state, "Input.Address", !string.IsNullOrWhiteSpace(input.Address), "Enter your current residential address.");
        var combinedAddress = string.Join(", ", new[] { input.Address, input.AddressCity, input.AddressPostcode, input.AddressState, input.AddressCountry }.Where(x => !string.IsNullOrWhiteSpace(x)));
        Require(state, "Input.Address", combinedAddress.Length <= 500, "The complete address must be 500 characters or fewer.");

        Require(state, "Input.IdentityNumber", !string.IsNullOrWhiteSpace(input.IdentityNumber) && Regex.IsMatch(input.IdentityNumber.Trim(), "^[A-Za-z0-9-]{5,30}$"),
            "Use 5–30 letters, numbers or hyphens for your identity number.");
        Require(state, "Input.DateOfBirth", input.DateOfBirth.HasValue && input.DateOfBirth.Value < DateOnly.FromDateTime(DateTime.UtcNow) && input.DateOfBirth.Value >= new DateOnly(1900, 1, 1),
            "Enter a valid date of birth in the past.");

        // Enforce any customizable fields marked Required in FormConfig ("prehire")
        if (formConfig != null)
        {
            if (formConfig.IsVisible("PassportExpiryDate", true) && formConfig.IsRequired("PassportExpiryDate"))
                Require(state, "Input.PassportExpiryDate", input.PassportExpiryDate.HasValue, "Enter your passport expiry date.");
            if (formConfig.IsVisible("WorkPassType", true) && formConfig.IsRequired("WorkPassType"))
                Require(state, "Input.WorkPassType", !string.IsNullOrWhiteSpace(input.WorkPassType), "Enter your work pass type.");
            if (formConfig.IsVisible("WorkPassExpiryDate", true) && formConfig.IsRequired("WorkPassExpiryDate"))
                Require(state, "Input.WorkPassExpiryDate", input.WorkPassExpiryDate.HasValue, "Enter your work pass expiry date.");
            if (formConfig.IsVisible("EpfNo", true) && formConfig.IsRequired("EpfNo"))
                Require(state, "Input.EpfNo", !string.IsNullOrWhiteSpace(input.EpfNo), "Enter your EPF number.");
            if (formConfig.IsVisible("SocsoNo", true) && formConfig.IsRequired("SocsoNo"))
                Require(state, "Input.SocsoNo", !string.IsNullOrWhiteSpace(input.SocsoNo), "Enter your SOCSO number.");
            if (formConfig.IsVisible("EisNo", true) && formConfig.IsRequired("EisNo"))
                Require(state, "Input.EisNo", !string.IsNullOrWhiteSpace(input.EisNo), "Enter your EIS number.");
            if (formConfig.IsVisible("IncomeTaxNo", true) && formConfig.IsRequired("IncomeTaxNo"))
                Require(state, "Input.IncomeTaxNo", !string.IsNullOrWhiteSpace(input.IncomeTaxNo), "Enter your income tax number.");
            if (formConfig.IsVisible("GenderId", true) && formConfig.IsRequired("GenderId"))
                Require(state, "Input.GenderId", input.GenderId.HasValue && input.GenderId > 0, "Choose your gender.");
            if (formConfig.IsVisible("RaceId", true) && formConfig.IsRequired("RaceId"))
                Require(state, "Input.RaceId", input.RaceId.HasValue && input.RaceId > 0, "Choose your race.");
            if (formConfig.IsVisible("ReligionId", true) && formConfig.IsRequired("ReligionId"))
                Require(state, "Input.ReligionId", input.ReligionId.HasValue && input.ReligionId > 0, "Choose your religion.");
            if (formConfig.IsVisible("NationalityId", true) && formConfig.IsRequired("NationalityId"))
                Require(state, "Input.NationalityId", input.NationalityId.HasValue && input.NationalityId > 0, "Choose your nationality.");
            if (formConfig.IsVisible("MaritalStatusId", true) && formConfig.IsRequired("MaritalStatusId"))
                Require(state, "Input.MaritalStatusId", input.MaritalStatusId.HasValue && input.MaritalStatusId > 0, "Choose your marital status.");
            if (formConfig.IsVisible("TaxResidencyId", true) && formConfig.IsRequired("TaxResidencyId"))
                Require(state, "Input.TaxResidencyId", input.TaxResidencyId.HasValue && input.TaxResidencyId > 0, "Choose your tax residency.");
        }

        // Validate format of optional/required statutory numbers to match EmployeeCreationService.StatutoryPattern ("^[A-Za-z0-9 /-]{1,50}$")
        foreach (var (prop, val, label) in new[]
        {
            ("Input.EpfNo", input.EpfNo, "EPF number"),
            ("Input.SocsoNo", input.SocsoNo, "SOCSO number"),
            ("Input.EisNo", input.EisNo, "EIS number"),
            ("Input.IncomeTaxNo", input.IncomeTaxNo, "Income tax number")
        })
        {
            if (!string.IsNullOrWhiteSpace(val))
                Require(state, prop, Regex.IsMatch(val.Trim(), "^[A-Za-z0-9 /-]{1,50}$"), $"{label} may contain only letters, digits, spaces, slashes and hyphens.");
        }

        // Bank details are mandatory on PREHIRE so employee conversion always succeeds
        var hasPrehireBank = !string.IsNullOrWhiteSpace(input.BankName) || (input.BankId.HasValue && input.BankId.Value > 0);
        Require(state, "Input.BankId", hasPrehireBank, "Enter your bank for salary disbursement.");
        var acct = input.BankAccountNumber?.Trim() ?? "";
        var digits = string.Concat(acct.Where(char.IsDigit));
        Require(state, "Input.BankAccountNumber", !string.IsNullOrWhiteSpace(acct) && Regex.IsMatch(acct, "^[0-9 -]+$") && digits.Length is >= 4 and <= 40,
            "Enter a valid bank account number (4–40 digits, spaces or hyphens).");
        Require(state, "Input.BankAccountHolderName", !string.IsNullOrWhiteSpace(input.BankAccountHolderName), "Enter the bank account holder name.");

        // At least one complete emergency contact is mandatory
        var populatedContacts = input.EmergencyContacts
            .Select((row, idx) => (row, idx))
            .Where(x => HasEmergencyDetails(x.row))
            .ToList();
        if (populatedContacts.Count == 0)
        {
            Require(state, "Input.EmergencyContacts", false, "Add at least one emergency contact with a name, relationship, and valid phone number.");
        }
        else
        {
            foreach (var (row, idx) in populatedContacts)
            {
                Require(state, $"Input.EmergencyContacts[{idx}].ContactName", !string.IsNullOrWhiteSpace(row.ContactName), "Enter the emergency contact's name.");
                Require(state, $"Input.EmergencyContacts[{idx}].RelationshipId", row.RelationshipId.HasValue && row.RelationshipId.Value > 0, "Choose the emergency contact's relationship.");
                Require(state, $"Input.EmergencyContacts[{idx}].ContactNo", ValidPhone(row.ContactNo) && row.ContactNo!.Count(char.IsDigit) >= 6, "Enter a valid phone number for this emergency contact.");
                if (!string.IsNullOrWhiteSpace(row.Email))
                    Require(state, $"Input.EmergencyContacts[{idx}].Email", new EmailAddressAttribute().IsValid(row.Email.Trim()), "Enter a valid email address.");
            }
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        for (var idx = 0; idx < input.Dependants.Count; idx++)
        {
            var dep = input.Dependants[idx];
            if (string.IsNullOrWhiteSpace(dep.FullName)) continue;
            Require(state, $"Input.Dependants[{idx}].RelationshipId", dep.RelationshipId.HasValue && dep.RelationshipId.Value > 0, "Choose the dependant's relationship.");
            Require(state, $"Input.Dependants[{idx}].DateOfBirth", dep.DateOfBirth.HasValue && dep.DateOfBirth.Value <= today && dep.DateOfBirth.Value >= new DateOnly(1900, 1, 1), "Enter a valid date of birth for this dependant.");
            if (!string.IsNullOrWhiteSpace(dep.IcOrPassport))
                Require(state, $"Input.Dependants[{idx}].IcOrPassport", Regex.IsMatch(dep.IcOrPassport.Trim(), "^[A-Za-z0-9-]{5,30}$"), "Use 5–30 letters, digits or hyphens for IC/passport.");
        }

        Require(state, "Input.DataConsent", input.DataConsent, "Confirm the pre-employment declaration and consent.");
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
            "Confirm the recruitment privacy notice to continue." or "Confirm you have reviewed the offer and choose your response." => "Input.DataConsent",
            "Enter a reason for declining the offer." => "Input.Reason",
            "Select your bank for salary disbursement." or "Enter your bank for salary disbursement." => "Input.BankId",
            "Enter a bank account number." or "Enter a valid bank account number (4–40 digits, spaces or hyphens)." => "Input.BankAccountNumber",
            "Enter the bank account holder name." => "Input.BankAccountHolderName",
            "Add at least one emergency contact with a name, relationship, and valid phone number." => "Input.EmergencyContacts",
            "Use 5–30 letters, numbers or hyphens for your identity number." => "Input.IdentityNumber",
            "Review your date of birth." => "Input.DateOfBirth",
            _ => ""
        };
        state.AddModelError(key, message);
    }
}
