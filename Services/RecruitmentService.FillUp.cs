using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed partial class RecruitmentService
{
    private static readonly string[] FillUpOpenStatuses =
        ["FILLUP_INVITED", "FILLUP_IN_PROGRESS", "FILLUP_CORRECTION_REQUIRED"];

    public Task<long> InviteFillUpAsync(long applicationId, string? applicationVersion, CancellationToken ct) =>
        lifecycle.TransactionAsync(async () =>
        {
            if (security != null)
            {
                await security.RequireAsync("edit", ct, RecruitmentModuleSlugs.Candidates);
                await security.RequireAsync("sensitive", ct, RecruitmentModuleSlugs.Candidates);
            }
            var application = await ApplicationAsync(applicationId, ct);
            Version(application, applicationVersion);
            if (!application.IsActive || application.ConvertedEmployeeId.HasValue || await CodeAsync(application.StatusId, ct) != "SHORTLISTED")
                throw new EmployeeRuleException(Loc.T("Only an active shortlisted candidate can receive the employee fill-up form."));
            if (await db.Set<ApplicantFillUpForm>().AnyAsync(x => x.ApplicationId == application.Id && x.DeletedAt == null, ct))
                throw new EmployeeRuleException(Loc.T("This candidate already has an employee fill-up form. Open it from the Employee Fill-Up Forms tab."));

            var recruiter = await db.Set<JobVacancy>().Where(v => v.Id == application.VacancyId && v.CompanyId == Company && v.DeletedAt == null)
                .Select(v => v.RecruiterUserId).SingleAsync(ct);
            var form = new ApplicantFillUpForm
            {
                ApplicationId = application.Id,
                Status = "FILLUP_INVITED",
                AssignedRecruiterUserId = recruiter ?? Actor,
                InvitedAt = Now,
                CreatedAt = Now,
                CreatedBy = Actor
            };
            db.Add(form);
            await db.SaveChangesAsync(ct);
            await IssueFillUpLinkAsync(form, application, ct);
            AddHistory(application.Id, null, "SHORTLISTED", "FILLUP_INVITED", "Employee fill-up invitation sent.");
            audit.Record("Employee fill-up form", AuditAction.Create, form.Id, "Employee fill-up invitation issued.",
                new { companyId = Company, applicationId = application.Id });
            return form.Id;
        }, ct);

    public Task<bool> UpdateFillUpAsync(FillUpActionInput input, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        if (security != null)
        {
            await security.RequireAsync("edit", ct, RecruitmentModuleSlugs.Candidates);
            await security.RequireAsync("sensitive", ct, RecruitmentModuleSlugs.Candidates);
        }
        var form = await db.Set<ApplicantFillUpForm>().SingleOrDefaultAsync(f => f.Id == input.FormId && f.DeletedAt == null
            && db.Set<JobApplication>().Any(a => a.Id == f.ApplicationId && a.AppliedCompanyId == Company && a.DeletedAt == null), ct)
            ?? throw new EmployeeRuleException(Loc.T("Employee fill-up form is unavailable in this company."));
        Version(form, input.RowVersion);
        var application = await ApplicationAsync(form.ApplicationId, ct);
        var action = (input.Action ?? "").Trim().ToUpperInvariant();
        var previous = form.Status;

        if (action == "RESEND")
        {
            if (!FillUpOpenStatuses.Contains(form.Status) || await CodeAsync(application.StatusId, ct) != "SHORTLISTED")
                throw new EmployeeRuleException(Loc.T("Only an outstanding employee fill-up form can be resent."));
            await IssueFillUpLinkAsync(form, application, ct);
            form.InvitedAt = Now;
        }
        else if (action == "REVOKE")
        {
            if (!FillUpOpenStatuses.Contains(form.Status))
                throw new EmployeeRuleException(Loc.T("Only an outstanding employee fill-up link can be revoked."));
            await RevokeFillUpLinksAsync(application.Id, ct);
            form.LatestInvitationId = null;
        }
        else if (action is "CORRECTION" or "REOPEN")
        {
            if (form.Status != "FILLUP_SUBMITTED")
                throw new EmployeeRuleException(Loc.T("Only the latest submitted form can be reopened for correction."));
            if (string.IsNullOrWhiteSpace(input.Reason))
                throw new EmployeeRuleException(Loc.T("Enter the correction required before reopening the form."));
            form.Status = "FILLUP_CORRECTION_REQUIRED";
            form.CorrectionReason = input.Reason.Trim();
            form.ReviewedAt = Now;
            await IssueFillUpLinkAsync(form, application, ct);
        }
        else if (action == "READY")
        {
            if (form.Status != "FILLUP_SUBMITTED" || form.CurrentSubmissionVersion < 1)
                throw new EmployeeRuleException(Loc.T("Review the latest submitted form before marking it ready for interview."));
            if (!await db.Set<ApplicantFillUpSubmission>().AnyAsync(s => s.FillUpFormId == form.Id
                && s.VersionNo == form.CurrentSubmissionVersion && s.DeletedAt == null, ct))
                throw new EmployeeRuleException(Loc.T("The latest immutable submission is unavailable. Contact the system administrator."));
            form.Status = "READY_FOR_INTERVIEW";
            form.CorrectionReason = null;
            form.ReviewedAt = form.ReadyAt = Now;
            await RevokeFillUpLinksAsync(application.Id, ct);
            await MoveApplicationAsync(application, "READY_FOR_INTERVIEW", "Employee fill-up form reviewed and approved.", ct);
        }
        else throw new EmployeeRuleException(Loc.T("Choose a valid employee fill-up action."));

        Stamp(form, false);
        AddHistory(application.Id, null, previous, form.Status,
            action is "CORRECTION" or "REOPEN" ? input.Reason : $"Employee fill-up action: {action}.");
        audit.Record("Employee fill-up form", AuditAction.Update, form.Id, "Employee fill-up workflow updated.",
            new { companyId = Company, applicationId = application.Id, action, oldStatus = previous, newStatus = form.Status });
        return true;
    }, ct);

    private async Task IssueFillUpLinkAsync(ApplicantFillUpForm form, JobApplication application, CancellationToken ct)
    {
        if (messaging == null) throw new EmployeeRuleException(Loc.T("Recruitment messaging is unavailable."));
        _ = await messaging.InviteAsync(Company, application, "FILLUP", null, ct);
        await db.SaveChangesAsync(ct);
        var invitation = await db.Set<ApplicationInvitation>().Where(i => i.ApplicationId == application.Id && i.Purpose == "FILLUP"
            && i.DeletedAt == null && i.RevokedAt == null && i.ConsumedAt == null).OrderByDescending(i => i.Id).FirstAsync(ct);
        var latestSubmission = await db.Set<ApplicantFillUpSubmission>().AsNoTracking()
            .Where(s => s.ApplicationId == application.Id && s.DeletedAt == null)
            .OrderByDescending(s => s.VersionNo)
            .FirstOrDefaultAsync(ct);
        if (latestSubmission != null && latestSubmission.ProtectedPayload.Length > 0)
        {
            try
            {
                var payloadBytes = protector.CreateProtector("Recruitment.FillUpSubmission.v1").Unprotect(latestSubmission.ProtectedPayload);
                invitation.DraftCiphertext = protector.CreateProtector("Recruitment.CandidateDraft.v1").Protect(payloadBytes);
            }
            catch
            {
            }
        }
        if (invitation.DraftCiphertext == null)
        {
            var priorDraft = await db.Set<ApplicationInvitation>().AsNoTracking().Where(i => i.ApplicationId == application.Id && i.Purpose == "FILLUP"
                && i.Id != invitation.Id && i.DeletedAt == null && i.DraftCiphertext != null).OrderByDescending(i => i.Id)
                .Select(i => i.DraftCiphertext).FirstOrDefaultAsync(ct);
            if (priorDraft != null)
            {
                invitation.DraftCiphertext = priorDraft;
            }
        }
        form.LatestInvitationId = invitation.Id;
        form.InvitedAt = Now;
        Stamp(form, false);
    }

    private async Task RevokeFillUpLinksAsync(long applicationId, CancellationToken ct)
    {
        foreach (var invitation in await db.Set<ApplicationInvitation>().Where(i => i.ApplicationId == applicationId && i.Purpose == "FILLUP"
            && i.DeletedAt == null && i.RevokedAt == null && i.ConsumedAt == null).ToListAsync(ct))
        {
            invitation.RevokedAt = Now;
            Stamp(invitation, false);
        }
        foreach (var mail in await db.Set<RecruitmentEmail>().Where(m => m.ApplicationId == applicationId && m.TemplateCode == "FILLUP"
            && (m.Status == "PENDING" || m.Status == "FAILED")).ToListAsync(ct))
        {
            mail.Status = "CANCELLED";
            Stamp(mail, false);
        }
    }

    private async Task<RecruitmentInput> BuildFillUpInputAsync(JobApplication application, CancellationToken ct)
    {
        var personal = await db.Set<ApplicantPersonalDetail>().AsNoTracking()
            .SingleAsync(p => p.ApplicationId == application.Id && p.DeletedAt == null, ct);
        var declaration = await db.Set<ApplicantDeclaration>().AsNoTracking().SingleOrDefaultAsync(d => d.ApplicationId == application.Id && d.DeletedAt == null, ct);
        string? sourceName = null;
        if (application.SourceId.HasValue)
        {
            sourceName = await db.ReferenceValues.Where(r => r.Id == application.SourceId.Value).Select(r => r.ValueName).FirstOrDefaultAsync(ct);
        }
        return new RecruitmentInput
        {
            FullName = personal.FullName,
            PreferredName = personal.PreferredName,
            PlaceOfBirth = personal.PlaceOfBirth,
            AcademicHonors = personal.AcademicHonors,
            PersonalEmail = personal.PersonalEmail,
            MobileNo = personal.MobileNo,
            Address = personal.Address,
            AddressCity = personal.AddressCity,
            AddressPostcode = personal.AddressPostcode,
            AddressState = personal.AddressState,
            AddressCountry = personal.AddressCountry,
            PermanentAddress = personal.PermanentAddress,
            ExpectedSalary = application.ExpectedSalary,
            NoticePeriodDays = application.NoticePeriodDays,
            AvailabilityDate = application.AvailabilityDate,
            CoverNote = application.CoverNote,
            SourceId = application.SourceId,
            VacancySource = sourceName,
            DataConsent = declaration?.DataConsent ?? false,
            PrivacyNoticeVersion = "RECRUITMENT_FILLUP_V1",
            Education = await db.Set<ApplicantEducation>().AsNoTracking().Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                .Select(e => new EducationInput { Id=e.Id, EducationLevelId=e.EducationLevelId, Institution=e.Institution,
                    FieldOfStudy=e.FieldOfStudy, GradeOrCgpa=e.GradeOrCgpa, StartYear=e.StartYear, EndYear=e.EndYear, HonorsAwards=e.HonorsAwards }).ToListAsync(ct),
            Employment = await db.Set<ApplicantEmploymentHistory>().AsNoTracking().Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                .Select(e => new EmploymentInput { Id=e.Id, CompanyName=e.CompanyName, Position=e.Position, StartDate=e.StartDate,
                    EndDate=e.EndDate, CommencingSalary=e.CommencingSalary, LastSalary=e.LastSalary, ReasonForLeaving=e.ReasonForLeaving }).ToListAsync(ct),
            References = await db.Set<ApplicantReference>().AsNoTracking().Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                .Select(e => new RefereeInput { Id=e.Id, RefereeName=e.RefereeName, Relationship=e.Relationship, ContactNo=e.ContactNo,
                    Email=e.Email, CompanyName=e.CompanyName, Occupation=e.Occupation, YearsKnown=e.YearsKnown, ConsentObtained=e.ConsentObtained }).ToListAsync(ct),
            EmergencyContacts = await db.Set<ApplicantEmergencyContact>().AsNoTracking().Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                .Select(e => new EmergencyContactInput { Id=e.Id, ContactName=e.ContactName, Relationship=e.Relationship,
                    RelationshipId=e.RelationshipId, ContactNo=e.ContactNo, Email=e.Email, IsPrimary=e.IsPrimary }).ToListAsync(ct)
        };
    }

    private static int FillUpProgress(RecruitmentInput input, bool hasDocument)
    {
        var completed = new[]
        {
            !string.IsNullOrWhiteSpace(input.FullName),
            !string.IsNullOrWhiteSpace(input.PersonalEmail),
            !string.IsNullOrWhiteSpace(input.MobileNo),
            !string.IsNullOrWhiteSpace(input.IdentityNumber) || !string.IsNullOrWhiteSpace(input.PassportNumber),
            input.DateOfBirth.HasValue,
            !string.IsNullOrWhiteSpace(input.Address),
            input.BankId.HasValue,
            !string.IsNullOrWhiteSpace(input.BankAccountNumber),
            input.EmergencyContacts.Any(x => !string.IsNullOrWhiteSpace(x.ContactName) && !string.IsNullOrWhiteSpace(x.ContactNo)),
            input.InformationDeclaration,
            input.DataConsent
        }.Count(value => value);
        return (int)Math.Round((double)completed / 11.0 * 100.0);
    }

    private async Task SaveFillUpDataAsync(JobApplication application, ApplicantFillUpForm form, RecruitmentInput input,
        IDataProtectionProvider protection, string? ip, CancellationToken ct)
    {
        // 1. Normalization & Validation
        var today = await TodayAsync(ct);
        RecruitmentPublicValidation.NormalizeInput(input, today);

        if (string.IsNullOrWhiteSpace(input.FullName)) throw new RecruitmentFieldRuleException("Input.FullName", Loc.T("Full name as per NRIC is required."));
        if (!EmployeeFieldValidation.IsValidPersonName(input.FullName))
            throw new RecruitmentFieldRuleException("Input.FullName", Loc.T("Enter a valid full name using letters and Malaysian name punctuation only."));
        if (!string.IsNullOrWhiteSpace(input.PreferredName) && !EmployeeFieldValidation.IsValidPersonName(input.PreferredName))
            throw new RecruitmentFieldRuleException("Input.PreferredName", Loc.T("Enter a valid preferred name using letters and Malaysian name punctuation only."));
        if (!EmployeeFieldValidation.IsValidEmail(input.PersonalEmail))
            throw new RecruitmentFieldRuleException("Input.PersonalEmail", Loc.T("Enter a valid personal email address."));
        if (!EmployeeFieldValidation.IsValidPhone(input.MobileNo))
            throw new RecruitmentFieldRuleException("Input.MobileNo", Loc.T("Enter a valid mobile phone number."));
        if (!string.IsNullOrWhiteSpace(input.HomePhone) && !EmployeeFieldValidation.IsValidPhone(input.HomePhone))
            throw new RecruitmentFieldRuleException("Input.HomePhone", Loc.T("Enter a valid home phone number."));
        if (string.IsNullOrWhiteSpace(input.Address))
            throw new RecruitmentFieldRuleException("Input.Address", Loc.T("Residential address is required."));
        if (!string.IsNullOrWhiteSpace(input.AddressPostcode) && !EmployeeFieldValidation.IsValidPostcode(input.AddressPostcode, input.AddressCountry))
            throw new RecruitmentFieldRuleException("Input.AddressPostcode", Loc.T("Enter a valid postcode."));
        if (!string.IsNullOrWhiteSpace(input.CorrespondencePostcode) && !EmployeeFieldValidation.IsValidPostcode(input.CorrespondencePostcode, "OTHER"))
            throw new RecruitmentFieldRuleException("Input.CorrespondencePostcode", Loc.T("Enter a valid correspondence postcode."));
        if (!input.DateOfBirth.HasValue && MalaysianNricParser.TryParseDateOfBirth(input.IdentityNumber, today, out var detectedDob))
        {
            input.DateOfBirth = detectedDob;
            if (!input.Age.HasValue)
                input.Age = MalaysianNricParser.CalculateAge(detectedDob, today);
        }
        var hasIc = !string.IsNullOrWhiteSpace(input.IdentityNumber);
        var hasPassport = !string.IsNullOrWhiteSpace(input.PassportNumber);
        if (!hasIc && !hasPassport)
            throw new RecruitmentFieldRuleException("Input.IdentityNumber", Loc.T("Provide at least an NRIC / IC number or a passport number."));
        if (hasIc && !EmployeeFieldValidation.IsValidMalaysianNric(input.IdentityNumber, today))
            throw new RecruitmentFieldRuleException("Input.IdentityNumber", Loc.T("Enter a valid 12-digit Malaysian NRIC / IC number (e.g. 900101-14-1234)."));
        if (hasPassport && !EmployeeFieldValidation.IsValidPassport(input.PassportNumber))
            throw new RecruitmentFieldRuleException("Input.PassportNumber", Loc.T("Enter a valid passport number (6 to 20 letters or digits)."));
        if (!input.DateOfBirth.HasValue || input.DateOfBirth.Value >= today || input.DateOfBirth.Value < new DateOnly(1900, 1, 1))
            throw new RecruitmentFieldRuleException("Input.DateOfBirth", Loc.T("Enter a valid date of birth."));
        if (!string.IsNullOrWhiteSpace(input.EpfNo) && !EmployeeFieldValidation.IsValidEpf(input.EpfNo))
            throw new RecruitmentFieldRuleException("Input.EpfNo", Loc.T("Enter a valid EPF number (7 to 9 digits)."));
        if (!string.IsNullOrWhiteSpace(input.SocsoNo) && !EmployeeFieldValidation.IsValidSocso(input.SocsoNo, today))
            throw new RecruitmentFieldRuleException("Input.SocsoNo", Loc.T("Enter a valid SOCSO number (12-digit NRIC or 8–15 alphanumeric foreign worker number)."));
        if (!string.IsNullOrWhiteSpace(input.IncomeTaxNo) && !EmployeeFieldValidation.IsValidIncomeTaxTin(input.IncomeTaxNo))
            throw new RecruitmentFieldRuleException("Input.IncomeTaxNo", Loc.T("Enter a valid LHDN income tax number (e.g. IG12345678900)."));
        var resolvedBankId = await ResolveBankIdAsync(input.BankName, input.BankId, application.AppliedCompanyId, ct);
        if (resolvedBankId <= 0)
            throw new RecruitmentFieldRuleException("Input.BankName", Loc.T("The entered bank name is not recognized. Please select or enter a valid bank name."));
        await ValidateRefAsync(resolvedBankId, "BANK", ct);
        if (!EmployeeFieldValidation.IsValidBankAccount(input.BankAccountNumber, out var bankDigits))
            throw new RecruitmentFieldRuleException("Input.BankAccountNumber", Loc.T("Enter a valid bank account number (8 to 20 digits)."));
        if (!string.IsNullOrWhiteSpace(input.BankAccountHolderName) && !EmployeeFieldValidation.IsValidPersonName(input.BankAccountHolderName))
            throw new RecruitmentFieldRuleException("Input.BankAccountHolderName", Loc.T("Enter a valid bank account holder name."));
        if (!input.EmergencyContacts.Any(x => EmployeeFieldValidation.IsValidPersonName(x.ContactName) && EmployeeFieldValidation.IsValidPhone(x.ContactNo)))
            throw new RecruitmentFieldRuleException("Input.EmergencyContacts", Loc.T("Add at least one emergency contact with a name and phone number."));
        for (var idx = 0; idx < input.EmergencyContacts.Count; idx++)
        {
            var ec = input.EmergencyContacts[idx];
            if (string.IsNullOrWhiteSpace(ec.ContactName) && string.IsNullOrWhiteSpace(ec.ContactNo) && string.IsNullOrWhiteSpace(ec.Email)) continue;
            if (!EmployeeFieldValidation.IsValidPersonName(ec.ContactName))
                throw new RecruitmentFieldRuleException($"Input.EmergencyContacts[{idx}].ContactName", Loc.T("Enter a valid name for each emergency contact."));
            if (!EmployeeFieldValidation.IsValidPhone(ec.ContactNo))
                throw new RecruitmentFieldRuleException($"Input.EmergencyContacts[{idx}].ContactNo", Loc.T("Valid emergency contact phone number is required."));
            if (!string.IsNullOrWhiteSpace(ec.Email) && !EmployeeFieldValidation.IsValidEmail(ec.Email))
                throw new RecruitmentFieldRuleException($"Input.EmergencyContacts[{idx}].Email", Loc.T("Enter a valid emergency contact email."));
        }
        for (var idx = 0; idx < input.Dependants.Count; idx++)
        {
            var dep = input.Dependants[idx];
            if (string.IsNullOrWhiteSpace(dep.FullName)) continue;
            if (!EmployeeFieldValidation.IsValidPersonName(dep.FullName))
                throw new RecruitmentFieldRuleException($"Input.Dependants[{idx}].FullName", Loc.T("Enter a valid dependant full name."));
            if (!string.IsNullOrWhiteSpace(dep.IcOrPassport) && !EmployeeFieldValidation.IsValidDependantIdentity(dep.IcOrPassport, today))
                throw new RecruitmentFieldRuleException($"Input.Dependants[{idx}].IcOrPassport", Loc.T("Enter a valid 12-digit Malaysian NRIC / IC number or passport number (6 to 20 letters or digits) for each dependant."));
        }
        if (!input.InformationDeclaration || !input.DataConsent)
            throw new RecruitmentFieldRuleException("Input.InformationDeclaration", Loc.T("Confirm the applicant declaration and recruitment privacy consent."));

        // 2. Personal Detail
        var personal = await db.Set<ApplicantPersonalDetail>().SingleAsync(p => p.ApplicationId == application.Id && p.DeletedAt == null, ct);
        personal.FullName = input.FullName;
        personal.PreferredName = input.PreferredName;
        personal.PlaceOfBirth = input.PlaceOfBirth;
        personal.AcademicHonors = input.AcademicHonors;
        personal.PersonalEmail = input.PersonalEmail!;
        personal.MobileNo = input.MobileNo!;
        personal.Address = input.Address;
        personal.AddressCity = input.AddressCity;
        personal.AddressPostcode = input.AddressPostcode;
        personal.AddressState = input.AddressState;
        personal.AddressCountry = input.AddressCountry ?? "MALAYSIA";
        var currentCombined = string.Join(", ", new[] { personal.Address, personal.AddressCity, personal.AddressPostcode, personal.AddressState, personal.AddressCountry }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var permRaw = input.PermanentAddress;
        var permPostcode = input.CorrespondencePostcode;
        var permCombined = !string.IsNullOrWhiteSpace(permRaw)
            ? (!string.IsNullOrWhiteSpace(permPostcode) && !permRaw.Contains(permPostcode) ? $"{permRaw}, {permPostcode}" : permRaw)
            : currentCombined;
        personal.PermanentAddress = string.IsNullOrWhiteSpace(permRaw) || permRaw == personal.Address || permRaw == currentCombined
            ? currentCombined
            : permCombined;
        if (hasIc)
        {
            var normalizedIc = input.IdentityNumber!;
            personal.EncryptedNricOrPassport = protector.Encrypt(normalizedIc);
            personal.NricOrPassportBlindIndex = protector.BlindIndex(normalizedIc);
        }
        else
        {
            personal.EncryptedNricOrPassport = null;
            personal.NricOrPassportBlindIndex = null;
        }
        if (hasPassport)
        {
            var normalizedPassport = input.PassportNumber!;
            personal.EncryptedPassportNo = protector.Encrypt(normalizedPassport);
            personal.PassportNoBlindIndex = protector.BlindIndex(normalizedPassport);
        }
        else
        {
            personal.EncryptedPassportNo = null;
            personal.PassportNoBlindIndex = null;
        }
        personal.DateOfBirth = input.DateOfBirth;
        personal.PassportExpiryDate = input.PassportExpiryDate;
        personal.WorkPassType = input.WorkPassType;
        personal.WorkPassExpiryDate = input.WorkPassExpiryDate;
        foreach (var pair in new[] { (input.GenderId, "GENDER"), (input.RaceId, "RACE"), (input.ReligionId, "RELIGION"), (input.NationalityId, "NATIONALITY"), (input.MaritalStatusId, "MARITAL_STATUS"), (input.TaxResidencyId, "TAX_RESIDENCY") })
            await OptionalReference(pair.Item1, pair.Item2, ct);
        personal.GenderId = input.GenderId;
        personal.RaceId = input.RaceId;
        personal.ReligionId = input.ReligionId;
        personal.NationalityId = input.NationalityId;
        personal.MaritalStatusId = input.MaritalStatusId;
        Stamp(personal, false);

        var oldExpectedSalary = application.ExpectedSalary;
        var oldNoticeDays = application.NoticePeriodDays;
        application.ExpectedSalary = input.ExpectedSalary;
        application.NoticePeriodDays = input.NoticePeriodDays;
        application.AvailabilityDate = input.AvailabilityDate;
        application.CoverNote = input.CoverNote;
        if (!string.IsNullOrWhiteSpace(input.VacancySource))
        {
            var matchedSource = await db.ReferenceValues
                .Where(r => r.ReferenceType.TypeCode == "APPLICATION_SOURCE" && r.IsActive && r.DeletedAt == null
                    && (r.CompanyId == null || r.CompanyId == application.AppliedCompanyId))
                .Where(r => r.ValueName == input.VacancySource || r.ValueCode == input.VacancySource
                    || (input.VacancySource == "Others" && (r.ValueCode == "OTHER" || r.ValueCode == "OTHERS" || r.ValueName == "Other" || r.ValueName == "Others")))
                .OrderByDescending(r => r.CompanyId)
                .Select(r => (long?)r.Id)
                .FirstOrDefaultAsync(ct);
            if (matchedSource.HasValue)
            {
                application.SourceId = matchedSource.Value;
            }
        }
        Stamp(application, false);
        if (oldExpectedSalary != input.ExpectedSalary || oldNoticeDays != input.NoticePeriodDays)
        {
            var changes = new List<string>();
            if (oldExpectedSalary != input.ExpectedSalary)
                changes.Add($"Expected salary updated from {(oldExpectedSalary.HasValue ? $"RM {oldExpectedSalary.Value:N2}" : "not set")} to {(input.ExpectedSalary.HasValue ? $"RM {input.ExpectedSalary.Value:N2}" : "not set")}");
            if (oldNoticeDays != input.NoticePeriodDays)
                changes.Add($"Notice period updated from {(oldNoticeDays.HasValue ? $"{oldNoticeDays.Value} days" : "not set")} to {(input.NoticePeriodDays.HasValue ? $"{input.NoticePeriodDays.Value} days" : "not set")}");
            AddHistory(application.Id, null, "FILLUP", "FILLUP", string.Join("; ", changes));
        }

        // 3. Statutory & Bank Details
        var statutory = await db.Set<ApplicantStatutoryInfo>().SingleOrDefaultAsync(s => s.ApplicationId == application.Id && s.DeletedAt == null, ct);
        var createStatutory = statutory == null;
        statutory ??= new ApplicantStatutoryInfo { ApplicationId = application.Id };
        if (createStatutory) db.Add(statutory);
        if (!string.IsNullOrWhiteSpace(input.EpfNo)) statutory.EncryptedEpfNo = protector.Encrypt(input.EpfNo);
        if (!string.IsNullOrWhiteSpace(input.SocsoNo)) statutory.EncryptedSocsoNo = protector.Encrypt(input.SocsoNo);
        if (!string.IsNullOrWhiteSpace(input.IncomeTaxNo)) statutory.EncryptedIncomeTaxNo = protector.Encrypt(input.IncomeTaxNo);
        statutory.TaxResidencyId = input.TaxResidencyId;
        statutory.BankId = resolvedBankId;
        statutory.AccountHolderName = string.IsNullOrWhiteSpace(input.BankAccountHolderName) ? personal.FullName : input.BankAccountHolderName;
        statutory.EncryptedBankAccountNo = protector.Encrypt(bankDigits);
        statutory.BankAccountNoLast4 = bankDigits[^4..];
        statutory.PrehireSubmittedAt = Now;
        Stamp(statutory, createStatutory);

        // 4. Background (Education, Employment, Referees)
        await SaveBackgroundAsync(application.Id, input, ct);

        // 5. Emergency Contacts
        var validEmergencyRows = input.EmergencyContacts.Where(x => !string.IsNullOrWhiteSpace(x.ContactName)).ToList();
        var retained = validEmergencyRows.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).ToArray();
        foreach (var removed in await db.Set<ApplicantEmergencyContact>().Where(x => x.ApplicationId == application.Id && x.DeletedAt == null && !retained.Contains(x.Id)).ToListAsync(ct))
        { removed.DeletedAt = Now; Stamp(removed, false); }
        var primarySet = false;
        foreach (var row in validEmergencyRows)
        {
            var entity = row.Id.HasValue
                ? await db.Set<ApplicantEmergencyContact>().SingleOrDefaultAsync(x => x.Id == row.Id && x.ApplicationId == application.Id && x.DeletedAt == null, ct)
                    ?? throw new EmployeeRuleException(Loc.T("An emergency contact entry is unavailable."))
                : new ApplicantEmergencyContact { ApplicationId = application.Id };
            if (!row.Id.HasValue) db.Add(entity);
            if (!row.RelationshipId.HasValue || row.RelationshipId.Value <= 0)
            {
                var defaultRel = await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "RELATIONSHIP" && r.IsActive && r.DeletedAt == null && (r.CompanyId == null || r.CompanyId == application.AppliedCompanyId)).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);
                row.RelationshipId = defaultRel;
            }
            if (row.RelationshipId.HasValue) await ValidateRefAsync(row.RelationshipId, "RELATIONSHIP", ct);
            entity.ContactName = row.ContactName!.Trim();
            entity.RelationshipId = row.RelationshipId;
            var relationshipName = row.RelationshipId.HasValue
                ? await db.ReferenceValues.Where(r => r.Id == row.RelationshipId).Select(r => r.ValueName).FirstOrDefaultAsync(ct)
                : row.Relationship;
            entity.Relationship = string.IsNullOrWhiteSpace(relationshipName) ? "Contact" : relationshipName.Trim();
            entity.ContactNo = row.ContactNo!.Trim();
            entity.Email = row.Email?.Trim();
            entity.IsPrimary = row.IsPrimary && !primarySet;
            primarySet |= entity.IsPrimary;
            Stamp(entity, !row.Id.HasValue);
        }
        if (!primarySet && validEmergencyRows.Count > 0)
        {
            var first = db.ChangeTracker.Entries<ApplicantEmergencyContact>().Select(e => e.Entity)
                .FirstOrDefault(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                ?? await db.Set<ApplicantEmergencyContact>().FirstOrDefaultAsync(e => e.ApplicationId == application.Id && e.DeletedAt == null, ct);
            if (first != null) first.IsPrimary = true;
        }

        // 6. Dependants / Family
        var validDependantRows = input.Dependants.Where(x => !string.IsNullOrWhiteSpace(x.FullName)).ToList();
        var childRelId = await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "RELATIONSHIP" && (r.ValueCode == "CHILD" || r.ValueName == "Child" || r.ValueName == "Son" || r.ValueName == "Daughter") && r.IsActive && r.DeletedAt == null && (r.CompanyId == null || r.CompanyId == application.AppliedCompanyId)).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);
        var spouseRelId = await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "RELATIONSHIP" && (r.ValueCode == "SPOUSE" || r.ValueName == "Spouse" || r.ValueName == "Husband" || r.ValueName == "Wife") && r.IsActive && r.DeletedAt == null && (r.CompanyId == null || r.CompanyId == application.AppliedCompanyId)).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);

        // Also include any family members of type Child or Spouse if not in Dependants
        foreach (var fm in input.FamilyMembers.Where(f => !string.IsNullOrWhiteSpace(f.Name) && f.MemberType is "Child" or "Spouse" or "Son" or "Daughter" or "Husband" or "Wife"))
        {
            if (!validDependantRows.Any(d => string.Equals(d.FullName, fm.Name, StringComparison.OrdinalIgnoreCase)))
            {
                var relId = fm.MemberType is "Child" or "Son" or "Daughter" ? childRelId : spouseRelId;
                var dob = fm.DateOfBirth; // Leave DOB null if not provided; do not invent estimated dates
                validDependantRows.Add(new DependantInput { FullName = fm.Name, RelationshipId = relId, DateOfBirth = dob });
            }
        }
        var retainedDeps = validDependantRows.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).ToArray();
        foreach (var removedDep in await db.Set<ApplicantDependent>().Where(x => x.ApplicationId == application.Id && x.DeletedAt == null && !retainedDeps.Contains(x.Id)).ToListAsync(ct))
        { removedDep.DeletedAt = Now; Stamp(removedDep, false); }
        foreach (var dep in validDependantRows)
        {
            var depEntity = dep.Id.HasValue
                ? await db.Set<ApplicantDependent>().SingleOrDefaultAsync(x => x.Id == dep.Id && x.ApplicationId == application.Id && x.DeletedAt == null, ct)
                    ?? throw new EmployeeRuleException(Loc.T("A dependant entry is unavailable."))
                : new ApplicantDependent { ApplicationId = application.Id };
            if (!dep.Id.HasValue) db.Add(depEntity);
            depEntity.FullName = EmployeeFieldValidation.NormalizeUpper(dep.FullName)!;
            depEntity.RelationshipId = dep.RelationshipId;
            depEntity.DateOfBirth = !dep.DateOfBirth.HasValue && MalaysianNricParser.TryParseDateOfBirth(dep.IcOrPassport, today, out var depDob)
                ? depDob
                : dep.DateOfBirth;
            if (!string.IsNullOrWhiteSpace(dep.IcOrPassport))
                depEntity.EncryptedIcOrPassport = protector.Encrypt(EmployeeFieldValidation.NormalizeDependantIdentity(dep.IcOrPassport, today)!);
            Stamp(depEntity, !dep.Id.HasValue);
        }
        personal.DependentsCount = validDependantRows.Count;
        Stamp(personal, false);

        // 7. Declaration & Consent
        var declaration = await db.Set<ApplicantDeclaration>().SingleOrDefaultAsync(d => d.ApplicationId == application.Id && d.DeletedAt == null, ct);
        var newDeclaration = declaration == null;
        declaration ??= new ApplicantDeclaration { ApplicationId = application.Id };
        if (newDeclaration) db.Add(declaration);
        declaration.DataConsent = input.DataConsent;
        declaration.CriminalRecordDeclaration = false;
        declaration.MedicalCheckupDeclaration = false;
        declaration.HealthNotes = null; // Sensitive health details are preserved encrypted inside ApplicantFillUpSubmission.ProtectedPayload
        declaration.PrivacyNoticeVersion = "RECRUITMENT_FILLUP_V1";
        declaration.SubmittedIpAddress = string.IsNullOrWhiteSpace(ip) ? null : ip[..Math.Min(ip.Length, 45)];
        declaration.SubmittedAt = Now;
        Stamp(declaration, newDeclaration);

        // 8. Encrypted Submission Payload & Retention Policy
        var payload = JsonSerializer.SerializeToUtf8Bytes(input);
        if (payload.Length > 250_000) throw new EmployeeRuleException(Loc.T("The submitted form is too large. Shorten long text entries."));
        var nextVersion = form.CurrentSubmissionVersion + 1;
        db.Add(new ApplicantFillUpSubmission
        {
            FillUpFormId = form.Id,
            ApplicationId = application.Id,
            VersionNo = nextVersion,
            ProtectedPayload = protection.CreateProtector("Recruitment.FillUpSubmission.v1").Protect(payload),
            SubmittedAt = Now,
            CreatedAt = Now,
            CreatedBy = null
        });

        // Prune older submission versions beyond the latest 3 for retention bounding (soft-delete to preserve audit trail)
        var oldSubmissions = await db.Set<ApplicantFillUpSubmission>()
            .Where(s => s.ApplicationId == application.Id && s.DeletedAt == null)
            .OrderByDescending(s => s.VersionNo)
            .Skip(2)
            .ToListAsync(ct);
        foreach (var oldSub in oldSubmissions)
        {
            oldSub.DeletedAt = Now;
            Stamp(oldSub, false);
        }

        // Clear active draft ciphertext once submitted
        if (form.LatestInvitationId.HasValue)
        {
            var inv = await db.Set<ApplicationInvitation>().SingleOrDefaultAsync(i => i.Id == form.LatestInvitationId.Value && i.DeletedAt == null, ct);
            if (inv != null)
            {
                inv.DraftCiphertext = null;
                Stamp(inv, false);
            }
        }

        form.CurrentSubmissionVersion = nextVersion;
        form.Status = "FILLUP_SUBMITTED";
        form.ProgressPercent = 100;
        form.SubmittedAt = Now;
        form.ReviewedAt = null;
        form.ReadyAt = null;
        Stamp(form, false);
        Stamp(application, false);
    }

    private Task SavePreInterviewSubmissionAsync(JobApplication application, ApplicantFillUpForm form, RecruitmentInput input,
        IDataProtectionProvider protection, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var payload = JsonSerializer.SerializeToUtf8Bytes(input);
        if (payload.Length > 250_000) throw new EmployeeRuleException(Loc.T("The submitted form is too large. Shorten long text entries."));
        var nextVersion = form.CurrentSubmissionVersion + 1;
        db.Add(new ApplicantFillUpSubmission { FillUpFormId = form.Id, ApplicationId = application.Id, VersionNo = nextVersion,
            ProtectedPayload = protection.CreateProtector("Recruitment.FillUpSubmission.v1").Protect(payload), SubmittedAt = Now, CreatedAt = Now, CreatedBy = null });
        form.CurrentSubmissionVersion = nextVersion; form.Status = "FILLUP_SUBMITTED"; form.ProgressPercent = 100;
        form.SubmittedAt = Now; form.ReviewedAt = null; form.ReadyAt = null;
        Stamp(form, false); Stamp(application, false);
        // Do not rewrite personal details, salary, CV, history or the original consent.
        return Task.CompletedTask;
    }

    /// <summary>Loads full candidate form review data from normalized application records and any encrypted fill-up submission snapshot, redacting sensitive PII when unauthorized.</summary>
    public async Task<CandidateReviewLoadResult> LoadCandidateReviewAsync(
        JobApplication application,
        IReadOnlyList<ReferenceValue> references,
        bool includeSensitive,
        IDataProtectionProvider protection,
        CancellationToken ct)
    {
        string? RefName(long? id) => id.HasValue && id.Value > 0 ? references.FirstOrDefault(r => r.Id == id.Value)?.ValueName : null;
        string? UnprotectPersonal(byte[]? ciphertext)
        {
            if (ciphertext == null) return null;
            try { return System.Text.Encoding.UTF8.GetString(protection.CreateProtector("HRMS.PersonalData.v1").Unprotect(ciphertext)); }
            catch (System.Security.Cryptography.CryptographicException) { return null; }
        }

        var personal = await db.Set<ApplicantPersonalDetail>().AsNoTracking()
            .SingleAsync(p => p.ApplicationId == application.Id && p.DeletedAt == null, ct);
        var declaration = await db.Set<ApplicantDeclaration>().AsNoTracking()
            .SingleOrDefaultAsync(d => d.ApplicationId == application.Id && d.DeletedAt == null, ct);

        var input = new RecruitmentInput
        {
            FullName = personal.FullName,
            PreferredName = personal.PreferredName,
            PlaceOfBirth = personal.PlaceOfBirth,
            AcademicHonors = personal.AcademicHonors,
            GenderId = personal.GenderId,
            NationalityId = personal.NationalityId,
            RaceId = personal.RaceId,
            ReligionId = personal.ReligionId,
            MaritalStatusId = personal.MaritalStatusId,
            NoticePeriodDays = application.NoticePeriodDays,
            AvailabilityDate = application.AvailabilityDate,
            CoverNote = application.CoverNote,
            SourceId = application.SourceId,
            VacancySource = RefName(application.SourceId),
            DataConsent = declaration?.DataConsent ?? false,
            InformationDeclaration = declaration?.SubmittedAt != null,
            PrivacyNoticeVersion = declaration?.PrivacyNoticeVersion,
            Education = await db.Set<ApplicantEducation>().AsNoTracking()
                .Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                .Select(e => new EducationInput
                {
                    Id = e.Id,
                    Institution = e.Institution,
                    EducationLevelId = e.EducationLevelId,
                    FieldOfStudy = e.FieldOfStudy,
                    GradeOrCgpa = e.GradeOrCgpa,
                    StartYear = e.StartYear,
                    EndYear = e.EndYear,
                    HonorsAwards = e.HonorsAwards
                }).ToListAsync(ct),
            Employment = await db.Set<ApplicantEmploymentHistory>().AsNoTracking()
                .Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                .Select(e => new EmploymentInput
                {
                    Id = e.Id,
                    CompanyName = e.CompanyName,
                    Position = e.Position,
                    StartDate = e.StartDate,
                    EndDate = e.EndDate,
                    CommencingSalary = includeSensitive ? e.CommencingSalary : null,
                    LastSalary = includeSensitive ? e.LastSalary : null,
                    ReasonForLeaving = e.ReasonForLeaving
                }).ToListAsync(ct),
            References = await db.Set<ApplicantReference>().AsNoTracking()
                .Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                .Select(e => new RefereeInput
                {
                    Id = e.Id,
                    RefereeName = e.RefereeName,
                    Relationship = e.Relationship,
                    ContactNo = includeSensitive ? e.ContactNo : null,
                    Email = includeSensitive ? e.Email : null,
                    CompanyName = e.CompanyName,
                    Occupation = e.Occupation,
                    YearsKnown = e.YearsKnown,
                    ConsentObtained = e.ConsentObtained
                }).ToListAsync(ct)
        };

        var rawEmergencyContacts = await db.Set<ApplicantEmergencyContact>().AsNoTracking()
            .Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
            .OrderByDescending(e => e.IsPrimary)
            .ToListAsync(ct);

        var emergencyContacts = includeSensitive
            ? rawEmergencyContacts
            : rawEmergencyContacts.Select(e => new ApplicantEmergencyContact
            {
                Id = e.Id,
                ApplicationId = e.ApplicationId,
                ContactName = e.ContactName,
                Relationship = e.Relationship,
                RelationshipId = e.RelationshipId,
                ContactNo = string.Empty,
                Email = null,
                IsPrimary = e.IsPrimary
            }).ToList();

        var documents = await db.Set<ApplicantDocument>().AsNoTracking()
            .Where(d => d.ApplicationId == application.Id && d.DeletedAt == null)
            .OrderByDescending(d => d.UploadedAt)
            .ToListAsync(ct);
        var currentCvDocumentId = documents.FirstOrDefault(d => d.Metadata != null && d.Metadata.Contains("\"kind\":\"CV\""))?.Id;

        var fillUpForm = await db.Set<ApplicantFillUpForm>().AsNoTracking()
            .SingleOrDefaultAsync(f => f.ApplicationId == application.Id && f.DeletedAt == null, ct);
        var submissions = await db.Set<ApplicantFillUpSubmission>().AsNoTracking()
            .Where(s => s.ApplicationId == application.Id && s.DeletedAt == null)
            .OrderByDescending(s => s.VersionNo)
            .ToListAsync(ct);

        if (includeSensitive)
        {
            input.PersonalEmail = personal.PersonalEmail;
            input.MobileNo = personal.MobileNo;
            input.IdentityNumber = UnprotectPersonal(personal.EncryptedNricOrPassport);
            input.PassportNumber = UnprotectPersonal(personal.EncryptedPassportNo);
            input.DateOfBirth = personal.DateOfBirth;
            input.PassportExpiryDate = personal.PassportExpiryDate;
            input.WorkPassType = personal.WorkPassType;
            input.WorkPassExpiryDate = personal.WorkPassExpiryDate;
            input.Address = personal.Address;
            input.AddressCity = personal.AddressCity;
            input.AddressPostcode = personal.AddressPostcode;
            input.AddressState = personal.AddressState;
            input.AddressCountry = personal.AddressCountry;
            input.PermanentAddress = personal.PermanentAddress;
            input.ExpectedSalary = application.ExpectedSalary;

            var dependants = await db.Set<ApplicantDependent>().AsNoTracking()
                .Where(d => d.ApplicationId == application.Id && d.DeletedAt == null)
                .OrderBy(d => d.Id)
                .ToListAsync(ct);
            input.Dependants = dependants.Select(d => new DependantInput
            {
                Id = d.Id,
                FullName = d.FullName,
                RelationshipId = d.RelationshipId,
                DateOfBirth = d.DateOfBirth,
                IcOrPassport = UnprotectPersonal(d.EncryptedIcOrPassport)
            }).ToList();

            var statutory = await db.Set<ApplicantStatutoryInfo>().AsNoTracking()
                .SingleOrDefaultAsync(s => s.ApplicationId == application.Id && s.DeletedAt == null, ct);
            if (statutory != null)
            {
                input.BankId = statutory.BankId;
                input.BankName = RefName(statutory.BankId);
                input.BankAccountHolderName = statutory.AccountHolderName;
                input.BankAccountNumber = UnprotectPersonal(statutory.EncryptedBankAccountNo) ?? statutory.BankAccountNoLast4;
                input.EpfNo = UnprotectPersonal(statutory.EncryptedEpfNo);
                input.SocsoNo = UnprotectPersonal(statutory.EncryptedSocsoNo);
                input.IncomeTaxNo = UnprotectPersonal(statutory.EncryptedIncomeTaxNo);
                input.TaxResidencyId = statutory.TaxResidencyId;
            }
        }

        string? decryptionError = null;
        var latest = submissions.FirstOrDefault();
        if (latest != null)
        {
            try
            {
                var snapshot = JsonSerializer.Deserialize<RecruitmentInput>(
                    protection.CreateProtector("Recruitment.FillUpSubmission.v1").Unprotect(latest.ProtectedPayload));
                if (snapshot != null)
                {
                    input.PreferredName = snapshot.PreferredName ?? input.PreferredName;
                    input.PlaceOfBirth = snapshot.PlaceOfBirth ?? input.PlaceOfBirth;
                    input.GenderId = snapshot.GenderId ?? input.GenderId;
                    input.NationalityId = snapshot.NationalityId ?? input.NationalityId;
                    input.RaceId = snapshot.RaceId ?? input.RaceId;
                    input.ReligionId = snapshot.ReligionId ?? input.ReligionId;
                    input.MaritalStatusId = snapshot.MaritalStatusId ?? input.MaritalStatusId;
                    input.NoticePeriodDays = snapshot.NoticePeriodDays ?? input.NoticePeriodDays;
                    input.AvailabilityDate = snapshot.AvailabilityDate ?? input.AvailabilityDate;
                    input.PreInterview = snapshot.PreInterview;
                    input.TechnicalRatings = snapshot.TechnicalRatings;
                    input.FamilyMembers = snapshot.FamilyMembers;
                    input.ProfessionalMemberships = snapshot.ProfessionalMemberships;
                    input.CurrentlyPursuingCourse = snapshot.CurrentlyPursuingCourse;
                    input.PursuingCourseDetails = snapshot.PursuingCourseDetails;
                    input.AcademicHonors = snapshot.AcademicHonors ?? input.AcademicHonors;
                    input.CurrentEmployment = snapshot.CurrentEmployment;
                    input.Health = snapshot.Health;
                    input.LanguagesProficiency = snapshot.LanguagesProficiency;
                    input.OtherInfo = snapshot.OtherInfo;
                    input.VacancySource = snapshot.VacancySource ?? input.VacancySource;
                    input.VacancySourceOther = snapshot.VacancySourceOther;
                    input.Skills = snapshot.Skills;
                    input.Certifications = snapshot.Certifications;
                    input.Qualifications = snapshot.Qualifications;
                    input.Languages = snapshot.Languages;
                    input.InformationDeclaration = snapshot.InformationDeclaration;
                    input.DataConsent = snapshot.DataConsent;
                    input.PrivacyNoticeVersion = snapshot.PrivacyNoticeVersion ?? input.PrivacyNoticeVersion;

                    if (includeSensitive)
                    {
                        input.FullName = snapshot.FullName ?? input.FullName;
                        input.PersonalEmail = snapshot.PersonalEmail ?? input.PersonalEmail;
                        input.MobileNo = snapshot.MobileNo ?? input.MobileNo;
                        input.HomePhone = snapshot.HomePhone;
                        input.IdentityNumber = snapshot.IdentityNumber ?? input.IdentityNumber;
                        input.PassportNumber = snapshot.PassportNumber ?? input.PassportNumber;
                        input.OldIdentityCardNo = snapshot.OldIdentityCardNo;
                        input.DateOfBirth = snapshot.DateOfBirth ?? input.DateOfBirth;
                        input.Age = snapshot.Age;
                        input.PassportExpiryDate = snapshot.PassportExpiryDate ?? input.PassportExpiryDate;
                        input.WorkPassType = snapshot.WorkPassType ?? input.WorkPassType;
                        input.WorkPassExpiryDate = snapshot.WorkPassExpiryDate ?? input.WorkPassExpiryDate;
                        input.Address = snapshot.Address ?? input.Address;
                        input.AddressPostcode = snapshot.AddressPostcode ?? input.AddressPostcode;
                        input.AddressCity = snapshot.AddressCity ?? input.AddressCity;
                        input.AddressState = snapshot.AddressState ?? input.AddressState;
                        input.AddressCountry = snapshot.AddressCountry ?? input.AddressCountry;
                        input.PermanentAddress = snapshot.PermanentAddress ?? input.PermanentAddress;
                        input.CorrespondencePostcode = snapshot.CorrespondencePostcode;
                        input.EpfNo = snapshot.EpfNo ?? input.EpfNo;
                        input.SocsoNo = snapshot.SocsoNo ?? input.SocsoNo;
                        input.IncomeTaxNo = snapshot.IncomeTaxNo ?? input.IncomeTaxNo;
                        input.TaxResidencyId = snapshot.TaxResidencyId ?? input.TaxResidencyId;
                        input.BankId = snapshot.BankId ?? input.BankId;
                        input.BankName = snapshot.BankName ?? input.BankName;
                        input.BankAccountNumber = snapshot.BankAccountNumber ?? input.BankAccountNumber;
                        input.BankAccountHolderName = snapshot.BankAccountHolderName ?? input.BankAccountHolderName;
                        input.ExpectedSalary = snapshot.ExpectedSalary ?? input.ExpectedSalary;
                        if (input.Dependants.Count == 0 && snapshot.Dependants is { Count: > 0 })
                        {
                            input.Dependants = snapshot.Dependants;
                        }
                    }
                    else if (input.CurrentEmployment != null)
                    {
                        input.CurrentEmployment.BasicSalary = null;
                        input.CurrentEmployment.Allowance = null;
                        input.CurrentEmployment.ContactPersonAndNo = null;
                    }
                }
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
            {
                decryptionError = Loc.T("The latest protected submission could not be opened. Check the shared Data Protection keys.");
            }
        }

        return new CandidateReviewLoadResult
        {
            Input = input,
            EmergencyContacts = emergencyContacts,
            Documents = documents,
            CurrentCvDocumentId = currentCvDocumentId,
            FillUpForm = fillUpForm,
            Submissions = submissions,
            DecryptionError = decryptionError
        };
    }
}
