using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record VerifiedApplicationContinuation(string Token, bool StatusOnly);
public sealed record PublicApplicationStatusView(string Company, string Vacancy, string ApplicationNo, string Status);

public sealed partial class RecruitmentService
{
    private static EmployeeRuleException VerificationUnavailable() => new("This verification link is invalid, expired, or already used. Request a new link from the application page.");
    private static byte[] VerificationHash(string token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 128) throw VerificationUnavailable();
        return RecruitmentMessaging.Hash(token);
    }
    public async Task<string> EmailVerificationViewAsync(string token, CancellationToken ct)
    {
        var hash = VerificationHash(token); var now = Now;
        var request = await db.Set<RecruitmentEmailVerification>().AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash
            && x.ConsumedAt == null && x.RevokedAt == null && x.ExpiresAt > now, ct) ?? throw VerificationUnavailable();
        return await db.Set<JobVacancy>().Where(x => x.Id == request.VacancyId && x.CompanyId == request.CompanyId && x.DeletedAt == null && x.ArchivedAt == null)
            .Select(x => x.Title).SingleOrDefaultAsync(ct) ?? throw VerificationUnavailable();
    }
    // Serializes every creation/update for the same company/email, including HR entry.
    // The unique index provides a tenant-safe identity anchor; old profiles stay separate.
    private async Task<RecruitmentCandidateIdentity> CandidateIdentityAsync(string email, bool verified, CancellationToken ct)
    {
        var normalized = RecruitmentRules.Email(email);
        if (normalized.Length is 0 or > 320) throw new EmployeeRuleException("Review the candidate email.");
        var identity = await db.Set<RecruitmentCandidateIdentity>().FromSqlInterpolated(
            $"SELECT * FROM dbo.recruitment_candidate_identities WITH (UPDLOCK,HOLDLOCK) WHERE CompanyId={Company} AND NormalizedEmail={normalized}")
            .SingleOrDefaultAsync(ct);
        if (identity == null)
        {
            identity = new() { CompanyId = Company, NormalizedEmail = normalized, CreatedAt = Now };
            db.Add(identity); await db.SaveChangesAsync(ct);
        }
        if (verified) identity.EmailVerifiedAt = Now;
        return identity;
    }
    public Task<VerifiedApplicationContinuation> VerifyApplicationEmailAsync(string token, IDataProtectionProvider protection, CancellationToken ct)
        => lifecycle.TransactionAsync(async () =>
        {
            var hash = VerificationHash(token); var now = Now;
            var request = await db.Set<RecruitmentEmailVerification>().FromSqlInterpolated(
                $"SELECT * FROM dbo.recruitment_email_verifications WITH (UPDLOCK,HOLDLOCK) WHERE TokenHash={hash}").SingleOrDefaultAsync(ct);
            if (request == null || request.ConsumedAt != null || request.RevokedAt != null || request.ExpiresAt <= now) throw VerificationUnavailable();
            publicCompany = request.CompanyId;
            try
            {
                if (!await db.Companies.AnyAsync(x => x.Id == Company && x.IsActive && x.DeletedAt == null, ct)) throw VerificationUnavailable();
                var vacancy = await db.Set<JobVacancy>().SingleOrDefaultAsync(x => x.Id == request.VacancyId && x.CompanyId == Company && x.DeletedAt == null && x.ArchivedAt == null, ct) ?? throw VerificationUnavailable();
                var identity = await CandidateIdentityAsync(request.NormalizedEmail, true, ct);
                var matches = await (from a in db.Set<JobApplication>() join p in db.Set<ApplicantPersonalDetail>() on a.Id equals p.ApplicationId
                    where a.AppliedCompanyId == Company && a.VacancyId == vacancy.Id && a.DeletedAt == null && p.DeletedAt == null
                        && p.PersonalEmail != null && p.PersonalEmail.Trim().ToUpper() == request.NormalizedEmail
                    join status in db.ReferenceValues on a.StatusId equals status.Id
                    select new { Application = a, Code = status.ValueCode }).ToListAsync(ct);
                var active = matches.Where(x => !RecruitmentRules.IsClosed(x.Code)).ToList();
                if (active.Count > 1) throw new EmployeeRuleException("This application needs recruitment-team review. No records have been merged or overwritten.");
                JobApplication app; RecruitmentInput? draft = null; bool statusOnly;
                if (active.Count == 1)
                {
                    app = active[0].Application;
                    if (app.ArchivedAt != null) throw new EmployeeRuleException("Contact the recruitment team to restore this application before continuing.");
                    statusOnly = active[0].Code != "INVITED";
                    if (!statusOnly) await EnsureVacancyAcceptingAsync(vacancy, ct);
                    // Verify ownership of this one email/application, not other legacy profiles.
                    app.CandidateIdentityId ??= identity.Id;
                }
                else if (matches.Any(x => x.Code == "HIRED"))
                {
                    // A completed hire is not reopened by archiving it or by verifying again.
                    app = matches.Where(x => x.Code == "HIRED").OrderByDescending(x => x.Application.Id).First().Application;
                    statusOnly = true;
                }
                else
                {
                    if (matches.Count > 0 && settings?.AllowReapplication == false)
                        throw new EmployeeRuleException("Contact the recruitment team about reapplying for this vacancy.");
                    await EnsureVacancyAcceptingAsync(vacancy, ct);
                    try { draft = JsonSerializer.Deserialize<RecruitmentInput>(protection.CreateProtector("Recruitment.EmailApplicationRequest.v1").Unprotect(request.EncryptedRequest)); }
                    catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or JsonException) { throw VerificationUnavailable(); }
                    if (draft == null || string.IsNullOrWhiteSpace(draft.FullName) || string.IsNullOrWhiteSpace(draft.PersonalEmail)
                        || string.IsNullOrWhiteSpace(draft.MobileNo) || RecruitmentRules.Email(draft.PersonalEmail) != request.NormalizedEmail) throw VerificationUnavailable();
                    draft.Id = null; draft.VacancyId = vacancy.Id; ClearPreHire(draft);
                    await ValidateDuplicatesAsync(draft, ct);
                    app = new JobApplication { VacancyId = vacancy.Id, AppliedCompanyId = Company, AppliedPositionId = vacancy.PositionId,
                        CandidateIdentityId = identity.Id, ApplicationNo = await PublicApplicationNumberAsync(ct), ApplicationDate = Now,
                        StatusId = await RefAsync("APPLICATION_STATUS", "INVITED", ct), SourceId = draft.SourceId,
                        ExpectedSalary = draft.ExpectedSalary, NoticePeriodDays = draft.NoticePeriodDays, CoverNote = draft.CoverNote, CreatedAt = Now };
                    db.Add(app); await db.SaveChangesAsync(ct);
                    db.Add(new ApplicantPersonalDetail { ApplicationId = app.Id, FullName = draft.FullName.Trim(), PersonalEmail = draft.PersonalEmail.Trim(), MobileNo = draft.MobileNo.Trim(),
                        Address = draft.Address, AddressCity = draft.AddressCity, AddressPostcode = draft.AddressPostcode, AddressState = draft.AddressState, AddressCountry = draft.AddressCountry, CreatedAt = Now });
                    db.Add(new ApplicantDeclaration { ApplicationId = app.Id, DataConsent = draft.DataConsent, PrivacyNoticeVersion = "RECRUITMENT_V1", CreatedAt = Now });
                    AddHistory(app.Id, null, "", "INVITED", "Candidate verified email and started a new application.");
                    statusOnly = false;
                }
                var purpose = statusOnly ? "APPLICATION_STATUS" : "APPLICATION";
                var oldInvitations = await db.Set<ApplicationInvitation>().Where(x => x.ApplicationId == app.Id && x.Purpose == purpose && x.DeletedAt == null && x.ConsumedAt == null && x.RevokedAt == null).OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
                var savedDraft = draft == null && !statusOnly ? await db.Set<ApplicationInvitation>().Where(x => x.ApplicationId == app.Id
                    && x.Purpose == "APPLICATION" && x.DeletedAt == null && x.DraftCiphertext != null).OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
                    .Select(x => x.DraftCiphertext).FirstOrDefaultAsync(ct) : null;
                foreach (var old in oldInvitations) old.RevokedAt = Now;
                var continuationToken = WebEncoders.Base64UrlEncode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                var invitation = new ApplicationInvitation { ApplicationId = app.Id, Purpose = purpose, TokenHash = RecruitmentMessaging.Hash(continuationToken), CreatedAt = Now,
                    ExpiresAt = Now.AddDays(7), LastSentAt = Now, DraftCiphertext = savedDraft };
                db.Add(invitation); request.ConsumedAt = Now; await db.SaveChangesAsync(ct);
                if (draft != null)
                {
                    draft.RowVersion = Convert.ToBase64String(invitation.RowVersion);
                    invitation.DraftCiphertext = protection.CreateProtector("Recruitment.CandidateDraft.v1").Protect(JsonSerializer.SerializeToUtf8Bytes(draft));
                }
                audit.Record("Recruitment email verification", AuditAction.Update, request.Id, "Mailbox verified; application continued without duplicate creation.", new { companyId = Company, applicationId = app.Id, statusOnly });
                return new VerifiedApplicationContinuation(continuationToken, statusOnly);
            }
            finally { publicCompany = null; }
        }, ct);
    public async Task<PublicApplicationStatusView> PublicApplicationStatusAsync(string token, CancellationToken ct)
    {
        var hash = VerificationHash(token); var now = Now;
        var result = await (from invitation in db.Set<ApplicationInvitation>().AsNoTracking()
            join app in db.Set<JobApplication>() on invitation.ApplicationId equals app.Id
            join vacancy in db.Set<JobVacancy>() on app.VacancyId equals vacancy.Id
            join company in db.Companies on app.AppliedCompanyId equals company.Id
            join status in db.ReferenceValues on app.StatusId equals status.Id
            where invitation.TokenHash == hash && invitation.Purpose == "APPLICATION_STATUS" && invitation.DeletedAt == null
                && invitation.RevokedAt == null && invitation.ExpiresAt > now && app.DeletedAt == null && company.IsActive && company.DeletedAt == null
            select new PublicApplicationStatusView(company.CompanyName, vacancy.Title, app.ApplicationNo, status.ValueName)).SingleOrDefaultAsync(ct);
        return result ?? throw VerificationUnavailable();
    }
}
