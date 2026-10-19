using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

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
                throw new EmployeeRuleException("Only an active shortlisted candidate can receive the employee fill-up form.");
            if (await db.Set<ApplicantFillUpForm>().AnyAsync(x => x.ApplicationId == application.Id && x.DeletedAt == null, ct))
                throw new EmployeeRuleException("This candidate already has an employee fill-up form. Open it from the Employee Fill-Up Forms tab.");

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
            ?? throw new EmployeeRuleException("Employee fill-up form is unavailable in this company.");
        Version(form, input.RowVersion);
        var application = await ApplicationAsync(form.ApplicationId, ct);
        var action = (input.Action ?? "").Trim().ToUpperInvariant();
        var previous = form.Status;

        if (action == "RESEND")
        {
            if (!FillUpOpenStatuses.Contains(form.Status) || await CodeAsync(application.StatusId, ct) != "SHORTLISTED")
                throw new EmployeeRuleException("Only an outstanding employee fill-up form can be resent.");
            await IssueFillUpLinkAsync(form, application, ct);
            form.InvitedAt = Now;
        }
        else if (action == "REVOKE")
        {
            if (!FillUpOpenStatuses.Contains(form.Status))
                throw new EmployeeRuleException("Only an outstanding employee fill-up link can be revoked.");
            await RevokeFillUpLinksAsync(application.Id, ct);
            form.LatestInvitationId = null;
        }
        else if (action is "CORRECTION" or "REOPEN")
        {
            if (form.Status != "FILLUP_SUBMITTED")
                throw new EmployeeRuleException("Only the latest submitted form can be reopened for correction.");
            if (string.IsNullOrWhiteSpace(input.Reason))
                throw new EmployeeRuleException("Enter the correction required before reopening the form.");
            form.Status = "FILLUP_CORRECTION_REQUIRED";
            form.CorrectionReason = input.Reason.Trim();
            form.ReviewedAt = Now;
            await IssueFillUpLinkAsync(form, application, ct);
        }
        else if (action == "READY")
        {
            if (form.Status != "FILLUP_SUBMITTED" || form.CurrentSubmissionVersion < 1)
                throw new EmployeeRuleException("Review the latest submitted form before marking it ready for interview.");
            if (!await db.Set<ApplicantFillUpSubmission>().AnyAsync(s => s.FillUpFormId == form.Id
                && s.VersionNo == form.CurrentSubmissionVersion && s.DeletedAt == null, ct))
                throw new EmployeeRuleException("The latest immutable submission is unavailable. Contact the system administrator.");
            form.Status = "READY_FOR_INTERVIEW";
            form.CorrectionReason = null;
            form.ReviewedAt = form.ReadyAt = Now;
            await RevokeFillUpLinksAsync(application.Id, ct);
            await MoveApplicationAsync(application, "READY_FOR_INTERVIEW", "Employee fill-up form reviewed and approved.", ct);
        }
        else throw new EmployeeRuleException("Choose a valid employee fill-up action.");

        Stamp(form, false);
        AddHistory(application.Id, null, previous, form.Status,
            action is "CORRECTION" or "REOPEN" ? input.Reason : $"Employee fill-up action: {action}.");
        audit.Record("Employee fill-up form", AuditAction.Update, form.Id, "Employee fill-up workflow updated.",
            new { companyId = Company, applicationId = application.Id, action, oldStatus = previous, newStatus = form.Status });
        return true;
    }, ct);

    private async Task IssueFillUpLinkAsync(ApplicantFillUpForm form, JobApplication application, CancellationToken ct)
    {
        if (messaging == null) throw new EmployeeRuleException("Recruitment messaging is unavailable.");
        _ = await messaging.InviteAsync(Company, application, "FILLUP", null, ct);
        await db.SaveChangesAsync(ct);
        var invitation = await db.Set<ApplicationInvitation>().Where(i => i.ApplicationId == application.Id && i.Purpose == "FILLUP"
            && i.DeletedAt == null && i.RevokedAt == null && i.ConsumedAt == null).OrderByDescending(i => i.Id).FirstAsync(ct);
        var priorDraft = await db.Set<ApplicationInvitation>().AsNoTracking().Where(i => i.ApplicationId == application.Id && i.Purpose == "FILLUP"
            && i.Id != invitation.Id && i.DeletedAt == null && i.DraftCiphertext != null).OrderByDescending(i => i.Id)
            .Select(i => i.DraftCiphertext).FirstOrDefaultAsync(ct);
        if(priorDraft!=null)invitation.DraftCiphertext=priorDraft;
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
        return new RecruitmentInput
        {
            FullName = personal.FullName,
            PreferredName = personal.PreferredName,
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
            CoverNote = application.CoverNote,
            DataConsent = declaration?.DataConsent ?? false,
            PrivacyNoticeVersion = "RECRUITMENT_FILLUP_V1",
            Education = await db.Set<ApplicantEducation>().AsNoTracking().Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                .Select(e => new EducationInput { Id=e.Id, EducationLevelId=e.EducationLevelId, Institution=e.Institution,
                    FieldOfStudy=e.FieldOfStudy, GradeOrCgpa=e.GradeOrCgpa, StartYear=e.StartYear, EndYear=e.EndYear }).ToListAsync(ct),
            Employment = await db.Set<ApplicantEmploymentHistory>().AsNoTracking().Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                .Select(e => new EmploymentInput { Id=e.Id, CompanyName=e.CompanyName, Position=e.Position, StartDate=e.StartDate,
                    EndDate=e.EndDate, LastSalary=e.LastSalary, ReasonForLeaving=e.ReasonForLeaving }).ToListAsync(ct),
            References = await db.Set<ApplicantReference>().AsNoTracking().Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                .Select(e => new RefereeInput { Id=e.Id, RefereeName=e.RefereeName, Relationship=e.Relationship, ContactNo=e.ContactNo,
                    Email=e.Email, CompanyName=e.CompanyName, ConsentObtained=e.ConsentObtained }).ToListAsync(ct),
            EmergencyContacts = await db.Set<ApplicantEmergencyContact>().AsNoTracking().Where(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                .Select(e => new EmergencyContactInput { Id=e.Id, ContactName=e.ContactName, Relationship=e.Relationship,
                    RelationshipId=e.RelationshipId, ContactNo=e.ContactNo, Email=e.Email, IsPrimary=e.IsPrimary }).ToListAsync(ct)
        };
    }

    private static int FillUpProgress(RecruitmentInput input, bool hasDocument)
    {
        if (input.PreInterview != null) return PreInterviewQuestionnaire.Progress(input);
        var completed = new[]
        {
            !string.IsNullOrWhiteSpace(input.FullName),
            !string.IsNullOrWhiteSpace(input.PersonalEmail),
            !string.IsNullOrWhiteSpace(input.MobileNo),
            !string.IsNullOrWhiteSpace(input.Address),
            !string.IsNullOrWhiteSpace(input.PermanentAddress),
            input.EmergencyContacts.Any(x => !string.IsNullOrWhiteSpace(x.ContactName) && !string.IsNullOrWhiteSpace(x.ContactNo)),
            input.AvailabilityDate.HasValue,
            hasDocument,
            input.InformationDeclaration,
            input.DataConsent
        }.Count(value => value);
        return completed * 10;
    }

    private async Task SaveFillUpDataAsync(JobApplication application, ApplicantFillUpForm form, RecruitmentInput input,
        IDataProtectionProvider protection, string? ip, CancellationToken ct)
    {
        if (input.PreInterview != null)
        {
            var errors = PreInterviewQuestionnaire.Errors(input, true);
            if (errors.Count > 0) throw new RecruitmentFieldRuleException(errors.First().Key, errors.First().Value);
            await SavePreInterviewSubmissionAsync(application, form, input, protection, ct);
            return;
        }
        ClearPreHire(input);
        if (input.EmergencyContacts.Count > 10 || input.Education.Count > 30 || input.Employment.Count > 30 || input.References.Count > 20)
            throw new EmployeeRuleException("Use at most 10 emergency contacts, 30 education and employment entries, and 20 references.");
        if (string.IsNullOrWhiteSpace(input.FullName)) throw new EmployeeRuleException("Full name is required.");
        if (!new EmailAddressAttribute().IsValid(input.PersonalEmail)) throw new EmployeeRuleException("Enter a valid personal email address.");
        if (string.IsNullOrWhiteSpace(input.MobileNo) || !System.Text.RegularExpressions.Regex.IsMatch(input.MobileNo, @"^[0-9+()\- ]{6,50}$"))
            throw new EmployeeRuleException("Enter a valid mobile number.");
        if (string.IsNullOrWhiteSpace(input.Address) || string.IsNullOrWhiteSpace(input.PermanentAddress))
            throw new EmployeeRuleException("Current and permanent addresses are required.");
        if (!input.AvailabilityDate.HasValue) throw new EmployeeRuleException("Availability date is required.");
        if (input.NoticePeriodDays < 0 || input.ExpectedSalary < 0) throw new EmployeeRuleException("Review the notice period and expected salary.");
        if (!input.InformationDeclaration || !input.DataConsent)
            throw new EmployeeRuleException("Confirm the information declaration and recruitment privacy consent.");
        if (!input.EmergencyContacts.Any(x => !string.IsNullOrWhiteSpace(x.ContactName)))
            throw new EmployeeRuleException("Add at least one emergency contact.");
        if (!await db.Set<ApplicantDocument>().AnyAsync(d => d.ApplicationId == application.Id && d.DeletedAt == null
            && d.Metadata != null && d.Metadata.Contains("CV"), ct))
            throw new EmployeeRuleException("Upload a current CV before submitting.");

        var personal = await db.Set<ApplicantPersonalDetail>().SingleAsync(p => p.ApplicationId == application.Id && p.DeletedAt == null, ct);
        personal.FullName = input.FullName.Trim();
        personal.PreferredName = input.PreferredName?.Trim();
        personal.PersonalEmail = input.PersonalEmail!.Trim();
        personal.MobileNo = input.MobileNo.Trim();
        personal.Address = input.Address.Trim();
        personal.AddressCity = input.AddressCity?.Trim();
        personal.AddressPostcode = input.AddressPostcode?.Trim();
        personal.AddressState = input.AddressState?.Trim();
        personal.AddressCountry = input.AddressCountry?.Trim();
        personal.PermanentAddress = input.PermanentAddress.Trim();
        Stamp(personal, false);
        application.ExpectedSalary = input.ExpectedSalary;
        application.NoticePeriodDays = input.NoticePeriodDays;
        application.CoverNote = input.CoverNote;
        Stamp(application, false);

        await SaveBackgroundAsync(application.Id, input, ct);
        var retained = input.EmergencyContacts.Where(x => x.Id.HasValue && !string.IsNullOrWhiteSpace(x.ContactName)).Select(x => x.Id!.Value).ToArray();
        foreach (var removed in await db.Set<ApplicantEmergencyContact>().Where(x => x.ApplicationId == application.Id
            && x.DeletedAt == null && !retained.Contains(x.Id)).ToListAsync(ct))
        { removed.DeletedAt = Now; Stamp(removed, false); }
        var primarySet = false;
        foreach (var row in input.EmergencyContacts.Where(x => !string.IsNullOrWhiteSpace(x.ContactName)))
        {
            if (!row.RelationshipId.HasValue || string.IsNullOrWhiteSpace(row.ContactNo)
                || !System.Text.RegularExpressions.Regex.IsMatch(row.ContactNo, @"^[0-9+()\- ]{6,50}$")
                || (!string.IsNullOrWhiteSpace(row.Email) && !new EmailAddressAttribute().IsValid(row.Email)))
                throw new EmployeeRuleException("Complete each emergency contact with a name, relationship and valid phone number.");
            var entity = row.Id.HasValue
                ? await db.Set<ApplicantEmergencyContact>().SingleOrDefaultAsync(x => x.Id == row.Id && x.ApplicationId == application.Id && x.DeletedAt == null, ct)
                    ?? throw new EmployeeRuleException("An emergency contact entry is unavailable.")
                : new ApplicantEmergencyContact { ApplicationId = application.Id };
            if (!row.Id.HasValue) db.Add(entity);
            await ValidateRefAsync(row.RelationshipId, "RELATIONSHIP", ct);
            entity.ContactName = row.ContactName!.Trim(); entity.RelationshipId = row.RelationshipId;
            entity.Relationship = await db.ReferenceValues.Where(r=>r.Id==row.RelationshipId).Select(r=>r.ValueName).SingleAsync(ct); entity.ContactNo = row.ContactNo.Trim();
            entity.Email = row.Email?.Trim(); entity.IsPrimary = row.IsPrimary && !primarySet; primarySet |= entity.IsPrimary;
            Stamp(entity, !row.Id.HasValue);
        }
        if (!primarySet)
        {
            var first = db.ChangeTracker.Entries<ApplicantEmergencyContact>().Select(e => e.Entity)
                .FirstOrDefault(e => e.ApplicationId == application.Id && e.DeletedAt == null)
                ?? await db.Set<ApplicantEmergencyContact>().FirstAsync(e => e.ApplicationId == application.Id && e.DeletedAt == null, ct);
            first.IsPrimary = true;
        }

        var declaration = await db.Set<ApplicantDeclaration>().SingleOrDefaultAsync(d => d.ApplicationId == application.Id && d.DeletedAt == null, ct);
        var newDeclaration = declaration == null;
        declaration ??= new ApplicantDeclaration { ApplicationId = application.Id };
        if (newDeclaration) db.Add(declaration);
        declaration.DataConsent = input.DataConsent;
        declaration.PrivacyNoticeVersion = "RECRUITMENT_FILLUP_V1";
        declaration.SubmittedIpAddress = string.IsNullOrWhiteSpace(ip) ? null : ip[..Math.Min(ip.Length, 45)];
        declaration.SubmittedAt = Now;
        Stamp(declaration, newDeclaration);

        var payload = JsonSerializer.SerializeToUtf8Bytes(input);
        if (payload.Length > 250_000) throw new EmployeeRuleException("The submitted form is too large. Shorten long text entries.");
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
        form.CurrentSubmissionVersion = nextVersion;
        form.Status = "FILLUP_SUBMITTED";
        form.ProgressPercent = 100;
        form.SubmittedAt = Now;
        form.ReviewedAt = null;
        form.ReadyAt = null;
        Stamp(form, false);
    }

    private Task SavePreInterviewSubmissionAsync(JobApplication application, ApplicantFillUpForm form, RecruitmentInput input,
        IDataProtectionProvider protection, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var payload = JsonSerializer.SerializeToUtf8Bytes(input);
        if (payload.Length > 250_000) throw new EmployeeRuleException("The submitted form is too large. Shorten long text entries.");
        var nextVersion = form.CurrentSubmissionVersion + 1;
        db.Add(new ApplicantFillUpSubmission { FillUpFormId = form.Id, ApplicationId = application.Id, VersionNo = nextVersion,
            ProtectedPayload = protection.CreateProtector("Recruitment.FillUpSubmission.v1").Protect(payload), SubmittedAt = Now, CreatedAt = Now, CreatedBy = null });
        form.CurrentSubmissionVersion = nextVersion; form.Status = "FILLUP_SUBMITTED"; form.ProgressPercent = 100;
        form.SubmittedAt = Now; form.ReviewedAt = null; form.ReadyAt = null;
        Stamp(form, false); Stamp(application, false);
        // Do not rewrite personal details, salary, CV, history or the original consent.
        return Task.CompletedTask;
    }
}
