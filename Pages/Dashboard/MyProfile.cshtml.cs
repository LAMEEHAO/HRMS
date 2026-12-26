using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

public sealed record MyProfileTab(string Key, string Label, string Slug, bool Allowed)
{
    public bool CanEdit { get; init; }
    public bool CanCreate { get; init; }
}

[Authorize]
public sealed partial class MyProfileModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    IRoleDashboardResolver dashboardResolver,
    IHrmsAuditWriter audit,
    ISystemParameterService systemParameters,
    IWebHostEnvironment environment,
    ICurrentCompanyContext companyContext,
    ICompanyTimeService companyTime,
    PersonalDataProtector personalDataProtector,
    ISkillEarningService? skillEarningService = null,
    IRecruitmentFileScanner? fileScanner = null,
    IConfiguration? configuration = null) : PageModel
{
    private readonly ISkillEarningService skillEarningService = skillEarningService ?? new SkillEarningService(db, audit);
    public bool CanViewSensitiveCurrent { get; private set; }
    public bool SensitiveRevealed { get; private set; }
    public bool HasProtectedSection => Section is "personal" or "bank" or "statutory" or "dependants";
    public string ProtectedValue(byte[]? ciphertext) => ciphertext is not { Length: > 0 }
        ? HrmsLogin.Services.Localization.Loc.T("Not provided")
        : SensitiveRevealed && CanViewSensitiveCurrent
            ? personalDataProtector.DecryptForAuthorizedView(ciphertext)
            : "•••• " + HrmsLogin.Services.Localization.Loc.T("Protected record on file");

    public async Task<IActionResult> OnPostRevealSensitiveAsync(
        string roleDashboard, string? section, CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, section, cancellationToken);
        if (result is not null) return result;
        if (!CanViewSensitiveCurrent || !HasProtectedSection || Employee is null) return Forbid();
        audit.Record("EmployeeSensitiveView", AuditAction.Update, Employee.Id,
            "Authorized user revealed protected details on their own profile.",
            new { EmployeeId = Employee.Id, CompanyId = Employee.CompanyId, Section, Event = "SensitiveReveal" });
        await db.SaveChangesAsync(cancellationToken);
        SensitiveRevealed = true;
        return Page();
    }
    private const long MaximumDocumentBytes = 10 * 1024 * 1024;
    private static readonly HashSet<string> AllowedDocumentExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".png", ".jpg", ".jpeg" };
    private static readonly (string Key, string Label, string Slug)[] SectionDefinitions =
    [
        ("employment", "Employment Information", "my-employment-information"),
        ("personal", "Personal Information", "my-personal-information"),
        ("contact", "Contact Information", "my-contact-information"),
        ("emergency", "Emergency Contacts", "my-emergency-contacts"),
        ("bank", "Bank Information", "my-bank-information"),
        ("statutory", "Statutory Information", "my-statutory-information"),
        ("dependants", "Dependants", "my-dependants"),
        ("documents", "Documents", "my-documents"),
        ("skills", "Skills & Competencies", "my-skills")
    ];

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public UserAccount? Account { get; private set; }
    public Employee? Employee { get; private set; }
    public EmployeePersonalProfile? PersonalProfile { get; private set; }
    public EmployeeContactDetail? ContactDetail { get; private set; }
    public EmployeeBankAccount? BankAccount { get; private set; }
    public EmployeeStatutoryProfile? StatutoryProfile { get; private set; }
    public IReadOnlyList<EmployeeEmergencyContact> EmergencyContacts { get; private set; } = [];
    public IReadOnlyList<EmployeeDependent> Dependants { get; private set; } = [];
    public IReadOnlyList<EmployeeDocument> Documents { get; private set; } = [];
    public IReadOnlyList<EmployeeLanguage> Languages { get; private set; } = [];
    public IReadOnlyList<EmployeeProfessionalMembership> ProfessionalMemberships { get; private set; } = [];
    public IReadOnlyList<EarnedSkillView> EarnedSkills { get; private set; } = [];
    public EnameCardView? EnameCard { get; private set; }
    public IReadOnlyList<MyProfileTab> Tabs { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> GenderOptions { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> RaceOptions { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> ReligionOptions { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> NationalityOptions { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> MaritalStatusOptions { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> RelationshipOptions { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> BankOptions { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> TaxResidencyOptions { get; private set; } = [];
    public IReadOnlyList<ReferenceValue> DocumentTypeOptions { get; private set; } = [];
    public string Section { get; private set; } = "employment";
    public bool HasEmployee => Employee is not null;
    public bool CanEditCurrent { get; private set; }
    public bool CanEditPhoto { get; private set; }
    public (int Years, int Months) Tenure { get; private set; }
    public EmergencyForm? EmergencyDraft { get; private set; }

    public async Task<IActionResult> OnPostChangeDisplayNameAsync(string roleDashboard, string? section, CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, section, cancellationToken);
        if (result is not null) return result;
        if (!CanEditPhoto || Employee?.IsActive != true) return Forbid();
        // Stale tabs/bookmarks must not silently save or discard a name on the overview.
        ErrorMessage = HrmsLogin.Services.Localization.Loc.T("Profile customization has moved. Review and save your changes in Profile settings.");
        return RedirectToPage("/Dashboard/ProfileSettings", new { roleDashboard, section = Section });
    }
    public bool CanCreateCurrent { get; private set; }
    public bool CanDeleteCurrent { get; private set; }
    public SystemParameterRuntimeValues RuntimeParameters { get; private set; } = SystemParameterRuntimeValues.Defaults;
    public PersonalForm Personal { get; private set; } = new();
    public ContactForm Contact { get; private set; } = new();
    public BankForm Bank { get; private set; } = new();
    public StatutoryForm Statutory { get; private set; } = new();

    [TempData]
    public string? SuccessMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(
        string roleDashboard,
        string? section,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, section, cancellationToken);
        return result ?? Page();
    }

    public async Task<IActionResult> OnGetCardLogoAsync(string roleDashboard, string? section, CancellationToken ct)
    {
        var result = await PrepareAsync(roleDashboard, section, ct);
        if (result is not null) return result;
        if (Employee?.Company is not { } company) return NotFound();

        try
        {
            var logo = await CandidateFormLogo.LoadAsync(db,
                HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(),
                company.Id, EnameCard?.CompanyLogoUrl,
                HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().WebRootPath, ct);
            return logo is null ? NotFound() : File(logo.Bytes, "image/png");
        }
        catch (EmployeeRuleException) { return NotFound(); }
    }

    public async Task<IActionResult> OnPostSavePersonalAsync(
        string roleDashboard,
        PersonalForm personal,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "personal", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (!CanEditCurrent || Employee is null) return Forbid();

        await ValidateReferenceAsync(personal.GenderId, "GENDER", nameof(personal.GenderId), cancellationToken);
        await ValidateReferenceAsync(personal.RaceId, "RACE", nameof(personal.RaceId), cancellationToken);
        await ValidateReferenceAsync(personal.ReligionId, "RELIGION", nameof(personal.ReligionId), cancellationToken);
        await ValidateReferenceAsync(personal.NationalityId, "NATIONALITY", nameof(personal.NationalityId), cancellationToken);
        await ValidateReferenceAsync(personal.MaritalStatusId, "MARITAL_STATUS", nameof(personal.MaritalStatusId), cancellationToken);
        if (personal.DateOfBirth > await companyTime.GetTodayAsync(cancellationToken))
            ModelState.AddModelError(nameof(personal.DateOfBirth), HrmsLogin.Services.Localization.Loc.T("Date of birth cannot be in the future."));

        if (!ModelState.IsValid)
        {
            Personal = personal;
            return Page();
        }

        var userId = CurrentUserId();
        var now = DateTimeOffset.UtcNow;
        var profile = await db.EmployeePersonalProfiles
            .FirstOrDefaultAsync(value => value.EmployeeId == Employee.Id && value.DeletedAt == null, cancellationToken);
        var action = AuditAction.Update;
        if (profile is null)
        {
            profile = new EmployeePersonalProfile
            {
                Id = await NextIdAsync("seq_employee_personal_profiles", cancellationToken),
                EmployeeId = Employee.Id,
                DependentsCount = await db.EmployeeDependents.CountAsync(value => value.EmployeeId == Employee.Id && value.DeletedAt == null, cancellationToken),
                CreatedAt = now,
                CreatedBy = userId
            };
            db.EmployeePersonalProfiles.Add(profile);
            action = AuditAction.Create;
        }

        var normalizedOku = EmployeeFieldValidation.NormalizeUpper(personal.OkuRegistrationNumber);
        personal.OkuRegistrationNumber = normalizedOku;

        var personalChanges = action == AuditAction.Create
            ? new[] { "dateOfBirth", "passportExpiryDate", "gender", "race", "religion", "nationality", "maritalStatus", "disabilityStatus", "okuRegistrationNumber" }
            : ChangedFields(
                ("dateOfBirth", profile.DateOfBirth, personal.DateOfBirth),
                ("passportExpiryDate", profile.PassportExpiryDate, personal.PassportExpiryDate),
                ("gender", profile.GenderId, personal.GenderId),
                ("race", profile.RaceId, personal.RaceId),
                ("religion", profile.ReligionId, personal.ReligionId),
                ("nationality", profile.NationalityId, personal.NationalityId),
                ("maritalStatus", profile.MaritalStatusId, personal.MaritalStatusId),
                ("disabilityStatus", profile.DisabilityStatus, personal.DisabilityStatus),
                ("okuRegistrationNumber", profile.OkuRegistrationNumber, normalizedOku));

        profile.DateOfBirth = personal.DateOfBirth;
        profile.PassportExpiryDate = personal.PassportExpiryDate;
        profile.GenderId = personal.GenderId;
        profile.RaceId = personal.RaceId;
        profile.ReligionId = personal.ReligionId;
        profile.NationalityId = personal.NationalityId;
        profile.MaritalStatusId = personal.MaritalStatusId;
        profile.DisabilityStatus = personal.DisabilityStatus;
        profile.OkuRegistrationNumber = normalizedOku;
        profile.UpdatedAt = now;
        profile.UpdatedBy = userId;
        audit.Record("EmployeePersonalProfile", action, profile.Id, "Employee updated their own personal information.",
            new { employeeId = Employee.Id, companyId = Employee.CompanyId, changedFields = personalChanges });
        await db.SaveChangesAsync(cancellationToken);

        SuccessMessage = HrmsLogin.Services.Localization.Loc.T("Profile updated");
        return RedirectToProfile(roleDashboard, "personal");
    }

    public async Task<IActionResult> OnPostSaveContactAsync(
        string roleDashboard,
        ContactForm contact,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "contact", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (!CanEditCurrent || Employee is null) return Forbid();

        var personalEmail = EmployeeFieldValidation.NormalizeEmail(contact.PersonalEmail);
        var mobileNumber = EmployeeFieldValidation.NormalizePhone(contact.MobileNumber);
        var homePhone = EmployeeFieldValidation.NormalizePhone(contact.HomePhone);
        var currentAddress = EmployeeFieldValidation.NormalizeUpper(contact.CurrentAddress);
        var permanentAddress = EmployeeFieldValidation.NormalizeUpper(contact.PermanentAddress);
        contact.PersonalEmail = personalEmail;
        contact.MobileNumber = mobileNumber;
        contact.HomePhone = homePhone;
        contact.CurrentAddress = currentAddress;
        contact.PermanentAddress = permanentAddress;

        if (personalEmail != null && !EmployeeFieldValidation.IsValidEmail(personalEmail))
            ModelState.AddModelError(nameof(contact.PersonalEmail), HrmsLogin.Services.Localization.Loc.T("Enter a valid personal email."));
        if (mobileNumber != null && !EmployeeFieldValidation.IsValidPhone(mobileNumber))
            ModelState.AddModelError(nameof(contact.MobileNumber), HrmsLogin.Services.Localization.Loc.T("Enter a valid mobile number."));
        if (homePhone != null && !EmployeeFieldValidation.IsValidPhone(homePhone))
            ModelState.AddModelError(nameof(contact.HomePhone), HrmsLogin.Services.Localization.Loc.T("Enter a valid home phone number."));

        if (!ModelState.IsValid)
        {
            Contact = contact;
            return Page();
        }

        var userId = CurrentUserId();
        var now = DateTimeOffset.UtcNow;
        var detail = await db.EmployeeContactDetails
            .FirstOrDefaultAsync(value => value.EmployeeId == Employee.Id && value.DeletedAt == null, cancellationToken);
        var action = AuditAction.Update;
        if (detail is null)
        {
            detail = new EmployeeContactDetail
            {
                Id = await NextIdAsync("seq_employee_contact_details", cancellationToken),
                EmployeeId = Employee.Id,
                CreatedAt = now,
                CreatedBy = userId
            };
            db.EmployeeContactDetails.Add(detail);
            action = AuditAction.Create;
        }

        var contactChanges = action == AuditAction.Create
            ? new[] { "personalEmail", "mobileNumber", "homePhone", "currentAddress", "permanentAddress" }
            : ChangedFields(
                ("personalEmail", detail.PersonalEmail, personalEmail),
                ("mobileNumber", detail.MobileNumber, mobileNumber),
                ("homePhone", detail.HomePhone, homePhone),
                ("currentAddress", detail.CurrentAddress, currentAddress),
                ("permanentAddress", detail.PermanentAddress, permanentAddress));

        detail.PersonalEmail = personalEmail;
        detail.MobileNumber = mobileNumber;
        detail.HomePhone = homePhone;
        detail.CurrentAddress = currentAddress;
        detail.PermanentAddress = permanentAddress;
        detail.UpdatedAt = now;
        detail.UpdatedBy = userId;
        audit.Record("EmployeeContactDetail", action, detail.Id, "Employee updated their own contact information.",
            new { employeeId = Employee.Id, companyId = Employee.CompanyId, changedFields = contactChanges });
        await db.SaveChangesAsync(cancellationToken);

        SuccessMessage = HrmsLogin.Services.Localization.Loc.T("Profile updated");
        return RedirectToProfile(roleDashboard, "contact");
    }

    public async Task<IActionResult> OnPostSaveEmergencyAsync(
        string roleDashboard,
        EmergencyForm emergency,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "emergency", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (Employee is null || (emergency.Id.HasValue ? !CanEditCurrent : !CanCreateCurrent)) return Forbid();

        var contactName = EmployeeFieldValidation.NormalizeUpper(emergency.ContactName);
        var contactNumber = EmployeeFieldValidation.NormalizePhone(emergency.ContactNumber);
        var contactEmail = EmployeeFieldValidation.NormalizeEmail(emergency.Email);
        emergency.ContactName = contactName ?? string.Empty;
        emergency.ContactNumber = contactNumber;
        emergency.Email = contactEmail;

        await ValidateReferenceAsync(emergency.RelationshipId, "RELATIONSHIP", nameof(emergency.RelationshipId), cancellationToken);
        if (contactName == null
            && ModelState[nameof(emergency.ContactName)]?.Errors.Count is not > 0
            && ModelState[$"Emergency.{nameof(emergency.ContactName)}"]?.Errors.Count is not > 0)
            ModelState.AddModelError(nameof(emergency.ContactName), HrmsLogin.Services.Localization.Loc.T("Enter a name for each emergency contact."));
        else if (contactName != null && !EmployeeFieldValidation.IsValidPersonName(contactName))
            ModelState.AddModelError(nameof(emergency.ContactName), HrmsLogin.Services.Localization.Loc.T("Enter a valid name for each emergency contact."));
        if (contactNumber == null && contactEmail == null)
            ModelState.AddModelError(nameof(emergency.ContactNumber), HrmsLogin.Services.Localization.Loc.T("Enter a contact number or email address."));
        if (contactNumber != null && !EmployeeFieldValidation.IsValidPhone(contactNumber))
            ModelState.AddModelError(nameof(emergency.ContactNumber), HrmsLogin.Services.Localization.Loc.T("Enter a valid emergency contact phone number."));
        if (contactEmail != null && !EmployeeFieldValidation.IsValidEmail(contactEmail))
            ModelState.AddModelError(nameof(emergency.Email), HrmsLogin.Services.Localization.Loc.T("Enter a valid emergency contact email."));
        if (!ModelState.IsValid)
        {
            EmergencyDraft = emergency;
            return Page();
        }

        EmployeeEmergencyContact contact;
        var action = AuditAction.Update;
        if (emergency.Id.HasValue)
        {
            var existing = await db.EmployeeEmergencyContacts.FirstOrDefaultAsync(
                value => value.Id == emergency.Id && value.EmployeeId == Employee.Id,
                cancellationToken);
            if (existing is null) return NotFound();
            contact = existing;
        }
        else
        {
            contact = new EmployeeEmergencyContact
            {
                Id = await NextIdAsync("seq_employee_emergency_contacts", cancellationToken),
                EmployeeId = Employee.Id,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.EmployeeEmergencyContacts.Add(contact);
            action = AuditAction.Create;
        }

        var emergencyChanges = action == AuditAction.Create
            ? new[] { "contactName", "relationship", "contactNumber", "email", "isPrimary" }
            : ChangedFields(
                ("contactName", contact.ContactName, contactName!),
                ("relationship", contact.RelationshipId, emergency.RelationshipId),
                ("contactNumber", contact.ContactNumber, contactNumber),
                ("email", contact.Email, contactEmail),
                ("isPrimary", contact.IsPrimary, emergency.IsPrimary));

        contact.ContactName = contactName!;
        contact.RelationshipId = emergency.RelationshipId;
        contact.ContactNumber = contactNumber;
        contact.Email = contactEmail;
        contact.IsPrimary = emergency.IsPrimary;
        audit.Record("EmployeeEmergencyContact", action, contact.Id, "Employee maintained their own emergency contact.",
            new { employeeId = Employee.Id, companyId = Employee.CompanyId, changedFields = emergencyChanges });
        if (emergency.IsPrimary)
        {
            // Clear the previous primary before saving the new one to satisfy the filtered unique index.
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async attemptToken =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.Serializable, attemptToken);
                await db.EmployeeEmergencyContacts
                    .Where(value => value.EmployeeId == contact.EmployeeId && value.Id != contact.Id && value.IsPrimary)
                    .ExecuteUpdateAsync(update => update.SetProperty(value => value.IsPrimary, false), attemptToken);
                await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, attemptToken);
                await transaction.CommitAsync(attemptToken);
                db.ChangeTracker.AcceptAllChanges();
            }, cancellationToken);
        }
        else
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        SuccessMessage = emergency.Id.HasValue ? HrmsLogin.Services.Localization.Loc.T("Emergency contact updated.") : HrmsLogin.Services.Localization.Loc.T("Emergency contact added.");
        return RedirectToProfile(roleDashboard, "emergency");
    }

    public async Task<IActionResult> OnPostDeleteEmergencyAsync(
        string roleDashboard,
        long id,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "emergency", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (!CanDeleteCurrent || Employee is null) return Forbid();

        var contact = await db.EmployeeEmergencyContacts.FirstOrDefaultAsync(
            value => value.Id == id && value.EmployeeId == Employee.Id,
            cancellationToken);
        if (contact is null) return NotFound();

        db.EmployeeEmergencyContacts.Remove(contact);
        audit.Record("EmployeeEmergencyContact", AuditAction.Delete, contact.Id, "Employee removed their own emergency contact.",
            new { employeeId = Employee.Id, companyId = Employee.CompanyId, wasPrimary = contact.IsPrimary });
        await db.SaveChangesAsync(cancellationToken);
        SuccessMessage = HrmsLogin.Services.Localization.Loc.T("Emergency contact removed.");
        return RedirectToProfile(roleDashboard, "emergency");
    }

    public async Task<IActionResult> OnPostSaveDependantAsync(
        string roleDashboard,
        DependantForm dependant,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "dependants", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (Employee is null || (dependant.Id.HasValue ? !CanEditCurrent : !CanCreateCurrent)) return Forbid();

        await ValidateReferenceAsync(dependant.RelationshipId, "RELATIONSHIP", nameof(dependant.RelationshipId), cancellationToken);
        var fullName = EmployeeFieldValidation.NormalizeUpper(dependant.FullName);
        dependant.FullName = fullName ?? string.Empty;
        if (fullName == null
            && ModelState[nameof(dependant.FullName)]?.Errors.Count is not > 0
            && ModelState[$"Dependant.{nameof(dependant.FullName)}"]?.Errors.Count is not > 0)
            ModelState.AddModelError(nameof(dependant.FullName), HrmsLogin.Services.Localization.Loc.T("Full name is required."));
        else if (fullName != null && !EmployeeFieldValidation.IsValidPersonName(fullName))
            ModelState.AddModelError(nameof(dependant.FullName), HrmsLogin.Services.Localization.Loc.T("Enter a valid dependant full name."));
        if (dependant.DateOfBirth > await companyTime.GetTodayAsync(cancellationToken))
            ModelState.AddModelError(nameof(dependant.DateOfBirth), HrmsLogin.Services.Localization.Loc.T("Date of birth cannot be in the future."));
        if (dependant.IsNominee && !dependant.NominationPercentage.HasValue)
            ModelState.AddModelError(nameof(dependant.NominationPercentage), HrmsLogin.Services.Localization.Loc.T("Enter a nomination percentage for a nominee."));
        if (!ModelState.IsValid) return Page();

        var userId = CurrentUserId();
        var now = DateTimeOffset.UtcNow;
        EmployeeDependent record;
        var action = AuditAction.Update;
        if (dependant.Id.HasValue)
        {
            var existing = await db.EmployeeDependents.FirstOrDefaultAsync(
                value => value.Id == dependant.Id && value.EmployeeId == Employee.Id && value.DeletedAt == null,
                cancellationToken);
            if (existing is null) return NotFound();
            record = existing;
        }
        else
        {
            record = new EmployeeDependent
            {
                Id = await NextIdAsync("seq_employee_dependents", cancellationToken),
                EmployeeId = Employee.Id,
                CreatedAt = now,
                CreatedBy = userId
            };
            db.EmployeeDependents.Add(record);
            action = AuditAction.Create;
        }

        var dependantChanges = action == AuditAction.Create
            ? new[] { "fullName", "relationship", "dateOfBirth", "isNominee", "nominationPercentage" }
            : ChangedFields(
                ("fullName", record.FullName, fullName!),
                ("relationship", record.RelationshipId, dependant.RelationshipId),
                ("dateOfBirth", record.DateOfBirth, dependant.DateOfBirth),
                ("isNominee", record.IsNominee, dependant.IsNominee),
                ("nominationPercentage", record.NominationPercentage, dependant.IsNominee ? dependant.NominationPercentage : null));

        record.FullName = fullName!;
        record.RelationshipId = dependant.RelationshipId;
        record.DateOfBirth = dependant.DateOfBirth;
        record.IsNominee = dependant.IsNominee;
        record.NominationPercentage = dependant.IsNominee ? dependant.NominationPercentage : null;
        record.UpdatedAt = now;
        record.UpdatedBy = userId;
        audit.Record("EmployeeDependent", action, record.Id, "Employee maintained their own dependant record.",
            new { employeeId = Employee.Id, companyId = Employee.CompanyId, changedFields = dependantChanges });
        await SyncDependantsCountAsync(Employee.Id, userId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        SuccessMessage = dependant.Id.HasValue ? HrmsLogin.Services.Localization.Loc.T("Dependant updated.") : HrmsLogin.Services.Localization.Loc.T("Dependant added.");
        return RedirectToProfile(roleDashboard, "dependants");
    }

    public async Task<IActionResult> OnPostDeleteDependantAsync(
        string roleDashboard,
        long id,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "dependants", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (!CanDeleteCurrent || Employee is null) return Forbid();

        var record = await db.EmployeeDependents.FirstOrDefaultAsync(
            value => value.Id == id && value.EmployeeId == Employee.Id && value.DeletedAt == null,
            cancellationToken);
        if (record is null) return NotFound();

        record.DeletedAt = DateTimeOffset.UtcNow;
        record.UpdatedAt = DateTimeOffset.UtcNow;
        record.UpdatedBy = CurrentUserId();
        audit.Record("EmployeeDependent", AuditAction.Delete, record.Id, "Employee removed their own dependant record.",
            new { employeeId = Employee.Id, companyId = Employee.CompanyId, wasNominee = record.IsNominee });
        await SyncDependantsCountAsync(Employee.Id, CurrentUserId(), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        SuccessMessage = HrmsLogin.Services.Localization.Loc.T("Dependant removed.");
        return RedirectToProfile(roleDashboard, "dependants");
    }

    public async Task<IActionResult> OnPostSaveBankAsync(
        string roleDashboard,
        BankForm bank,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "bank", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (!CanEditCurrent || Employee is null) return Forbid();

        EmployeeBankAccount? account;
        if (bank.Id.HasValue)
        {
            account = await db.EmployeeBankAccounts.FirstOrDefaultAsync(
                value => value.Id == bank.Id && value.EmployeeId == Employee.Id && value.DeletedAt == null,
                cancellationToken);
            if (account is null) return NotFound();
        }
        else
        {
            account = await db.EmployeeBankAccounts
                .Where(value => value.EmployeeId == Employee.Id && value.DeletedAt == null)
                .OrderByDescending(value => value.IsPrimary)
                .ThenBy(value => value.Id)
                .FirstOrDefaultAsync(cancellationToken);
        }

        await ValidateReferenceAsync(bank.BankNameId, "BANK", nameof(bank.BankNameId), cancellationToken);
        var trimmedHolder = EmployeeFieldValidation.NormalizeUpper(bank.AccountHolderName);
        if (trimmedHolder is null
            && ModelState[nameof(bank.AccountHolderName)]?.Errors.Count is not > 0
            && ModelState[$"{nameof(Bank)}.{nameof(bank.AccountHolderName)}"]?.Errors.Count is not > 0)
        {
            ModelState.AddModelError(nameof(bank.AccountHolderName), HrmsLogin.Services.Localization.Loc.T("Account holder name is required."));
        }
        else if (trimmedHolder is not null && !EmployeeFieldValidation.IsValidPersonName(trimmedHolder))
        {
            ModelState.AddModelError(nameof(bank.AccountHolderName), HrmsLogin.Services.Localization.Loc.T("Enter a valid bank account holder name."));
        }

        if (bank.ValidFrom.HasValue && bank.ValidUntil.HasValue && bank.ValidUntil < bank.ValidFrom)
            ModelState.AddModelError(nameof(bank.ValidUntil), HrmsLogin.Services.Localization.Loc.T("Valid until must be on or after valid from."));

        var rawAccountNumber = EmployeeFieldValidation.NormalizeUpper(bank.AccountNumber);
        string? digits = null;
        var needsAccountNumber = account is null || account.EncryptedAccountNumber is not { Length: > 0 };
        if (rawAccountNumber is null)
        {
            if (needsAccountNumber)
                ModelState.AddModelError(nameof(bank.AccountNumber), HrmsLogin.Services.Localization.Loc.T("Account number is required."));
        }
        else
        {
            if (!EmployeeFieldValidation.IsValidBankAccount(rawAccountNumber, out var validDigits))
                ModelState.AddModelError(nameof(bank.AccountNumber), HrmsLogin.Services.Localization.Loc.T("Enter a valid bank account number (8 to 20 digits)."));
            else
                digits = validDigits;
        }

        if (!ModelState.IsValid)
        {
            Bank = new BankForm
            {
                Id = bank.Id ?? account?.Id,
                BankNameId = bank.BankNameId,
                AccountHolderName = trimmedHolder ?? string.Empty,
                ValidFrom = bank.ValidFrom,
                ValidUntil = bank.ValidUntil
            };
            return Page();
        }

        var userId = CurrentUserId();
        var now = DateTimeOffset.UtcNow;
        var action = AuditAction.Update;
        var resolvedHolder = trimmedHolder!;
        var bankChangesList = new List<string>();
        if (account is null)
        {
            // UX_employee_bank_primary is unfiltered, so demote any soft-deleted primary row first.
            var stalePrimary = await db.EmployeeBankAccounts
                .Where(value => value.EmployeeId == Employee.Id && value.IsPrimary)
                .ToListAsync(cancellationToken);
            foreach (var stale in stalePrimary)
            {
                stale.IsPrimary = false;
                stale.UpdatedAt = now;
                stale.UpdatedBy = userId;
            }

            account = new EmployeeBankAccount
            {
                Id = await NextIdAsync("seq_employee_bank_accounts", cancellationToken),
                EmployeeId = Employee.Id,
                IsPrimary = true,
                CreatedAt = now,
                CreatedBy = userId
            };
            db.EmployeeBankAccounts.Add(account);
            action = AuditAction.Create;
            if (bank.BankNameId.HasValue) bankChangesList.Add("bank");
            bankChangesList.Add("accountHolderName");
            if (bank.ValidFrom.HasValue) bankChangesList.Add("validFrom");
            if (bank.ValidUntil.HasValue) bankChangesList.Add("validUntil");
        }
        else
        {
            bankChangesList.AddRange(ChangedFields(
                ("bank", account.BankNameId, bank.BankNameId),
                ("accountHolderName", account.AccountHolderName, resolvedHolder),
                ("validFrom", account.ValidFrom, bank.ValidFrom),
                ("validUntil", account.ValidUntil, bank.ValidUntil)));
        }

        account.BankNameId = bank.BankNameId;
        account.AccountHolderName = resolvedHolder;
        account.ValidFrom = bank.ValidFrom;
        account.ValidUntil = bank.ValidUntil;
        if (digits is not null)
        {
            account.EncryptedAccountNumber = personalDataProtector.Encrypt(digits);
            account.AccountNumberLast4 = digits[^4..];
            bankChangesList.Add("accountNumber");
        }

        account.UpdatedAt = now;
        account.UpdatedBy = userId;
        audit.Record(
            "EmployeeBankAccount",
            action,
            account.Id,
            action == AuditAction.Create
                ? "Employee added their own bank account."
                : "Employee updated their own bank account.",
            new
            {
                employeeId = Employee.Id,
                companyId = Employee.CompanyId,
                changedFields = bankChangesList.ToArray(),
                accountNumberChanged = digits is not null
            });
        await db.SaveChangesAsync(cancellationToken);
        SuccessMessage = HrmsLogin.Services.Localization.Loc.T("Bank information saved.");
        return RedirectToProfile(roleDashboard, "bank");
    }

    public async Task<IActionResult> OnPostSaveStatutoryAsync(
        string roleDashboard,
        StatutoryForm statutory,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "statutory", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (!CanEditCurrent || Employee is null) return Forbid();

        await ValidateReferenceAsync(statutory.TaxResidencyId, "TAX_RESIDENCY", nameof(statutory.TaxResidencyId), cancellationToken);

        var today = await companyTime.GetTodayAsync(cancellationToken);
        var epfNumber = EmployeeFieldValidation.NormalizeEpf(statutory.EpfNumber);
        var socsoNumber = EmployeeFieldValidation.NormalizeSocso(statutory.SocsoNumber, today);
        var incomeTaxNumber = EmployeeFieldValidation.NormalizeIncomeTaxTin(statutory.IncomeTaxNumber);

        if (epfNumber is not null && !EmployeeFieldValidation.IsValidEpf(epfNumber))
            ModelState.AddModelError(nameof(statutory.EpfNumber), HrmsLogin.Services.Localization.Loc.T("Enter a valid EPF number (7 to 9 digits)."));
        if (socsoNumber is not null && !EmployeeFieldValidation.IsValidSocso(socsoNumber, today))
            ModelState.AddModelError(nameof(statutory.SocsoNumber), HrmsLogin.Services.Localization.Loc.T("Enter a valid SOCSO number (12-digit NRIC or 8–15 alphanumeric foreign worker number)."));
        if (incomeTaxNumber is not null && !EmployeeFieldValidation.IsValidIncomeTaxTin(incomeTaxNumber))
            ModelState.AddModelError(nameof(statutory.IncomeTaxNumber), HrmsLogin.Services.Localization.Loc.T("Enter a valid LHDN income tax number (e.g. IG12345678900)."));

        var entries = new (string FieldName, string AuditKey, string? Value, Action<EmployeeStatutoryProfile, byte[]> Apply)[]
        {
            (nameof(statutory.EpfNumber), "epfNumber", epfNumber, (p, bytes) => p.EncryptedEpfNumber = bytes),
            (nameof(statutory.SocsoNumber), "socsoNumber", socsoNumber, (p, bytes) => p.EncryptedSocsoNumber = bytes),
            (nameof(statutory.IncomeTaxNumber), "incomeTaxNumber", incomeTaxNumber, (p, bytes) => p.EncryptedIncomeTaxNumber = bytes)
        };

        if (!ModelState.IsValid)
        {
            Statutory = new StatutoryForm { TaxResidencyId = statutory.TaxResidencyId };
            return Page();
        }

        var userId = CurrentUserId();
        var now = DateTimeOffset.UtcNow;
        // UQ_employee_statutory_employee is unfiltered, so match any existing row (including soft-deleted).
        var profile = await db.EmployeeStatutoryProfiles.FirstOrDefaultAsync(
            value => value.EmployeeId == Employee.Id,
            cancellationToken);
        var action = AuditAction.Update;
        var isNewOrRevived = false;
        if (profile is null)
        {
            profile = new EmployeeStatutoryProfile
            {
                Id = await NextIdAsync("seq_employee_statutory_profiles", cancellationToken),
                EmployeeId = Employee.Id,
                CreatedAt = now,
                CreatedBy = userId
            };
            db.EmployeeStatutoryProfiles.Add(profile);
            action = AuditAction.Create;
            isNewOrRevived = true;
        }
        else if (profile.DeletedAt != null)
        {
            profile.DeletedAt = null;
            profile.EncryptedEpfNumber = null;
            profile.EncryptedSocsoNumber = null;
            profile.EncryptedIncomeTaxNumber = null;
            profile.TaxResidencyId = null;
            profile.CreatedAt = now;
            profile.CreatedBy = userId;
            action = AuditAction.Create;
            isNewOrRevived = true;
        }

        var changed = new List<string>();
        foreach (var entry in entries)
        {
            if (entry.Value is null) continue;
            entry.Apply(profile, personalDataProtector.Encrypt(entry.Value)!);
            changed.Add(entry.AuditKey);
        }

        if (isNewOrRevived ? statutory.TaxResidencyId.HasValue : profile.TaxResidencyId != statutory.TaxResidencyId)
            changed.Add("taxResidency");

        profile.TaxResidencyId = statutory.TaxResidencyId;
        profile.UpdatedAt = now;
        profile.UpdatedBy = userId;
        audit.Record(
            "EmployeeStatutoryProfile",
            action,
            profile.Id,
            action == AuditAction.Create
                ? "Employee created their own statutory information."
                : "Employee updated their own statutory information.",
            new
            {
                employeeId = Employee.Id,
                companyId = Employee.CompanyId,
                changedFields = changed.ToArray()
            });
        await db.SaveChangesAsync(cancellationToken);
        SuccessMessage = HrmsLogin.Services.Localization.Loc.T("Statutory information saved.");
        return RedirectToProfile(roleDashboard, "statutory");
    }

    public async Task<IActionResult> OnPostUploadDocumentAsync(
        string roleDashboard,
        DocumentForm document,
        IFormFile? documentFile,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "documents", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (!CanCreateCurrent || Employee is null) return Forbid();

        await ValidateDocumentFormAsync(document, cancellationToken);
        await ValidateDocumentFileAsync(documentFile, cancellationToken);
        if (!ModelState.IsValid) return Page();

        var originalName = Path.GetFileName(documentFile!.FileName.Replace('\\', '/'));
        var extension = Path.GetExtension(originalName).ToLowerInvariant();
        var objectKey = $"employee-documents/{Employee.Id}/{Guid.NewGuid():N}{extension}";
        var physicalPath = ResolveDocumentPath(objectKey);
        var documentId = await NextIdAsync("seq_employee_documents", cancellationToken);
        Directory.CreateDirectory(Path.GetDirectoryName(physicalPath)!);

        string checksum;
        await using (var destination = new FileStream(
            physicalPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            81920,
            FileOptions.Asynchronous))
        {
            using var hasher = SHA256.Create();
            await using var hashingStream = new CryptoStream(destination, hasher, CryptoStreamMode.Write);
            await documentFile.CopyToAsync(hashingStream, cancellationToken);
            await hashingStream.FlushFinalBlockAsync(cancellationToken);
            checksum = Convert.ToHexString(hasher.Hash!);
        }

        if (fileScanner is not null &&
            (!string.IsNullOrWhiteSpace(configuration?["Recruitment:Files:ScannerPath"]) || !environment.IsDevelopment()))
        {
            var isClean = false;
            try
            {
                isClean = await fileScanner.IsCleanAsync(physicalPath, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                try { System.IO.File.Delete(physicalPath); } catch { }
                throw;
            }
            catch
            {
                isClean = false;
            }

            if (!isClean)
            {
                try { System.IO.File.Delete(physicalPath); } catch { }
                ModelState.AddModelError("DocumentFile",
                    HrmsLogin.Services.Localization.Loc.T("The uploaded document did not pass the malware scan or the scanner is unavailable."));
                return Page();
            }
        }

        var userId = CurrentUserId();
        var now = DateTimeOffset.UtcNow;
        var record = new EmployeeDocument
        {
            Id = documentId,
            EmployeeId = Employee.Id,
            DocumentTypeId = document.DocumentTypeId,
            FileObjectKey = objectKey,
            Metadata = JsonSerializer.Serialize(new
            {
                fileName = originalName,
                contentType = DocumentContentType(extension),
                size = documentFile.Length,
                source = "employee-self-service"
            }),
            Checksum = checksum,
            IssueDate = document.IssueDate,
            ExpiryDate = document.ExpiryDate,
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = userId,
            UpdatedBy = userId
        };
        db.EmployeeDocuments.Add(record);
        audit.Record("EmployeeDocument", AuditAction.Create, record.Id, "Employee uploaded a document to their own profile.",
            new { employeeId = Employee.Id, companyId = Employee.CompanyId, after = new { record.DocumentTypeId, record.IssueDate, record.ExpiryDate } });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            System.IO.File.Delete(physicalPath);
            throw;
        }

        SuccessMessage = HrmsLogin.Services.Localization.Loc.T("Document uploaded securely.");
        return RedirectToProfile(roleDashboard, "documents");
    }

    public async Task<IActionResult> OnPostSaveDocumentAsync(
        string roleDashboard,
        DocumentForm document,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "documents", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (!CanEditCurrent || Employee is null || !document.Id.HasValue) return Forbid();

        await ValidateDocumentFormAsync(document, cancellationToken);
        if (!ModelState.IsValid) return Page();

        var record = await db.EmployeeDocuments.FirstOrDefaultAsync(value =>
            value.Id == document.Id && value.EmployeeId == Employee.Id && value.DeletedAt == null,
            cancellationToken);
        if (record is null) return NotFound();

        var before = new { record.DocumentTypeId, record.IssueDate, record.ExpiryDate };
        record.DocumentTypeId = document.DocumentTypeId;
        record.IssueDate = document.IssueDate;
        record.ExpiryDate = document.ExpiryDate;
        record.UpdatedAt = DateTimeOffset.UtcNow;
        record.UpdatedBy = CurrentUserId();
        audit.Record("EmployeeDocument", AuditAction.Update, record.Id, "Employee updated document metadata on their own profile.",
            new { employeeId = Employee.Id, companyId = Employee.CompanyId, before, after = new { record.DocumentTypeId, record.IssueDate, record.ExpiryDate } });
        await db.SaveChangesAsync(cancellationToken);

        SuccessMessage = HrmsLogin.Services.Localization.Loc.T("Document details saved.");
        return RedirectToProfile(roleDashboard, "documents");
    }

    public async Task<IActionResult> OnPostDeleteDocumentAsync(
        string roleDashboard,
        long id,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "documents", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (!CanDeleteCurrent || Employee is null) return Forbid();

        var record = await db.EmployeeDocuments.FirstOrDefaultAsync(value =>
            value.Id == id && value.EmployeeId == Employee.Id && value.DeletedAt == null,
            cancellationToken);
        if (record is null) return NotFound();

        record.DeletedAt = DateTimeOffset.UtcNow;
        record.UpdatedAt = DateTimeOffset.UtcNow;
        record.UpdatedBy = CurrentUserId();
        audit.Record("EmployeeDocument", AuditAction.Delete, record.Id, "Employee removed a document from their own profile.",
            new
            {
                employeeId = Employee.Id, companyId = Employee.CompanyId,
                before = new { Removed = false },
                after = new { Removed = true }
            });
        await db.SaveChangesAsync(cancellationToken);

        SuccessMessage = HrmsLogin.Services.Localization.Loc.T("Document removed from your profile.");
        return RedirectToProfile(roleDashboard, "documents");
    }

    public async Task<IActionResult> OnGetDownloadDocumentAsync(
        string roleDashboard,
        long id,
        CancellationToken cancellationToken)
    {
        var result = await PrepareAsync(roleDashboard, "documents", cancellationToken, loadInputs: false);
        if (result is not null) return result;
        if (Employee is null) return Forbid();

        var record = await db.EmployeeDocuments.AsNoTracking().FirstOrDefaultAsync(value =>
            value.Id == id && value.EmployeeId == Employee.Id && value.DeletedAt == null,
            cancellationToken);
        if (record is null) return NotFound();

        string? physicalPath = null;
        try
        {
            physicalPath = ResolveDocumentPath(record.FileObjectKey);
        }
        catch (InvalidOperationException)
        {
            physicalPath = null;
        }

        var downloadName = DocumentName(record);
        var extension = Path.GetExtension(downloadName);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";

        if (physicalPath != null && System.IO.File.Exists(physicalPath))
        {
            return new PhysicalFileResult(physicalPath, DocumentContentType(extension))
            {
                FileDownloadName = downloadName,
                EnableRangeProcessing = true
            };
        }

        var stored = await db.Set<RecruitmentStoredFile>().AsNoTracking()
            .FirstOrDefaultAsync(f => f.FileKey == record.FileObjectKey, cancellationToken);
        if (stored is null) return NotFound();

        var actualChecksum = Convert.ToHexString(SHA256.HashData(stored.FileData));
        if ((!string.IsNullOrWhiteSpace(stored.Checksum) && !string.Equals(actualChecksum, stored.Checksum, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(record.Checksum) && !string.Equals(actualChecksum, record.Checksum, StringComparison.OrdinalIgnoreCase)))
        {
            return StatusCode(503);
        }

        var contentType = string.IsNullOrWhiteSpace(stored.ContentType) ? DocumentContentType(extension) : stored.ContentType;
        return File(stored.FileData, contentType, downloadName);
    }

    public string ReferenceName(long? id, string fallback = "Not provided") =>
        !id.HasValue ? HrmsLogin.Services.Localization.Loc.T(fallback) : _referenceNames.TryGetValue(id.Value, out var name) ? name : HrmsLogin.Services.Localization.Loc.T(fallback);

    public string DocumentName(EmployeeDocument document)
    {
        if (!string.IsNullOrWhiteSpace(document.Metadata))
        {
            try
            {
                using var json = JsonDocument.Parse(document.Metadata);
                if (json.RootElement.TryGetProperty("fileName", out var fileName) && !string.IsNullOrWhiteSpace(fileName.GetString()))
                    return Path.GetFileName(fileName.GetString()!.Replace('\\', '/'));
            }
            catch (JsonException)
            {
                // Fall back to the object-key filename; metadata is optional legacy data.
            }
        }

        return Path.GetFileName(document.FileObjectKey);
    }

    public bool DocumentIsAvailable(EmployeeDocument document)
    {
        try
        {
            if (System.IO.File.Exists(ResolveDocumentPath(document.FileObjectKey)))
                return true;
        }
        catch (InvalidOperationException)
        {
            // Fall through to DB-backed recruitment/onboarding storage check.
        }

        return !string.IsNullOrWhiteSpace(document.FileObjectKey) && _storedDocumentKeys.Contains(document.FileObjectKey);
    }

    private readonly Dictionary<long, string> _referenceNames = [];
    private readonly HashSet<string> _storedDocumentKeys = new(StringComparer.OrdinalIgnoreCase);

    private async Task<IActionResult?> PrepareAsync(
        string roleDashboard,
        string? requestedSection,
        CancellationToken cancellationToken,
        bool loadInputs = true)
    {
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.Pragma = "no-cache";
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))!;
        if (Definition is null) return Forbid();
        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
            return LocalRedirect(dashboardResolver.Resolve(roleCode));

        Section = NormalizeSection(requestedSection);
        var umbrella = navigation.IsDatabaseDriven
            ? await navigation.GetModuleAccessAsync(User, "my-profile", cancellationToken)
            : null;
        var tabs = new List<MyProfileTab>(SectionDefinitions.Length);
        ModuleAccess? selectedAccess = null;
        foreach (var definition in SectionDefinitions)
        {
            ModuleAccess? sectionAccess = null;
            var allowed = false;
            if (navigation.IsDatabaseDriven)
            {
                sectionAccess = await navigation.GetModuleAccessAsync(User, definition.Slug, cancellationToken);
                allowed = umbrella is not null || sectionAccess is not null;
            }
            else
            {
                allowed = Definition.Groups.SelectMany(group => group.Items)
                    .Any(item => !item.IsSection && (item.Slug.Equals("my-profile", StringComparison.OrdinalIgnoreCase)
                        || item.Slug.Equals(definition.Slug, StringComparison.OrdinalIgnoreCase)));
            }

            var access = sectionAccess ?? umbrella;
            tabs.Add(new MyProfileTab(definition.Key, definition.Label, definition.Slug, allowed)
            {
                CanEdit = SupportsEdit(definition.Key) && (!navigation.IsDatabaseDriven || access?.CanEdit == true),
                CanCreate = SupportsCreate(definition.Key) && (!navigation.IsDatabaseDriven || access?.CanCreate == true)
            });
            if (definition.Key == Section) selectedAccess = sectionAccess;
        }

        Tabs = tabs;
        if (!tabs.Any(tab => tab.Key == Section && tab.Allowed)) return Forbid();

        var actionAccess = selectedAccess ?? umbrella;
        CanEditPhoto = await ProfileImageService.MayEditOwnAsync(navigation, User, cancellationToken);
        CanViewSensitiveCurrent = actionAccess?.CanViewSensitive == true;
        var currentTab = tabs.Single(tab => tab.Key == Section);
        CanEditCurrent = currentTab.CanEdit;
        CanCreateCurrent = currentTab.CanCreate;
        CanDeleteCurrent = Section is "emergency" or "dependants" or "documents"
            && (navigation.IsDatabaseDriven ? actionAccess?.CanDelete == true : true);

        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.Integer, CultureInfo.InvariantCulture, out var userId))
            return Forbid();
        var companyId = companyContext.RequireCompanyId();

        Account = await db.Users.AsNoTracking().FirstOrDefaultAsync(
            value => value.Id == userId && value.IsActive && value.DeletedAt == null,
            cancellationToken);
        if (Account is null) return Forbid();

        RuntimeParameters = await systemParameters.GetRuntimeValuesAsync(cancellationToken);
        if (!Account.EmployeeId.HasValue) return null;

        Employee = await db.Employees.AsNoTracking()
            .Include(value => value.Company)
            .Include(value => value.Branch)
            .Include(value => value.Department)
            .Include(value => value.Position)
            .Include(value => value.JobGrade)
            .Include(value => value.EmploymentType)
            .Include(value => value.EmploymentStatus)
            .FirstOrDefaultAsync(value => value.Id == Account.EmployeeId.Value
                && value.CompanyId == companyId && value.DeletedAt == null, cancellationToken);
        if (Employee is null) return null;

        if (Section == "employment")
        {
            var today = await companyTime.GetTodayAsync(cancellationToken);
            var start = Employee.DateOfJoining;
            var months = Math.Max(0, (today.Year - start.Year) * 12 + today.Month - start.Month);
            if (months > 0 && start.AddMonths(months) > today) months--;
            Tenure = (months / 12, months % 12);
        }
        await LoadProfileDataAsync(Employee.Id, companyId, cancellationToken);
        if (loadInputs) PopulateInputs();
        return null;
    }

    private async Task LoadProfileDataAsync(long employeeId, long companyId, CancellationToken cancellationToken)
    {
        PersonalProfile = await db.EmployeePersonalProfiles.AsNoTracking()
            .FirstOrDefaultAsync(value => value.EmployeeId == employeeId && value.DeletedAt == null, cancellationToken);
        ContactDetail = await db.EmployeeContactDetails.AsNoTracking()
            .FirstOrDefaultAsync(value => value.EmployeeId == employeeId && value.DeletedAt == null, cancellationToken);
        EmergencyContacts = await db.EmployeeEmergencyContacts.AsNoTracking()
            .Where(value => value.EmployeeId == employeeId)
            .OrderByDescending(value => value.IsPrimary).ThenBy(value => value.ContactName)
            .ToListAsync(cancellationToken);
        Dependants = await db.EmployeeDependents.AsNoTracking()
            .Where(value => value.EmployeeId == employeeId && value.DeletedAt == null)
            .OrderBy(value => value.FullName)
            .ToListAsync(cancellationToken);
        BankAccount = await db.EmployeeBankAccounts.AsNoTracking()
            .Where(value => value.EmployeeId == employeeId && value.DeletedAt == null)
            .OrderByDescending(value => value.IsPrimary).ThenBy(value => value.Id)
            .FirstOrDefaultAsync(cancellationToken);
        StatutoryProfile = await db.EmployeeStatutoryProfiles.AsNoTracking()
            .FirstOrDefaultAsync(value => value.EmployeeId == employeeId && value.DeletedAt == null, cancellationToken);
        Documents = await db.EmployeeDocuments.AsNoTracking()
            .Where(value => value.EmployeeId == employeeId && value.DeletedAt == null)
            .OrderByDescending(value => value.CreatedAt)
            .ToListAsync(cancellationToken);
        _storedDocumentKeys.Clear();
        if (Documents.Count > 0)
        {
            var docKeys = Documents.Select(d => d.FileObjectKey).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct().ToList();
            if (docKeys.Count > 0)
            {
                var foundKeys = await db.Set<RecruitmentStoredFile>().AsNoTracking()
                    .Where(f => docKeys.Contains(f.FileKey))
                    .Select(f => f.FileKey)
                    .ToListAsync(cancellationToken);
                foreach (var k in foundKeys) _storedDocumentKeys.Add(k);
            }
        }
        EarnedSkills = await skillEarningService.GetEmployeeEarnedSkillsAsync(employeeId, cancellationToken);
        Languages = await db.Set<EmployeeLanguage>().AsNoTracking()
            .Where(value => value.EmployeeId == employeeId && value.DeletedAt == null)
            .OrderBy(value => value.Language)
            .ToListAsync(cancellationToken);
        ProfessionalMemberships = await db.Set<EmployeeProfessionalMembership>().AsNoTracking()
            .Where(value => value.EmployeeId == employeeId && value.DeletedAt == null)
            .OrderBy(value => value.Institution)
            .ToListAsync(cancellationToken);

        if (Employee is not null)
        {
            var (themeDark, themeAccent) = CompanyCardThemes.Resolve(companyId);
            var themeClass = CompanyCardThemes.ResolveClass(companyId);
            var fullName = Employee.FullName ?? Account?.DisplayName ?? "Employee";
            var jobTitle = Employee.Position?.PositionTitle ?? "Team Member";
            var dept = Employee.Department?.DepartmentName ?? string.Empty;
            var empNo = Employee.EmployeeNo ?? string.Empty;
            var compName = Employee.Company?.CompanyName ?? "Company";
            var compRegNo = Employee.Company?.RegistrationNumber;
            var compLogo = new CompanyChoice(companyId, string.Empty, compName, false, false)
            {
                LogoUrl = Employee.Company?.LogoUrl
            }.DisplayLogoUrl;
            var compWeb = Employee.Company?.Website ?? string.Empty;
            var email = Account?.Email ?? ContactDetail?.PersonalEmail ?? Employee.Company?.Email ?? string.Empty;
            var phone = ContactDetail?.MobileNumber ?? Employee.Branch?.Phone ?? Employee.Company?.Phone ?? string.Empty;
            var addr = Employee.Branch?.Address ?? Employee.Company?.Address ?? string.Empty;

            var vCard = EnameCardView.BuildVCard(fullName, jobTitle, dept, compName, email, phone, addr, compWeb);
            var qrCodeDataUrl = EnameCardQrCode.BuildPngDataUrl(vCard);

            EnameCard = new EnameCardView(
                FullName: fullName,
                JobTitle: jobTitle,
                Department: dept,
                EmployeeNo: empNo,
                CompanyName: compName,
                CompanyRegNo: compRegNo,
                CompanyLogoUrl: compLogo,
                CompanyWebsite: compWeb,
                WorkEmail: email,
                MobilePhone: phone,
                OfficeAddress: addr,
                ThemeDark: themeDark,
                ThemeAccent: themeAccent,
                VCardText: vCard,
                ThemeClass: themeClass,
                QrCodeDataUrl: qrCodeDataUrl);
        }

        var typeCodes = new[] { "GENDER", "RACE", "RELIGION", "NATIONALITY", "MARITAL_STATUS", "RELATIONSHIP", "BANK", "DOCUMENT_TYPE", "TAX_RESIDENCY" };
        var references = await db.ReferenceValues.AsNoTracking()
            .Include(value => value.ReferenceType)
            .Where(value => value.IsActive && value.DeletedAt == null
                && (value.CompanyId == companyId || (value.CompanyId == null && value.IsSystem))
                && typeCodes.Contains(value.ReferenceType.TypeCode))
            .OrderBy(value => value.SortOrder).ThenBy(value => value.ValueName)
            .ToListAsync(cancellationToken);
        foreach (var reference in references) _referenceNames[reference.Id] = reference.ValueName;

        GenderOptions = Options(references, "GENDER");
        RaceOptions = Options(references, "RACE");
        ReligionOptions = Options(references, "RELIGION");
        NationalityOptions = Options(references, "NATIONALITY");
        MaritalStatusOptions = Options(references, "MARITAL_STATUS");
        RelationshipOptions = Options(references, "RELATIONSHIP");
        BankOptions = Options(references, "BANK");
        TaxResidencyOptions = Options(references, "TAX_RESIDENCY");
        DocumentTypeOptions = Options(references, "DOCUMENT_TYPE");
    }

    private void PopulateInputs()
    {
        if (PersonalProfile is not null)
        {
            Personal = new PersonalForm
            {
                DateOfBirth = PersonalProfile.DateOfBirth,
                PassportExpiryDate = PersonalProfile.PassportExpiryDate,
                GenderId = PersonalProfile.GenderId,
                RaceId = PersonalProfile.RaceId,
                ReligionId = PersonalProfile.ReligionId,
                NationalityId = PersonalProfile.NationalityId,
                MaritalStatusId = PersonalProfile.MaritalStatusId,
                DisabilityStatus = PersonalProfile.DisabilityStatus,
                OkuRegistrationNumber = PersonalProfile.OkuRegistrationNumber
            };
        }

        if (ContactDetail is not null)
        {
            Contact = new ContactForm
            {
                PersonalEmail = ContactDetail.PersonalEmail,
                MobileNumber = ContactDetail.MobileNumber,
                HomePhone = ContactDetail.HomePhone,
                CurrentAddress = ContactDetail.CurrentAddress,
                PermanentAddress = ContactDetail.PermanentAddress
            };
        }

        if (BankAccount is not null)
        {
            Bank = new BankForm
            {
                Id = BankAccount.Id,
                BankNameId = BankAccount.BankNameId,
                AccountHolderName = BankAccount.AccountHolderName,
                ValidFrom = BankAccount.ValidFrom,
                ValidUntil = BankAccount.ValidUntil
            };
        }

        if (StatutoryProfile is not null)
        {
            Statutory = new StatutoryForm
            {
                TaxResidencyId = StatutoryProfile.TaxResidencyId
            };
        }
    }

    private async Task ValidateReferenceAsync(long? value, string typeCode, string field, CancellationToken cancellationToken)
    {
        if (!value.HasValue) return;
        var valid = await db.ReferenceValues.AsNoTracking().AnyAsync(reference =>
            reference.Id == value && reference.IsActive && reference.DeletedAt == null
            && (reference.CompanyId == companyContext.RequireCompanyId()
                || (reference.CompanyId == null && reference.IsSystem))
            && reference.ReferenceType.TypeCode == typeCode,
            cancellationToken);
        if (!valid) ModelState.AddModelError(field, HrmsLogin.Services.Localization.Loc.T("Choose a valid value."));
    }

    private async Task ValidateDocumentFormAsync(DocumentForm document, CancellationToken cancellationToken)
    {
        await ValidateReferenceAsync(document.DocumentTypeId, "DOCUMENT_TYPE", nameof(document.DocumentTypeId), cancellationToken);
        if (document.IssueDate.HasValue && document.ExpiryDate.HasValue && document.ExpiryDate < document.IssueDate)
            ModelState.AddModelError(nameof(document.ExpiryDate), HrmsLogin.Services.Localization.Loc.T("Expiry date must be on or after the issue date."));
    }

    private async Task ValidateDocumentFileAsync(IFormFile? documentFile, CancellationToken cancellationToken)
    {
        if (documentFile is null || documentFile.Length == 0)
        {
            ModelState.AddModelError("DocumentFile", HrmsLogin.Services.Localization.Loc.T("Choose a document to upload."));
            return;
        }

        if (documentFile.Length > MaximumDocumentBytes)
            ModelState.AddModelError("DocumentFile", HrmsLogin.Services.Localization.Loc.T("Documents must be 10 MB or smaller."));
        var extension = Path.GetExtension(documentFile.FileName);
        if (!AllowedDocumentExtensions.Contains(extension))
        {
            ModelState.AddModelError("DocumentFile", HrmsLogin.Services.Localization.Loc.T("Upload a PDF, PNG, JPG or JPEG file."));
            return;
        }

        var signature = new byte[8];
        await using var stream = documentFile.OpenReadStream();
        var bytesRead = await stream.ReadAsync(signature.AsMemory(), cancellationToken);
        var contentMatches = extension.ToLowerInvariant() switch
        {
            ".pdf" => bytesRead >= 5 && signature.AsSpan(0, 5).SequenceEqual("%PDF-"u8),
            ".png" => bytesRead >= 8 && signature.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            ".jpg" or ".jpeg" => bytesRead >= 3 && signature[0] == 0xFF && signature[1] == 0xD8 && signature[2] == 0xFF,
            _ => false
        };
        if (!contentMatches)
            ModelState.AddModelError("DocumentFile", HrmsLogin.Services.Localization.Loc.T("The file content does not match its extension."));
    }

    private string ResolveDocumentPath(string objectKey)
    {
        var root = Path.GetFullPath(Path.Combine(environment.ContentRootPath, "App_Data", "profile-documents"));
        var path = Path.GetFullPath(Path.Combine(root, objectKey.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid employee document object key.");
        return path;
    }

    private static string DocumentContentType(string extension) => extension.ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        _ => "application/octet-stream"
    };

    private async Task SyncDependantsCountAsync(long employeeId, long userId, CancellationToken cancellationToken)
    {
        var profile = await db.EmployeePersonalProfiles.FirstOrDefaultAsync(
            value => value.EmployeeId == employeeId && value.DeletedAt == null,
            cancellationToken);
        if (profile is null) return;
        var trackedAdditions = db.ChangeTracker.Entries<EmployeeDependent>()
            .Count(entry => entry.State == EntityState.Added && entry.Entity.EmployeeId == employeeId && entry.Entity.DeletedAt == null);
        var active = await db.EmployeeDependents.CountAsync(
            value => value.EmployeeId == employeeId && value.DeletedAt == null,
            cancellationToken);
        var trackedDeletes = db.ChangeTracker.Entries<EmployeeDependent>()
            .Count(entry => entry.Entity.EmployeeId == employeeId && entry.Entity.DeletedAt != null
                && entry.Property(value => value.DeletedAt).IsModified);
        profile.DependentsCount = Math.Max(0, active + trackedAdditions - trackedDeletes);
        profile.UpdatedAt = DateTimeOffset.UtcNow;
        profile.UpdatedBy = userId;
    }

    private async Task<long> NextIdAsync(string sequence, CancellationToken cancellationToken)
    {
        var sql = sequence switch
        {
            "seq_employee_personal_profiles" => "SELECT NEXT VALUE FOR dbo.seq_employee_personal_profiles AS [Value]",
            "seq_employee_contact_details" => "SELECT NEXT VALUE FOR dbo.seq_employee_contact_details AS [Value]",
            "seq_employee_emergency_contacts" => "SELECT NEXT VALUE FOR dbo.seq_employee_emergency_contacts AS [Value]",
            "seq_employee_dependents" => "SELECT NEXT VALUE FOR dbo.seq_employee_dependents AS [Value]",
            "seq_employee_bank_accounts" => "SELECT NEXT VALUE FOR dbo.seq_employee_bank_accounts AS [Value]",
            "seq_employee_statutory_profiles" => "SELECT NEXT VALUE FOR dbo.seq_employee_statutory_profiles AS [Value]",
            "seq_employee_documents" => "SELECT NEXT VALUE FOR dbo.seq_employee_documents AS [Value]",
            _ => throw new InvalidOperationException("Unsupported employee sequence.")
        };
        // Materialise without composing: EF wraps a composed raw query in a derived table,
        // and SQL Server does not allow NEXT VALUE FOR there (error 11719).
        return (await db.Database.SqlQueryRaw<long>(sql).ToListAsync(cancellationToken)).Single();
    }

    private IActionResult RedirectToProfile(string roleDashboard, string section) =>
        RedirectToPage("/Dashboard/MyProfile", new { roleDashboard, section });

    private long CurrentUserId() => long.Parse(
        User.FindFirstValue(ClaimTypes.NameIdentifier)!,
        NumberStyles.Integer,
        CultureInfo.InvariantCulture);

    private static bool SupportsEdit(string section) => section is "personal" or "contact" or "emergency" or "bank" or "statutory" or "dependants" or "documents";
    private static bool SupportsCreate(string section) => section is "emergency" or "dependants" or "documents";

    private static string NormalizeSection(string? value) =>
        SectionDefinitions.Any(section => section.Key.Equals(value, StringComparison.OrdinalIgnoreCase))
            ? value!.ToLowerInvariant()
            : "employment";

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string[] ChangedFields(params (string Name, object? Before, object? After)[] values) =>
        values.Where(value => !Equals(value.Before, value.After)).Select(value => value.Name).ToArray();

    private static IReadOnlyList<ReferenceValue> Options(IEnumerable<ReferenceValue> values, string typeCode) =>
        values.Where(value => value.ReferenceType.TypeCode == typeCode).ToArray();

    public sealed class PersonalForm
    {
        [DataType(DataType.Date)] public DateOnly? DateOfBirth { get; set; }
        [DataType(DataType.Date)] public DateOnly? PassportExpiryDate { get; set; }
        public long? GenderId { get; set; }
        public long? RaceId { get; set; }
        public long? ReligionId { get; set; }
        public long? NationalityId { get; set; }
        public long? MaritalStatusId { get; set; }
        public bool DisabilityStatus { get; set; }
        [StringLength(100)] public string? OkuRegistrationNumber { get; set; }
    }

    public sealed class ContactForm
    {
        [EmailAddress, StringLength(320)] public string? PersonalEmail { get; set; }
        [Phone, StringLength(50)] public string? MobileNumber { get; set; }
        [Phone, StringLength(50)] public string? HomePhone { get; set; }
        [StringLength(500)] public string? CurrentAddress { get; set; }
        [StringLength(500)] public string? PermanentAddress { get; set; }
    }

    public sealed class EmergencyForm
    {
        public long? Id { get; set; }
        [Required, StringLength(200)] public string ContactName { get; set; } = string.Empty;
        public long? RelationshipId { get; set; }
        [Phone, StringLength(50)] public string? ContactNumber { get; set; }
        [EmailAddress, StringLength(320)] public string? Email { get; set; }
        public bool IsPrimary { get; set; }
    }

    public sealed class DependantForm
    {
        public long? Id { get; set; }
        [Required, StringLength(200)] public string FullName { get; set; } = string.Empty;
        public long? RelationshipId { get; set; }
        [DataType(DataType.Date)] public DateOnly? DateOfBirth { get; set; }
        public bool IsNominee { get; set; }
        [Range(0, 100)] public decimal? NominationPercentage { get; set; }
    }

    public sealed class BankForm
    {
        public long? Id { get; set; }
        public long? BankNameId { get; set; }
        [Required, StringLength(200)] public string AccountHolderName { get; set; } = string.Empty;
        [StringLength(60)] public string? AccountNumber { get; set; }
        [DataType(DataType.Date)] public DateOnly? ValidFrom { get; set; }
        [DataType(DataType.Date)] public DateOnly? ValidUntil { get; set; }
    }

    public sealed class StatutoryForm
    {
        [StringLength(50)] public string? EpfNumber { get; set; }
        [StringLength(50)] public string? SocsoNumber { get; set; }
        [StringLength(50)] public string? IncomeTaxNumber { get; set; }
        public long? TaxResidencyId { get; set; }
    }

    public sealed class DocumentForm
    {
        public long? Id { get; set; }
        public long? DocumentTypeId { get; set; }
        [DataType(DataType.Date)] public DateOnly? IssueDate { get; set; }
        [DataType(DataType.Date)] public DateOnly? ExpiryDate { get; set; }
    }
}
