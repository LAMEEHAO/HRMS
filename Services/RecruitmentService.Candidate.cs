using System.Text;
using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record CandidateInvitationView(string Purpose, string Name, string Vacancy, string Company, RecruitmentInput Input,
    decimal? Salary, DateOnly? StartDate, DateOnly? OfferExpiry, string? EmploymentType, int DocumentCount,
    string? WorkflowStatus = null, string? CorrectionReason = null, DateTimeOffset? LinkExpiresAt = null, int SubmissionVersion = 0,
    RecruitmentInput? ApplicationInput = null, bool IsPreview = false);

public sealed partial class RecruitmentService
{
    private sealed record PublicFillUpPreviewToken(long CompanyId, long FormId, long ApplicationId, long ExpiresAtUnix);
    private const string PublicFillUpPreviewPurpose = "Recruitment.FillUpPreview.v1";

    public async Task<string> CreateFillUpPreviewTokenAsync(long formId, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (security != null)
        {
            await security.RequireAsync("view", ct);
            await security.RequireAsync("sensitive", ct);
        }
        var form = await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == formId && f.DeletedAt == null
            && db.Set<JobApplication>().Any(a => a.Id == f.ApplicationId && a.AppliedCompanyId == Company && a.DeletedAt == null), ct)
            ?? throw new EmployeeRuleException("Employee fill-up form is unavailable in this company.");
        var expiry = DateTimeOffset.UtcNow.AddDays(7);
        var payload = JsonSerializer.Serialize(new PublicFillUpPreviewToken(Company, form.Id, form.ApplicationId, expiry.ToUnixTimeSeconds()));
        return WebEncoders.Base64UrlEncode(protection.CreateProtector(PublicFillUpPreviewPurpose).Protect(Encoding.UTF8.GetBytes(payload)));
    }

    public async Task<string> CreateFillUpPreviewTokenForApplicationAsync(long applicationId, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (security != null)
        {
            await security.RequireAsync("view", ct);
            await security.RequireAsync("sensitive", ct);
        }
        var app = await db.Set<JobApplication>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == applicationId && a.AppliedCompanyId == Company && a.DeletedAt == null && a.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException("This application is unavailable in this company.");
        var form = await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleOrDefaultAsync(f => f.ApplicationId == applicationId && f.DeletedAt == null, ct);
        var expiry = DateTimeOffset.UtcNow.AddDays(7);
        var payload = JsonSerializer.Serialize(new PublicFillUpPreviewToken(Company, form?.Id ?? 0, app.Id, expiry.ToUnixTimeSeconds()));
        return WebEncoders.Base64UrlEncode(protection.CreateProtector(PublicFillUpPreviewPurpose).Protect(Encoding.UTF8.GetBytes(payload)));
    }

    private PublicFillUpPreviewToken? ReadFillUpPreviewToken(string token, IDataProtectionProvider protection)
    {
        try
        {
            var bytes = WebEncoders.Base64UrlDecode(token);
            var json = Encoding.UTF8.GetString(protection.CreateProtector(PublicFillUpPreviewPurpose).Unprotect(bytes));
            var payload = JsonSerializer.Deserialize<PublicFillUpPreviewToken>(json);
            if (payload != null && payload.ExpiresAtUnix >= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                return payload;
        }
        catch
        {
        }
        return null;
    }

    public Task<List<ReferenceValue>> CandidateReferencesAsync(string token, CancellationToken ct) => CandidateReferencesAsync(token, null, ct);

    public async Task<List<ReferenceValue>> CandidateReferencesAsync(string token, IDataProtectionProvider? dataProtection, CancellationToken ct)
    {
        long companyId;
        if (dataProtection != null && ReadFillUpPreviewToken(token, dataProtection) is { } preview)
        {
            companyId = preview.CompanyId;
        }
        else if(dataProtection!=null&&ReadPublicApplicationPreviewToken(token,dataProtection) is{} applicationPreview)
        {
            companyId=applicationPreview.CompanyId;
        }
        else
        {
            var (_, a) = await InvitationAsync(token, ct);
            companyId = a.AppliedCompanyId;
        }
        return await db.ReferenceValues.AsNoTracking().Include(r => r.ReferenceType).Where(r => r.DeletedAt == null && r.IsActive && (r.CompanyId == null || r.CompanyId == companyId) && new[] { "EDUCATION_LEVEL", "GENDER", "RACE", "RELIGION", "NATIONALITY", "MARITAL_STATUS", "TAX_RESIDENCY", "RELATIONSHIP" }.Contains(r.ReferenceType.TypeCode)).OrderBy(r => r.SortOrder).ToListAsync(ct);
    }
    private async Task<(ApplicationInvitation Invitation, JobApplication Application)> InvitationAsync(string token, CancellationToken ct)
    {
        if (token.Length is < 32 or > 128) throw new EmployeeRuleException("This link is invalid or expired. Please contact HR for a new invitation.");
        var hash = RecruitmentMessaging.Hash(token);
        var now=DateTimeOffset.UtcNow;
        var invitation = await db.Set<ApplicationInvitation>().SingleOrDefaultAsync(x => x.TokenHash == hash && x.DeletedAt == null && x.ConsumedAt == null && x.RevokedAt == null && x.ExpiresAt > now, ct)
            ?? throw new EmployeeRuleException("This link is invalid, expired or already submitted. Please contact HR for help.");
        if (invitation.Purpose is not ("APPLICATION" or "FILLUP" or "OFFER" or "PREHIRE"))
            throw new EmployeeRuleException("This link does not permit access to candidate details or document changes.");
        var app = await db.Set<JobApplication>().SingleOrDefaultAsync(a => a.Id == invitation.ApplicationId && a.DeletedAt == null && a.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException("This application is unavailable.");
        var vacancy=await db.Set<JobVacancy>().SingleOrDefaultAsync(v=>v.Id==app.VacancyId&&v.CompanyId==app.AppliedCompanyId&&v.DeletedAt==null,ct);
        if(!await db.Companies.AnyAsync(c=>c.Id==app.AppliedCompanyId&&c.IsActive&&c.DeletedAt==null,ct)||vacancy==null||vacancy.ArchivedAt!=null)
            throw new EmployeeRuleException("This invitation is no longer available. Please contact HR.");
        var stage = await CodeAsync(app.StatusId, ct);
        if (RecruitmentRules.IsClosed(stage) || (invitation.Purpose == "APPLICATION" && stage != "INVITED")) throw new EmployeeRuleException("This invitation is no longer available.");
        if(invitation.Purpose=="APPLICATION")
        {
            var today=companyTime==null?DateOnly.FromDateTime(DateTime.UtcNow):await companyTime.GetTodayForCompanyAsync(app.AppliedCompanyId,ct);
            var vacancyStatus=await db.ReferenceValues.Where(r=>r.Id==vacancy.StatusId).Select(r=>r.ValueCode).SingleAsync(ct);
            if(!vacancy.IsActive||vacancyStatus!="OPEN"||vacancy.ClosingDate<today)
                throw new EmployeeRuleException("This vacancy is closed and is no longer accepting applications. Please contact HR.");
        }
        if (invitation.Purpose is "OFFER" or "PREHIRE")
        {
            var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.Id == invitation.OfferId && o.ApplicationId == app.Id && o.DeletedAt == null, ct);
            if (offer == null || offer.ArchivedAt != null || await CodeAsync(offer.StatusId, ct) != (invitation.Purpose == "OFFER" ? "SENT" : "ACCEPTED")) throw new EmployeeRuleException("This invitation is no longer available.");
        }
        if (invitation.Purpose == "FILLUP")
        {
            if (stage != "SHORTLISTED") throw new EmployeeRuleException("This employee fill-up invitation is no longer available.");
            var form = await db.Set<ApplicantFillUpForm>().SingleOrDefaultAsync(f => f.ApplicationId == app.Id && f.DeletedAt == null, ct);
            if (form == null || form.ArchivedAt != null || !FillUpOpenStatuses.Contains(form.Status) || form.LatestInvitationId != invitation.Id)
                throw new EmployeeRuleException("This employee fill-up invitation is no longer available. Please contact HR for a fresh link.");
        }
        return (invitation, app);
    }
    private async Task<CandidateInvitationView> FillUpPreviewCandidateViewAsync(PublicFillUpPreviewToken preview, IDataProtectionProvider dataProtection, CancellationToken ct)
    {
        var app = await db.Set<JobApplication>().SingleOrDefaultAsync(a => a.Id == preview.ApplicationId && a.AppliedCompanyId == preview.CompanyId && a.DeletedAt == null && a.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException("This application is unavailable.");
        var form = preview.FormId > 0
            ? await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == preview.FormId && f.ApplicationId == app.Id && f.DeletedAt == null, ct)
            : await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleOrDefaultAsync(f => f.ApplicationId == app.Id && f.DeletedAt == null, ct);
        var p = await db.Set<ApplicantPersonalDetail>().AsNoTracking().SingleAsync(p => p.ApplicationId == app.Id && p.DeletedAt == null, ct);
        var v = await db.Set<JobVacancy>().AsNoTracking().SingleAsync(v => v.Id == app.VacancyId && v.CompanyId == app.AppliedCompanyId && v.DeletedAt == null, ct);
        var companyName = await db.Companies.Where(c => c.Id == app.AppliedCompanyId && c.DeletedAt == null).Select(c => c.CompanyName).SingleAsync(ct);
        var input = await BuildFillUpInputAsync(app, ct);
        var applicationInput = input;
        if (form?.LatestInvitationId.HasValue == true)
        {
            var latestInv = await db.Set<ApplicationInvitation>().SingleOrDefaultAsync(i => i.Id == form.LatestInvitationId.Value && i.DeletedAt == null, ct);
            if (latestInv?.DraftCiphertext != null)
            {
                try { input = JsonSerializer.Deserialize<RecruitmentInput>(dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Unprotect(latestInv.DraftCiphertext)) ?? input; }
                catch { }
            }
        }
        input.RowVersion = form != null ? Convert.ToBase64String(form.RowVersion) : "";
        if (input.PreInterview == null) { input.PreInterview = new(); input.InformationDeclaration = false; }
        var employment = await db.ReferenceValues.Where(r => r.Id == v.EmploymentTypeId).Select(r => r.ValueName).SingleOrDefaultAsync(ct);
        var documentCount = await db.Set<ApplicantDocument>().CountAsync(d => d.ApplicationId == app.Id && d.DeletedAt == null, ct);
        return new("FILLUP", p.FullName, v.Title, companyName, input, null, null, null,
            employment, documentCount, form?.Status ?? "FILLUP_INVITED", form?.CorrectionReason, DateTimeOffset.FromUnixTimeSeconds(preview.ExpiresAtUnix), form?.CurrentSubmissionVersion ?? 0, applicationInput, IsPreview: true);
    }

    public async Task<CandidateInvitationView> CandidateViewAsync(string token, IDataProtectionProvider dataProtection, CancellationToken ct)
    {
        if (ReadFillUpPreviewToken(token, dataProtection) is { } preview)
            return await FillUpPreviewCandidateViewAsync(preview, dataProtection, ct);

        if(ReadPublicApplicationPreviewToken(token,dataProtection) is{} applicationPreview)
        {
            // The second preview page only reads the vacancy and reference data.
            // It never creates an application, invitation, identity, draft or upload.
            var vacancy=await PublicVacancyAsync(token,dataProtection,ct);
            var previewInput=new RecruitmentInput{Status="NEW",PrivacyNoticeVersion="RECRUITMENT_V1",
                Education=[new()],Employment=[new()],References=[new()]};
            return new("APPLICATION","",vacancy.Title,vacancy.Company,previewInput,null,null,null,vacancy.EmploymentType,0,
                LinkExpiresAt:DateTimeOffset.FromUnixTimeSeconds(applicationPreview.ExpiresAtUnix),IsPreview:true);
        }

        var (inv, app) = await InvitationAsync(token, ct);
        var p = await db.Set<ApplicantPersonalDetail>().AsNoTracking().SingleAsync(p => p.ApplicationId == app.Id && p.DeletedAt == null, ct);
        var v = await db.Set<JobVacancy>().AsNoTracking().SingleAsync(v => v.Id == app.VacancyId && v.CompanyId == app.AppliedCompanyId && v.DeletedAt == null, ct);
        var companyName = await db.Companies.Where(c => c.Id == app.AppliedCompanyId && c.DeletedAt == null).Select(c => c.CompanyName).SingleAsync(ct);
        var input = inv.Purpose == "FILLUP" ? await BuildFillUpInputAsync(app, ct)
            : new RecruitmentInput { FullName = p.FullName, PersonalEmail = p.PersonalEmail, MobileNo = p.MobileNo, Status = "NEW", PrivacyNoticeVersion = "RECRUITMENT_V1" };
        var applicationInput = inv.Purpose == "FILLUP" ? input : null;
        if (inv.DraftCiphertext != null)
        {
            try { input = JsonSerializer.Deserialize<RecruitmentInput>(dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Unprotect(inv.DraftCiphertext)) ?? input; }
            catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or JsonException)
            { throw new EmployeeRuleException("The saved draft cannot be opened safely. Contact HR to review the record and encryption keys; your saved information has not been overwritten."); }
        }
        input.RowVersion=Convert.ToBase64String(inv.RowVersion);
        if (inv.Purpose == "FILLUP" && input.PreInterview == null) { input.PreInterview = new(); input.InformationDeclaration = false; }
        var offer = inv.OfferId.HasValue ? await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == inv.OfferId && o.ApplicationId == app.Id, ct) : null;
        var employment = await db.ReferenceValues.Where(r => r.Id == v.EmploymentTypeId).Select(r => r.ValueName).SingleOrDefaultAsync(ct);
        var documentCount=await db.Set<ApplicantDocument>().CountAsync(d=>d.ApplicationId==app.Id&&d.DeletedAt==null,ct);
        var fillUp = inv.Purpose == "FILLUP" ? await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleAsync(f => f.ApplicationId == app.Id && f.DeletedAt == null, ct) : null;
        return new(inv.Purpose, p.FullName, v.Title, companyName, input, offer?.BasicSalary, offer?.ProposedStartDate, offer?.ExpiryDate,
            employment, documentCount, fillUp?.Status, fillUp?.CorrectionReason, inv.ExpiresAt, fillUp?.CurrentSubmissionVersion ?? 0, applicationInput);
    }
    public Task<bool> SubmitCandidateAsync(string token, RecruitmentInput i, string operation, IDataProtectionProvider dataProtection, string? ip, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        var (inv, a) = await InvitationAsync(token, ct);
        Version(inv,i.RowVersion);
        publicCompany = a.AppliedCompanyId;
        try
        {
            if (inv.Purpose == "FILLUP")
            {
                if (operation is not ("draft" or "submit")) throw new EmployeeRuleException("Use Save draft or Submit to HR for this questionnaire. Your application details are already on file.");
                var existing = await CandidateViewAsync(token, dataProtection, ct);
                var answers = i.PreInterview; var confirmed = i.InformationDeclaration;
                // Reuse the server-owned input, preserving legacy drafts and all
                // application data. Posted copies of name/history/email are ignored.
                i = existing.Input;
                i.PreInterview = answers ?? new();
                i.InformationDeclaration = confirmed;
                i.PersonalEmail = existing.ApplicationInput!.PersonalEmail;
                i.DataConsent = existing.ApplicationInput.DataConsent;
                i.PrivacyNoticeVersion = PreInterviewQuestionnaire.Version;
                var errors = PreInterviewQuestionnaire.Errors(i, operation == "submit");
                if (errors.Count > 0) throw new RecruitmentFieldRuleException(errors.First().Key, errors.First().Value);
            }
            if (inv.Purpose is "APPLICATION" or "FILLUP")
            {
                var applicationEmail = await db.Set<ApplicantPersonalDetail>().Where(p => p.ApplicationId == a.Id && p.DeletedAt == null).Select(p => p.PersonalEmail).SingleAsync(ct);
                if (RecruitmentRules.Email(i.PersonalEmail) != RecruitmentRules.Email(applicationEmail))
                    throw new EmployeeRuleException("The application email cannot be changed through this link. Contact HR.");
            }
            if (operation == "draft" && inv.Purpose != "OFFER")
            {
                if (inv.Purpose is "APPLICATION" or "FILLUP") ClearPreHire(i);
                var json = JsonSerializer.SerializeToUtf8Bytes(i);
                if (json.Length > 100000) throw new EmployeeRuleException("The draft is too large. Please shorten the text.");
                inv.DraftCiphertext = dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Protect(json); inv.UpdatedAt = Now;
                if (inv.Purpose == "FILLUP")
                {
                    if (i.EmergencyContacts.Count > 10 || i.Education.Count > 30 || i.Employment.Count > 30 || i.References.Count > 20)
                        throw new EmployeeRuleException("The repeating-section limit has been reached.");
                    var form = await db.Set<ApplicantFillUpForm>().SingleAsync(f => f.ApplicationId == a.Id && f.DeletedAt == null, ct);
                    var hasDocument = await db.Set<ApplicantDocument>().AnyAsync(d => d.ApplicationId == a.Id && d.DeletedAt == null && d.Metadata != null && d.Metadata.Contains("CV"), ct);
                    form.Status = "FILLUP_IN_PROGRESS";
                    form.StartedAt ??= Now;
                    form.ProgressPercent = FillUpProgress(i, hasDocument);
                    Stamp(form, false);
                    AddHistory(a.Id, null, "FILLUP_INVITED", "FILLUP_IN_PROGRESS", "Candidate saved the employee fill-up draft.");
                }
                audit.Record("Recruitment draft",AuditAction.Update,a.Id,"Candidate draft saved",new{companyId=Company,purpose=inv.Purpose});return true;
            }
            if (inv.Purpose == "APPLICATION")
            {
                if (operation != "submit") throw new EmployeeRuleException("Choose a valid action.");
                ClearPreHire(i); i.Id = a.Id; i.VacancyId = a.VacancyId; i.RowVersion = Convert.ToBase64String(a.RowVersion); i.Status = "NEW"; i.Reopen = false;
                if(string.IsNullOrWhiteSpace(i.MobileNo)||!System.Text.RegularExpressions.Regex.IsMatch(i.MobileNo,@"^[0-9+()\- ]{6,50}$"))throw new EmployeeRuleException("Enter a valid mobile number.");
                i.PrivacyNoticeVersion = "RECRUITMENT_V1";
                if (!await db.Set<ApplicantDocument>().AnyAsync(d => d.ApplicationId == a.Id && d.DeletedAt == null && d.Metadata != null && d.Metadata.Contains("CV"), ct))
                    throw new EmployeeRuleException("Upload your CV before submitting.");
                await ApplicantAsync(i, ct);
                await db.SaveChangesAsync(ct);
                var declaration=await db.Set<ApplicantDeclaration>().SingleAsync(d=>d.ApplicationId==a.Id&&d.DeletedAt==null,ct);
                declaration.SubmittedIpAddress=ip is null?null:ip[..Math.Min(ip.Length,45)];
                if(messaging!=null)await messaging.ApplicationReceivedAsync(Company,a,ct);
            }
            else if (inv.Purpose == "OFFER")
            {
                if (operation is not ("accept" or "decline") || !i.DataConsent) throw new EmployeeRuleException("Confirm you have reviewed the offer and choose your response.");
                var o = await db.Set<JobOffer>().SingleAsync(o => o.Id == inv.OfferId && o.ApplicationId == a.Id && o.DeletedAt == null, ct);
                await DecideOfferAsync(a, o, operation == "accept" ? "ACCEPTED" : "REJECTED", i.Reason, ct);
                AddHistory(a.Id, o.Id, "SENT", operation == "accept" ? "ACCEPTED" : "REJECTED", i.Reason);
            }
            else if (inv.Purpose == "PREHIRE")
            {
                if (operation != "submit" || !i.DataConsent || string.IsNullOrWhiteSpace(i.IdentityNumber)||!i.DateOfBirth.HasValue) throw new EmployeeRuleException("Identity, date of birth and consent are required to submit pre-employment details.");
                if(!System.Text.RegularExpressions.Regex.IsMatch(i.IdentityNumber,"^[A-Za-z0-9-]{5,30}$"))throw new EmployeeRuleException("Use 5–30 letters, numbers or hyphens for your identity number.");
                var p = await db.Set<ApplicantPersonalDetail>().SingleAsync(p => p.ApplicationId == a.Id && p.DeletedAt == null, ct);
                i.Id = a.Id; i.VacancyId = a.VacancyId; await ValidateDuplicatesAsync(i, ct);
                if (i.DateOfBirth >= await TodayAsync(ct)) throw new EmployeeRuleException("Review your date of birth.");
                p.EncryptedNricOrPassport = protector.Encrypt(i.IdentityNumber); p.NricOrPassportBlindIndex = protector.BlindIndex(i.IdentityNumber);
                p.DateOfBirth = i.DateOfBirth; p.PassportExpiryDate = i.PassportExpiryDate; p.WorkPassType = i.WorkPassType; p.WorkPassExpiryDate = i.WorkPassExpiryDate; Stamp(p, false);
                foreach(var pair in new[]{(i.GenderId,"GENDER"),(i.RaceId,"RACE"),(i.ReligionId,"RELIGION"),(i.NationalityId,"NATIONALITY"),(i.MaritalStatusId,"MARITAL_STATUS"),(i.TaxResidencyId,"TAX_RESIDENCY")})await OptionalReference(pair.Item1,pair.Item2,ct);
                p.GenderId=i.GenderId;p.RaceId=i.RaceId;p.ReligionId=i.ReligionId;p.NationalityId=i.NationalityId;p.MaritalStatusId=i.MaritalStatusId;
                var s = await db.Set<ApplicantStatutoryInfo>().SingleOrDefaultAsync(s => s.ApplicationId == a.Id && s.DeletedAt == null, ct);
                var create = s == null; s ??= new ApplicantStatutoryInfo { ApplicationId = a.Id }; if (create) db.Add(s);
                if (!string.IsNullOrWhiteSpace(i.EpfNo)) s.EncryptedEpfNo = protector.Encrypt(i.EpfNo);
                if (!string.IsNullOrWhiteSpace(i.SocsoNo)) s.EncryptedSocsoNo = protector.Encrypt(i.SocsoNo);
                if (!string.IsNullOrWhiteSpace(i.EisNo)) s.EncryptedEisNo = protector.Encrypt(i.EisNo);
                if (!string.IsNullOrWhiteSpace(i.IncomeTaxNo)) s.EncryptedIncomeTaxNo = protector.Encrypt(i.IncomeTaxNo);
                s.TaxResidencyId=i.TaxResidencyId;Stamp(s, create); AddHistory(a.Id, inv.OfferId, "ACCEPTED", "ACCEPTED", "Candidate submitted pre-employment details.");
            }
            else if (inv.Purpose == "FILLUP")
            {
                if (operation != "submit") throw new EmployeeRuleException("Choose a valid action.");
                var submittedDraft = JsonSerializer.SerializeToUtf8Bytes(i);
                if (submittedDraft.Length > 250000) throw new EmployeeRuleException("The submitted form is too large. Please shorten the text.");
                inv.DraftCiphertext = dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Protect(submittedDraft);
                var form = await db.Set<ApplicantFillUpForm>().SingleAsync(f => f.ApplicationId == a.Id && f.DeletedAt == null, ct);
                var prior = form.Status;
                await SaveFillUpDataAsync(a, form, i, dataProtection, ip, ct);
                AddHistory(a.Id, null, prior, "FILLUP_SUBMITTED", $"Candidate submitted employee fill-up version {form.CurrentSubmissionVersion}.");
                if (messaging != null)
                    await messaging.RecruiterNoticeAsync(Company, a, "FILLUP_SUBMITTED", $"fillup-submitted:{form.Id}:{form.CurrentSubmissionVersion}",
                        $"Employee fill-up form version {form.CurrentSubmissionVersion} was submitted for {a.ApplicationNo}. Review it in Recruitment Management.", ct);
            }
            else throw new EmployeeRuleException("Invitation purpose is unavailable.");
            inv.ConsumedAt = Now;
            if(inv.Purpose != "FILLUP")inv.DraftCiphertext = null;
            inv.UpdatedAt = Now;
            return true;
        }
        finally { publicCompany = null; }
    }, ct);
    private static void ClearPreHire(RecruitmentInput i)
    { i.IdentityNumber = i.EpfNo = i.SocsoNo = i.EisNo = i.IncomeTaxNo = i.WorkPassType = null; i.DateOfBirth = i.PassportExpiryDate = i.WorkPassExpiryDate = null; i.TaxResidencyId = i.GenderId = i.RaceId = i.ReligionId = i.NationalityId = i.MaritalStatusId = null; }

    public Task<bool> AddCandidateDocumentAsync(string token, StoredRecruitmentFile file, string? documentKind, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        var (inv, app) = await InvitationAsync(token, ct);
        publicCompany=app.AppliedCompanyId;
        try
        {
            if (inv.Purpose is not ("APPLICATION" or "FILLUP")) throw new EmployeeRuleException("Document uploads are unavailable for this invitation.");
            var limit = inv.Purpose == "FILLUP" ? 10 : 5;
            if (await db.Set<ApplicantDocument>().CountAsync(d => d.ApplicationId == app.Id && d.DeletedAt == null, ct) >= limit) throw new EmployeeRuleException($"At most {limit} documents are allowed. Contact HR for replacements.");
            var kind=(documentKind??"").Trim().ToUpperInvariant();
            if(kind is not ("CV" or "SUPPORTING"))throw new EmployeeRuleException("Choose whether this file is the current CV or a supporting document.");
            db.Add(new ApplicantDocument { ApplicationId = app.Id, FileObjectKey = file.Key, Checksum = file.Checksum,
                Metadata = JsonSerializer.Serialize(new { kind, fileName=file.Name, contentType=file.ContentType, scan=file.Scan }), UploadedAt = Now, CreatedAt = Now });
            audit.Record("Applicant document",AuditAction.Create,app.Id,"Candidate uploaded a document",new{companyId=app.AppliedCompanyId,kind,scan=file.Scan});
            return true;
        }
        finally { publicCompany=null; }
    }, ct);
}
