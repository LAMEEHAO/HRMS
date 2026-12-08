using HrmsLogin.Services.Localization;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// Raised when the identity matches an existing employee and has not been acknowledged
/// for this exact identity. <see cref="AcknowledgementToken"/> is an opaque token for the
/// identity that triggered the warning; it never contains the identity in readable form.
/// </summary>
public sealed class DuplicateIdentityException(string acknowledgementToken)
    : EmployeeRuleException(Loc.T(EmployeeCreationService.DuplicateIdentityMessage))
{
    public string AcknowledgementToken { get; } = acknowledgementToken;
}

/// <summary>
/// Creates a complete employee record (employment, personal, contact, statutory, bank,
/// emergency contacts, dependants, education and previous employment) and, optionally,
/// the employee's login account with exactly one user group, in one transaction.
/// Nothing is saved if any part fails (invalid or duplicate login email, a group the actor
/// may not give, ...). The new account gets a random, unknown password: the employee sets a
/// real one through the setup link that <see cref="PasswordLinkService"/> emails to the login
/// email after this transaction has committed (never from inside it).
/// </summary>
public sealed partial class EmployeeCreationService(HrmsDbContext db, EmployeeLifecycleService lifecycle,
    IHrmsAuditWriter audit, PersonalDataProtector protector, ISystemParameterService parameters,
    IPasswordHasher<UserAccount> passwordHasher, UserGroupGrantService userGroups,
    ICourseAccessService? courseAccess = null)
{
    public const string DuplicateIdentityMessage = "This identity matches an existing employee, possibly a rehire. Confirm the duplicate-identity warning to continue.";
    public const string DuplicateLoginEmailMessage = "This login email is already used by another account. Nothing was saved.";
    public const string EmployeeAlreadyLinkedMessage = "This employee already has a login account. Nothing was saved.";
    public const int MaxEmailLength = 320;
    public const int MaxRows = 30;
    private static readonly DateOnly Earliest = new(1900, 1, 1);
    private static readonly EmailAddressAttribute EmailRule = new();

    [GeneratedRegex("^[A-Za-z0-9-]{5,30}$")] private static partial Regex IdentityPattern();
    [GeneratedRegex(@"^[0-9+()\- ]{6,50}$")] private static partial Regex PhonePattern();
    [GeneratedRegex("^[A-Za-z0-9 /-]{1,50}$")] private static partial Regex StatutoryPattern();
    [GeneratedRegex("^[0-9 -]+$")] private static partial Regex AccountPattern();

    private DateTimeOffset Now => DateTimeOffset.UtcNow;

    public async Task<EmployeeCreationResult> CreateAsync(EmployeeCreationInput input, CancellationToken ct, EmployeeCreationOptions? options = null)
    {
        var today = await lifecycle.TodayAsync(ct);
        var plan = ValidateStatic(input, options, today);
        var login = ValidateLogin(input.LoginAccount);
        var employment = input.Employment;
        var personal = input.Personal;

        var source = options?.Source ?? "ADD_EMPLOYEE_PAGE";
        var isInteractiveOnboarding = source is "ADD_EMPLOYEE_PAGE" or "RECRUITMENT_CONVERSION";

        // Entities are created inside the lambda: the execution strategy may retry it.
        return await lifecycle.TransactionAsync(async () =>
        {
            // Login rules first: they are cheap and fail before an employee number is drawn.
            // Both run inside the (serializable) transaction, so the email check and the
            // insert below cannot race another save.
            GrantableUserGroup? group = null;
            if (login is not null)
            {
                group = isInteractiveOnboarding
                    ? await userGroups.RequireRecruitmentAssignableAsync(login.UserGroupId, ct)
                    : await userGroups.RequireGrantableAsync(login.UserGroupId, ct);
                await EnsureLoginEmailFreeAsync(login.Email, ct);
            }

            var (status, position, joined, probationEnd, confirmation) = await ValidateEmploymentAsync(input, today, ct, isInteractiveOnboarding);

            var icCiphertext = options?.Identity?.Ciphertext ?? protector.Encrypt(plan.Identity);
            var icBlindIndex = options?.Identity?.BlindIndex ?? (plan.Identity != null ? protector.BlindIndex(plan.Identity) : null);
            var passportCiphertext = options?.Identity?.PassportCiphertext ?? protector.Encrypt(plan.Passport);
            var passportBlindIndex = options?.Identity?.PassportBlindIndex ?? (plan.Passport != null ? protector.BlindIndex(plan.Passport) : null);
            var ackKey = protector.CombinedIdentityKey(icBlindIndex, passportBlindIndex)
                ?? throw new EmployeeRuleException(Loc.T("Enter at least an NRIC / IC number or a passport number."));
            var duplicate = await db.EmployeePersonalProfiles.AnyAsync(p => p.DeletedAt == null && (
                (icBlindIndex != null && (p.NricOrPassportBlindIndex == icBlindIndex || p.PassportNoBlindIndex == icBlindIndex))
                || (passportBlindIndex != null && (p.PassportNoBlindIndex == passportBlindIndex || p.NricOrPassportBlindIndex == passportBlindIndex))
            ), ct);
            // The acknowledgement counts only for the identity set it was issued for: a token
            // raised for identity X never lets identity Y through.
            if (duplicate && !(input.AcknowledgeDuplicate
                    && protector.MatchesDuplicateAcknowledgement(input.DuplicateAcknowledgementToken, ackKey, lifecycle.CompanyId)))
                throw new DuplicateIdentityException(protector.DuplicateAcknowledgementToken(ackKey, lifecycle.CompanyId));

            var runtime = await parameters.GetRuntimeValuesAsync(ct);
            var salaryType = await lifecycle.ReferenceAsync("SALARY_TYPE", "MONTHLY", ct);
            var warning = await lifecycle.HeadcountWarningAsync(position.Id, null, ct);
            var isActive = EmployeeLifecycleService.ActiveStatus(status.ValueCode);
            var previousLeaders = isInteractiveOnboarding && isActive && employment.SuperiorId == null
                ? await db.Employees
                    .Where(x => x.CompanyId == lifecycle.CompanyId && x.IsActive && x.DeletedAt == null && x.SuperiorId == null)
                    .OrderBy(x => x.Id)
                    .ToListAsync(ct)
                : [];

            var e = new Employee
            {
                CompanyId = lifecycle.CompanyId, EmployeeNo = await lifecycle.EmployeeNumberAsync(ct),
                FullName = employment.FullName, PreferredName = employment.PreferredName,
                BranchId = employment.BranchId, DepartmentId = position.DepartmentId, PositionId = position.Id,
                JobGradeId = position.JobGradeId,
                // Insert temporarily under the displaced leader (when one exists) so UX_employee_company_root
                // stays satisfied until the previous leader is reassigned to e.Id.
                SuperiorId = previousLeaders.Count > 0 ? previousLeaders[0].Id : employment.SuperiorId,
                EmploymentTypeId = employment.EmploymentTypeId, StatusId = status.Id,
                IsActive = isActive,
                DateOfJoining = joined, ProbationEndDate = probationEnd, ConfirmationDate = confirmation,
                CreatedAt = Now, CreatedBy = lifecycle.Actor
            };
            db.Add(e);
            await db.SaveChangesAsync(ct);

            if (previousLeaders.Count > 0)
            {
                foreach (var prev in previousLeaders)
                {
                    prev.SuperiorId = e.Id;
                    var openPrevAssignment = await db.EmployeeAssignmentHistories.SingleOrDefaultAsync(h =>
                        h.EmployeeId == prev.Id && h.CompanyId == lifecycle.CompanyId && h.DeletedAt == null && h.EffectiveTo == null, ct);
                    if (openPrevAssignment is not null && openPrevAssignment.EffectiveFrom >= today)
                    {
                        openPrevAssignment.SuperiorId = e.Id;
                        openPrevAssignment.Remarks = $"Reporting line updated to new company leader {e.EmployeeNo}.";
                        openPrevAssignment.UpdatedAt = Now;
                        openPrevAssignment.UpdatedBy = lifecycle.Actor;
                    }
                    else if (openPrevAssignment is not null)
                    {
                        await lifecycle.CloseAssignmentAsync(prev, today.AddDays(-1), ct);
                        lifecycle.OpenAssignment(prev, today, null, $"Reporting line updated to new company leader {e.EmployeeNo}.");
                    }
                    else
                    {
                        lifecycle.OpenAssignment(prev, prev.DateOfJoining, null, $"Reporting line updated to new company leader {e.EmployeeNo}.");
                    }
                    lifecycle.Touch(prev);
                }
                await db.SaveChangesAsync(ct);
                e.SuperiorId = null;
                await db.SaveChangesAsync(ct);
                audit.Record("EmployeeReporting", AuditAction.Update, e.Id,
                    source == "RECRUITMENT_CONVERSION"
                        ? "New company leader appointed during recruitment conversion; previous leader reassigned."
                        : "New company leader appointed during employee creation; previous leader reassigned.",
                    new { companyId = lifecycle.CompanyId, newLeaderId = e.Id, reassignedLeaderIds = previousLeaders.Select(x => x.Id).ToArray() });
            }

            lifecycle.OpenAssignment(e, e.DateOfJoining, null, options?.AssignmentRemarks ?? "Initial employment assignment");

            db.Add(new EmployeeSalaryHistory
            {
                EmployeeId = e.Id, EffectiveFrom = e.DateOfJoining, BasicSalary = employment.BasicSalary!.Value,
                SalaryTypeId = salaryType, CurrencyCode = runtime.DefaultCurrency, CreatedAt = Now, CreatedBy = lifecycle.Actor
            });

            db.EmployeePersonalProfiles.Add(new EmployeePersonalProfile
            {
                EmployeeId = e.Id, EncryptedNricOrPassport = icCiphertext, NricOrPassportBlindIndex = icBlindIndex,
                EncryptedPassportNo = passportCiphertext, PassportNoBlindIndex = passportBlindIndex,
                PassportExpiryDate = personal.PassportExpiryDate, WorkPassType = personal.WorkPassType,
                WorkPassExpiryDate = personal.WorkPassExpiryDate, DateOfBirth = personal.DateOfBirth,
                PlaceOfBirth = personal.PlaceOfBirth,
                AcademicHonors = personal.AcademicHonors,
                GenderId = personal.GenderId, RaceId = personal.RaceId, ReligionId = personal.ReligionId,
                NationalityId = personal.NationalityId, MaritalStatusId = personal.MaritalStatusId,
                DependentsCount = plan.Dependants.Count, CreatedAt = Now, CreatedBy = lifecycle.Actor
            });

            var contact = input.Contact;
            db.EmployeeContactDetails.Add(new EmployeeContactDetail
            {
                EmployeeId = e.Id, PersonalEmail = contact.PersonalEmail, MobileNumber = contact.MobileNumber,
                HomePhone = contact.HomePhone, CurrentAddress = contact.CurrentAddress, PermanentAddress = contact.PermanentAddress,
                CreatedAt = Now, CreatedBy = lifecycle.Actor
            });

            var statutory = input.Statutory;
            var statutoryTaxResidency = options?.Statutory?.TaxResidencyId ?? statutory.TaxResidencyId;
            if (statutoryTaxResidency.HasValue) await lifecycle.ValidateReferenceAsync(statutoryTaxResidency, "TAX_RESIDENCY", ct);
            if (plan.HasStatutory)
                db.EmployeeStatutoryProfiles.Add(new EmployeeStatutoryProfile
                {
                    EmployeeId = e.Id, EncryptedEpfNumber = options?.Statutory?.EpfNumber ?? protector.Encrypt(statutory.EpfNumber),
                    EncryptedSocsoNumber = options?.Statutory?.SocsoNumber ?? protector.Encrypt(statutory.SocsoNumber),
                    EncryptedIncomeTaxNumber = options?.Statutory?.IncomeTaxNumber ?? protector.Encrypt(statutory.IncomeTaxNumber),
                    TaxResidencyId = statutoryTaxResidency,
                    CreatedAt = Now, CreatedBy = lifecycle.Actor
                });

            if (plan.BankDigits is { } digits)
            {
                var resolvedBankId = input.Bank.BankId.HasValue
                    ? (await lifecycle.ValidateReferenceAsync(input.Bank.BankId, "BANK", ct)).Id
                    : await ResolveOrCreateBankReferenceAsync(input.Bank.BankName!, ct);
                db.EmployeeBankAccounts.Add(new EmployeeBankAccount
                {
                    EmployeeId = e.Id, BankNameId = resolvedBankId, AccountHolderName = input.Bank.AccountHolder!,
                    EncryptedAccountNumber = protector.Encrypt(digits), AccountNumberLast4 = digits[^4..],
                    IsPrimary = true, ValidFrom = e.DateOfJoining, CreatedAt = Now, CreatedBy = lifecycle.Actor
                });
            }

            for (var index = 0; index < plan.Emergency.Count; index++)
            {
                var row = plan.Emergency[index];
                await lifecycle.ValidateReferenceAsync(row.RelationshipId, "RELATIONSHIP", ct);
                // The filtered unique index allows exactly one primary contact per employee.
                db.EmployeeEmergencyContacts.Add(new EmployeeEmergencyContact
                {
                    EmployeeId = e.Id, ContactName = row.ContactName!, RelationshipId = row.RelationshipId,
                    ContactNumber = row.ContactNumber, Email = row.Email, IsPrimary = index == plan.PrimaryEmergency, CreatedAt = Now
                });
            }

            foreach (var row in plan.Dependants)
            {
                await lifecycle.ValidateReferenceAsync(row.RelationshipId, "RELATIONSHIP", ct);
                db.EmployeeDependents.Add(new EmployeeDependent
                {
                    EmployeeId = e.Id, FullName = row.FullName!, RelationshipId = row.RelationshipId, DateOfBirth = row.DateOfBirth,
                    EncryptedIcOrPassport = protector.Encrypt(row.IcOrPassport), CreatedAt = Now, CreatedBy = lifecycle.Actor
                });
            }

            foreach (var row in plan.Education)
            {
                await lifecycle.ValidateReferenceAsync(row.EducationLevelId, "EDUCATION_LEVEL", ct);
                db.Add(new EmployeeEducation
                {
                    EmployeeId = e.Id, SourceApplicantEducationId = row.SourceApplicantEducationId,
                    EducationLevelId = row.EducationLevelId!.Value, Institution = row.Institution!,
                    FieldOfStudy = row.FieldOfStudy, GradeOrCgpa = row.GradeOrCgpa, StartYear = row.StartYear, EndYear = row.EndYear,
                    HonorsAwards = row.HonorsAwards,
                    CreatedAt = Now, CreatedBy = lifecycle.Actor
                });
            }

            foreach (var row in plan.History)
                db.Add(new EmployeeEmploymentHistory
                {
                    EmployeeId = e.Id, SourceApplicantEmploymentHistoryId = row.SourceApplicantEmploymentHistoryId,
                    CompanyName = row.CompanyName!, Position = row.Position!, StartDate = row.StartDate,
                    EndDate = row.EndDate, CommencingSalary = row.CommencingSalary, LastSalary = row.LastSalary, ReasonForLeaving = row.ReasonForLeaving,
                    CreatedAt = Now, CreatedBy = lifecycle.Actor
                });

            if (options?.ProfilePicture is { } photo)
            {
                var imageId = Guid.NewGuid();
                var photoUrl = ProfileImageService.Url(imageId);
                var imageProtector = protector.CreateProtector("HRMS.ProfileImages.v1", imageId.ToString("N"));
                db.Add(new ProfileImage
                {
                    Id = imageId,
                    CompanyId = lifecycle.CompanyId,
                    EmployeeId = e.Id,
                    Kind = "EMPLOYEE",
                    Content = imageProtector.Protect(photo.Bytes),
                    Width = photo.Width,
                    Height = photo.Height,
                    CreatedAt = Now,
                    CreatedBy = lifecycle.Actor ?? 0
                });
                e.PhotoUrl = photoUrl;
                audit.Record("Employee", AuditAction.Update, e.Id, "Profile picture uploaded during employee creation.", new
                {
                    operation = "PictureUpdated",
                    imageId,
                    source = options.Source,
                    Width = photo.Width,
                    Height = photo.Height
                });
            }

            // Ids, counts and flags only. Identity, statutory and bank numbers never enter the audit trail.
            audit.Record("Employee", AuditAction.Create, e.Id, "Employee created from Add Employee.", new
            {
                employeeId = e.Id, e.EmployeeNo, companyId = lifecycle.CompanyId, source = options?.Source ?? "ADD_EMPLOYEE_PAGE",
                emergencyContacts = plan.Emergency.Count, dependants = plan.Dependants.Count, education = plan.Education.Count,
                employmentHistory = plan.History.Count, hasStatutory = plan.HasStatutory, hasBank = plan.BankDigits != null,
                hasProfilePicture = options?.ProfilePicture != null,
                duplicateIdentityAcknowledged = duplicate
            });

            UserAccount? account = null;
            if (login is not null && group is not null)
            {
                account = await CreateLoginAsync(e, login, group, ct);
            }

            if (courseAccess is not null)
            {
                await courseAccess.AutoEnrollEmployeeAsync(e.Id, ct);
            }

            if (account is null || login is null || group is null)
                return new EmployeeCreationResult(e.Id, e.EmployeeNo!, e.FullName!, warning);

            var loginWarning = joined > today
                ? Loc.T("The login will work before the join date ({0}).", joined.ToString("dd MMM yyyy", CultureInfo.InvariantCulture))
                : null;
            return new EmployeeCreationResult(e.Id, e.EmployeeNo!, e.FullName!, warning, account.Id, account.Email, group.Name, loginWarning);
        }, ct);
    }

    /// <summary>
    /// The employee's login: lower-case email, a hash of a random 32-byte value nobody knows
    /// (so no password, shared or otherwise, can sign in until the setup link is used),
    /// must_change_password, active, and one primary user_roles row valid from today. No
    /// user_company_access row is written: the employee link alone gives the home company
    /// (CompanyContextService).
    /// </summary>
    internal async Task<UserAccount> CreateLoginAsync(Employee employee, LoginPlan login, GrantableUserGroup group, CancellationToken ct, string source = "Add Employee")
    {
        if (await db.Users.AnyAsync(u => u.EmployeeId == employee.Id, ct)) throw new EmployeeRuleException(Loc.T(EmployeeAlreadyLinkedMessage));

        var account = new UserAccount
        {
            EmployeeId = employee.Id, Email = login.Email, StatusId = await AccountStatusAsync(ct),
            FailedLoginAttempts = 0, MustChangePassword = true, IsActive = true, PasswordChangedAt = null,
            CreatedAt = Now, UpdatedAt = Now, CreatedBy = lifecycle.Actor
        };
        account.PasswordHash = passwordHasher.HashPassword(account, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        db.Users.Add(account);
        db.UserRoles.Add(new UserRole { User = account, RoleId = group.Id, IsPrimary = true, ValidFrom = await lifecycle.TodayAsync(ct), ValidUntil = null });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (UniqueIndex(ex) is { } index)
        {
            // A concurrent save won the unique index. The transaction rolls back; nothing is saved.
            throw new EmployeeRuleException(Loc.T(index == "UX_users_employee" ? EmployeeAlreadyLinkedMessage : DuplicateLoginEmailMessage));
        }

        // Ids and flags; the email is included as in the existing user-group audit entries.
        // Never the password or its hash.
        audit.Record("UserAccount", AuditAction.Create, account.Id, $"Login account created from {source}.", new
        {
            userId = account.Id, employeeId = employee.Id, roleId = group.Id, companyId = lifecycle.CompanyId,
            email = account.Email, mustChangePassword = true, source
        });
        // Membership is read live (not cached) by NavigationPermissionService, and this user
        // has no cached menu yet, so the navigation cache signal does not need a bump.
        return account;
    }

    /// <summary>
    /// dbo.users.status_id references reference_values. Active accounts are created with
    /// the status already used by the existing active accounts (the same rule as
    /// RoleDemoAccountSeeder); there is no ACCOUNT_STATUS / USER_STATUS reference type and
    /// the legacy EMPLOYMENT_STATUS / ACTIVE value was deactivated by 025. Null when no
    /// active account has a status (the column is nullable).
    /// </summary>
    private Task<long?> AccountStatusAsync(CancellationToken ct) =>
        db.Users.AsNoTracking().Where(u => u.IsActive && u.DeletedAt == null && u.StatusId != null)
            .OrderBy(u => u.Id).Select(u => u.StatusId).FirstOrDefaultAsync(ct);

    private static string? UniqueIndex(DbUpdateException ex)
    {
        var message = ex.InnerException?.Message ?? ex.Message;
        foreach (var index in new[] { "UX_users_email", "UX_users_employee" })
            if (message.Contains(index, StringComparison.OrdinalIgnoreCase)) return index;
        return null;
    }

    internal sealed record LoginPlan(string Email, long? UserGroupId);

    public const string InvalidLoginEmailMessage = "Enter a valid login email (at most 320 characters).";

    /// <summary>
    /// Login rules that need no database: a present, well-formed email (it must include a dotted
    /// domain, because the setup link is mailed to it) and a user group. Null when no login is
    /// requested; Add Employee always requests one. Messages never contain submitted values.
    /// </summary>
    internal static LoginPlan? ValidateLogin(NewEmployeeLoginAccount? request)
    {
        if (request is not { CreateLogin: true }) return null;
        var email = Clean(request.LoginEmail);
        if (email == null) throw new EmployeeRuleException(Loc.T("Enter the login email for the new account."));
        var atSign = email.LastIndexOf('@');
        if (email.Length > MaxEmailLength || !EmailRule.IsValid(email) || atSign < 1 || !email[(atSign + 1)..].Contains('.')
            || email.Any(char.IsWhiteSpace))
            throw new EmployeeRuleException(Loc.T(InvalidLoginEmailMessage));
        if (request.UserGroupId is not > 0) throw new EmployeeRuleException(UserGroupGrantService.SelectGroupMessage);
        request.LoginEmail = email.ToLowerInvariant();
        return new LoginPlan(request.LoginEmail, request.UserGroupId);
    }

    /// <summary>
    /// UX_users_email is not filtered: soft-deleted accounts keep their email, so every row
    /// counts (no DeletedAt filter). dbo.users.email uses the case-insensitive
    /// SQL_Latin1_General_CP1_CI_AS collation, so a plain equality on the lower-cased value
    /// already ignores case and can seek on UX_users_email. That keeps the serializable range
    /// lock to one key instead of a full scan (a LOWER(email) predicate locked the whole index
    /// and blocked sign-ins).
    /// </summary>
    internal async Task EnsureLoginEmailFreeAsync(string email, CancellationToken ct)
    {
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            throw new EmployeeRuleException(Loc.T(DuplicateLoginEmailMessage));
    }

    /// <summary>
    /// True when <paramref name="token"/> is a current duplicate-identity acknowledgement
    /// for <paramref name="identityNumber"/> in the active company. Used to decide whether
    /// a re-rendered form may keep the acknowledgement. Never logs or returns the value.
    /// </summary>
    public bool IsAcknowledgementForIdentity(string? token, string? identityNumber, string? passportNumber = null)
    {
        if (string.IsNullOrEmpty(token)) return false;
        var identity = Clean(identityNumber)?.ToUpperInvariant();
        var passport = Clean(passportNumber)?.ToUpperInvariant();
        if ((identity != null && !IdentityPattern().IsMatch(identity))
            || (passport != null && !IdentityPattern().IsMatch(passport)))
            return false;
        var icIndex = identity != null ? protector.BlindIndex(identity) : null;
        var passportIndex = passport != null ? protector.BlindIndex(passport) : null;
        var key = protector.CombinedIdentityKey(icIndex, passportIndex);
        return key != null && protector.MatchesDuplicateAcknowledgement(token, key, lifecycle.CompanyId);
    }

    private sealed record Plan(string? Identity, string? Passport, bool HasStatutory, string? BankDigits,
        List<NewEmployeeEmergencyContact> Emergency, int PrimaryEmergency, List<NewEmployeeDependant> Dependants,
        List<NewEmployeeEducation> Education, List<NewEmployeePreviousEmployment> History);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static bool ValidPhone(string value) => PhonePattern().IsMatch(value) && value.Count(char.IsDigit) >= 6;

    /// <summary>
    /// Trims the input (blank becomes null) and applies every rule that needs no
    /// database. Messages never contain the submitted values.
    /// </summary>
    private static Plan ValidateStatic(EmployeeCreationInput input, EmployeeCreationOptions? options, DateOnly today)
    {
        var isAddEmployeePage = (options?.Source ?? "ADD_EMPLOYEE_PAGE") == "ADD_EMPLOYEE_PAGE";
        if (input.EmergencyContacts.Count > MaxRows || input.Dependants.Count > MaxRows
            || input.Education.Count > MaxRows || input.EmploymentHistory.Count > MaxRows)
            throw new EmployeeRuleException(Loc.T("Use at most 30 entries in each section."));

        var employment = input.Employment;
        employment.FullName = Clean(employment.FullName);
        employment.PreferredName = Clean(employment.PreferredName);
        if (employment.FullName == null) throw new EmployeeRuleException(Loc.T("Full name is required."));
        if (!employment.DateOfJoining.HasValue || employment.DateOfJoining < Earliest) throw new EmployeeRuleException(Loc.T("Enter a valid hire date."));
        if (employment.BasicSalary is not { } salary || salary <= 0 || salary > 999999999999.99m || decimal.Round(salary, 2) != salary)
            throw new EmployeeRuleException(Loc.T("Enter a monthly basic salary greater than zero with at most two decimal places."));

        var personal = input.Personal;
        personal.IdentityNumber = Clean(personal.IdentityNumber)?.ToUpperInvariant();
        personal.PassportNumber = Clean(personal.PassportNumber)?.ToUpperInvariant();
        personal.WorkPassType = Clean(personal.WorkPassType);
        var hasPreparedIdentity = options?.Identity is { } prep
            && ((prep.Ciphertext is { Length: > 0 } && prep.BlindIndex is { Length: > 0 })
                || (prep.PassportCiphertext is { Length: > 0 } && prep.PassportBlindIndex is { Length: > 0 }));
        if (!hasPreparedIdentity)
        {
            if (personal.IdentityNumber == null && personal.PassportNumber == null)
                throw new EmployeeRuleException(Loc.T("Enter at least an NRIC / IC number or a passport number."));
            if (personal.IdentityNumber != null && !IdentityPattern().IsMatch(personal.IdentityNumber))
                throw new EmployeeRuleException(Loc.T("Enter an NRIC / IC number of 5 to 30 letters, digits or hyphens."));
            if (personal.PassportNumber != null && !IdentityPattern().IsMatch(personal.PassportNumber))
                throw new EmployeeRuleException(Loc.T("Enter a passport number of 5 to 30 letters, digits or hyphens."));
        }
        if (!personal.DateOfBirth.HasValue && MalaysianNricParser.TryParseDateOfBirth(personal.IdentityNumber, today, out var parsedDob))
            personal.DateOfBirth = parsedDob;
        if (!personal.DateOfBirth.HasValue || personal.DateOfBirth < Earliest || personal.DateOfBirth >= today)
            throw new EmployeeRuleException(Loc.T("Enter a date of birth in the past."));

        var contact = input.Contact;
        contact.PersonalEmail = Clean(contact.PersonalEmail);
        contact.MobileNumber = Clean(contact.MobileNumber);
        contact.HomePhone = Clean(contact.HomePhone);
        contact.CurrentAddress = Clean(contact.CurrentAddress);
        contact.PermanentAddress = contact.PermanentSameAsCurrent ? contact.CurrentAddress : Clean(contact.PermanentAddress);
        if (contact.MobileNumber == null) throw new EmployeeRuleException(Loc.T("Mobile number is required."));
        if (!ValidPhone(contact.MobileNumber)) throw new EmployeeRuleException(Loc.T("Enter a valid mobile number."));
        if (isAddEmployeePage && contact.CurrentAddress == null) throw new EmployeeRuleException(Loc.T("Current address is required."));
        if (contact.HomePhone != null && !ValidPhone(contact.HomePhone)) throw new EmployeeRuleException(Loc.T("Enter a valid home phone number."));
        if (contact.PersonalEmail != null && !EmailRule.IsValid(contact.PersonalEmail)) throw new EmployeeRuleException(Loc.T("Enter a valid personal email."));

        var statutory = input.Statutory;
        statutory.EpfNumber = Clean(statutory.EpfNumber);
        statutory.SocsoNumber = Clean(statutory.SocsoNumber);
        statutory.IncomeTaxNumber = Clean(statutory.IncomeTaxNumber);
        foreach (var number in new[] { statutory.EpfNumber, statutory.SocsoNumber, statutory.IncomeTaxNumber })
            if (number != null && !StatutoryPattern().IsMatch(number))
                throw new EmployeeRuleException(Loc.T("Statutory numbers may contain only letters, digits, spaces, slashes and hyphens."));
        var hasStatutory = options?.Statutory is not null || statutory.EpfNumber != null || statutory.SocsoNumber != null
            || statutory.IncomeTaxNumber != null || statutory.TaxResidencyId.HasValue;

        var bank = input.Bank;
        bank.BankName = Clean(bank.BankName);
        bank.AccountHolder = Clean(bank.AccountHolder);
        bank.AccountNumber = Clean(bank.AccountNumber);
        string? digits = null;
        var hasBankSelection = bank.BankId.HasValue || bank.BankName != null;
        if (isAddEmployeePage || hasBankSelection || bank.AccountHolder != null || bank.AccountNumber != null)
        {
            if (!hasBankSelection || bank.AccountHolder == null || bank.AccountNumber == null)
                throw new EmployeeRuleException(Loc.T("Bank, account holder and account number are required."));
            digits = string.Concat(bank.AccountNumber.Where(char.IsDigit));
            if (!AccountPattern().IsMatch(bank.AccountNumber) || digits.Length is < 4 or > 40)
                throw new EmployeeRuleException(Loc.T("Enter a valid bank account number."));
        }

        var emergency = new List<NewEmployeeEmergencyContact>();
        var primary = -1;
        for (var index = 0; index < input.EmergencyContacts.Count; index++)
        {
            var row = input.EmergencyContacts[index];
            row.ContactName = Clean(row.ContactName);
            row.ContactNumber = Clean(row.ContactNumber);
            row.Email = Clean(row.Email);
            if (row.ContactName == null)
            {
                if (isAddEmployeePage && (row.RelationshipId.HasValue || row.ContactNumber != null || row.Email != null))
                    throw new EmployeeRuleException("Enter a name for each emergency contact.");
                continue;
            }
            if (isAddEmployeePage && !row.RelationshipId.HasValue)
                throw new EmployeeRuleException("Select a relationship for each emergency contact.");
            if (row.ContactNumber == null || !ValidPhone(row.ContactNumber))
                throw new EmployeeRuleException(Loc.T("Enter a valid phone number for each emergency contact."));
            if (row.Email != null && !EmailRule.IsValid(row.Email)) throw new EmployeeRuleException(Loc.T("Enter a valid email for each emergency contact."));
            if (index == input.PrimaryEmergencyContact) primary = emergency.Count;
            emergency.Add(row);
        }
        if (isAddEmployeePage && emergency.Count == 0)
            throw new EmployeeRuleException("At least one emergency contact is required.");
        // Exactly one primary: the selected row, or the first entered contact.
        if (emergency.Count > 0 && primary < 0) primary = 0;

        var dependants = new List<NewEmployeeDependant>();
        foreach (var row in input.Dependants)
        {
            row.FullName = Clean(row.FullName);
            row.IcOrPassport = Clean(row.IcOrPassport)?.ToUpperInvariant();
            if (row.FullName == null) continue;
            if (!row.DateOfBirth.HasValue && MalaysianNricParser.TryParseDateOfBirth(row.IcOrPassport, today, out var depDob))
                row.DateOfBirth = depDob;
            if (row.DateOfBirth > today || row.DateOfBirth < Earliest)
                throw new EmployeeRuleException(Loc.T("Enter a valid date of birth for each dependant; it cannot be in the future."));
            if (row.IcOrPassport != null && !IdentityPattern().IsMatch(row.IcOrPassport))
                throw new EmployeeRuleException(Loc.T("A dependant's IC or passport must be 5 to 30 letters, digits or hyphens."));
            dependants.Add(row);
        }

        var education = new List<NewEmployeeEducation>();
        foreach (var row in input.Education)
        {
            row.Institution = Clean(row.Institution);
            row.FieldOfStudy = Clean(row.FieldOfStudy);
            row.GradeOrCgpa = Clean(row.GradeOrCgpa);
            if (row.Institution == null) continue;
            if (!row.EducationLevelId.HasValue) throw new EmployeeRuleException(Loc.T("Select an education level for each education entry."));
            if (row.StartYear is < 1900 || row.EndYear < row.StartYear || row.EndYear > today.Year + 10)
                throw new EmployeeRuleException(Loc.T("Review education years."));
            education.Add(row);
        }

        var history = new List<NewEmployeePreviousEmployment>();
        foreach (var row in input.EmploymentHistory)
        {
            row.CompanyName = Clean(row.CompanyName);
            row.Position = Clean(row.Position);
            row.ReasonForLeaving = Clean(row.ReasonForLeaving);
            if (row.CompanyName == null) continue;
            if (row.Position == null || row.EndDate < row.StartDate || row.LastSalary < 0)
                throw new EmployeeRuleException(Loc.T("Review employment position, dates and salary."));
            history.Add(row);
        }

        return new Plan(personal.IdentityNumber, personal.PassportNumber, hasStatutory, digits, emergency, primary, dependants, education, history);
    }

    private async Task<long> ResolveOrCreateBankReferenceAsync(string bankName, CancellationToken ct)
    {
        var trimmed = bankName.Trim();
        var displayName = trimmed.Length > 200 ? trimmed[..200] : trimmed;

        var bankType = await db.ReferenceTypes.FirstOrDefaultAsync(t => t.TypeCode == "BANK", ct);
        if (bankType is null)
        {
            bankType = new ReferenceType { TypeCode = "BANK", Name = "Bank", IsActive = true, CreatedAt = Now };
            db.Add(bankType);
            await db.SaveChangesAsync(ct);
        }

        var activeBanks = await db.ReferenceValues.AsNoTracking()
            .Where(r => r.ReferenceTypeId == bankType.Id && r.DeletedAt == null && r.IsActive
                && (r.CompanyId == null || r.CompanyId == lifecycle.CompanyId))
            .OrderByDescending(r => r.CompanyId)
            .ToListAsync(ct);

        var exactMatch = activeBanks.FirstOrDefault(r =>
            string.Equals(r.ValueName, displayName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(r.ValueCode, displayName, StringComparison.OrdinalIgnoreCase));
        if (exactMatch is not null) return exactMatch.Id;

        var normalizedInput = Regex.Replace(displayName.ToLowerInvariant(), "[^a-z0-9]", "");
        if (!string.IsNullOrEmpty(normalizedInput))
        {
            var fuzzyMatch = activeBanks.FirstOrDefault(r =>
                Regex.Replace(r.ValueName.ToLowerInvariant(), "[^a-z0-9]", "") == normalizedInput
                || Regex.Replace(r.ValueCode.ToLowerInvariant(), "[^a-z0-9]", "") == normalizedInput);
            if (fuzzyMatch is not null) return fuzzyMatch.Id;
        }

        var usedCodes = (await db.ReferenceValues.AsNoTracking()
            .Where(r => r.ReferenceTypeId == bankType.Id && r.DeletedAt == null)
            .Select(r => r.ValueCode)
            .ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var baseCode = Regex.Replace(displayName.ToUpperInvariant(), "[^A-Z0-9]+", "_").Trim('_');
        if (string.IsNullOrEmpty(baseCode)) baseCode = "BANK";
        if (baseCode.Length > 75) baseCode = baseCode[..75];

        var candidateCode = baseCode;
        if (usedCodes.Contains(candidateCode))
        {
            var suffix = 1;
            do
            {
                candidateCode = $"{baseCode}_{lifecycle.CompanyId}_{suffix++}";
            } while (usedCodes.Contains(candidateCode));
        }

        var created = new ReferenceValue
        {
            ReferenceTypeId = bankType.Id,
            CompanyId = lifecycle.CompanyId,
            ValueCode = candidateCode.Length > 100 ? candidateCode[..100] : candidateCode,
            ValueName = displayName,
            SortOrder = 999,
            IsSystem = false,
            IsActive = true,
            CreatedAt = Now,
            CreatedBy = lifecycle.Actor
        };
        db.Add(created);
        await db.SaveChangesAsync(ct);
        return created.Id;
    }
}
