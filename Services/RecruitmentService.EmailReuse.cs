using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed record PublicApplicationStatusView(string Company, string Vacancy, string ApplicationNo, string Status);

public sealed partial class RecruitmentService
{
    // Serializes every creation/update for the same company/email, including HR entry.
    // The unique index provides a tenant-safe identity anchor; old profiles stay separate.
    private async Task<RecruitmentCandidateIdentity> CandidateIdentityAsync(string email, CancellationToken ct)
    {
        var normalized = RecruitmentRules.Email(email);
        if (normalized.Length is 0 or > 320) throw new EmployeeRuleException(Loc.T("Review the candidate email."));
        var identity = await db.Set<RecruitmentCandidateIdentity>().FromSqlInterpolated(
            $"SELECT * FROM dbo.recruitment_candidate_identities WITH (UPDLOCK,HOLDLOCK) WHERE CompanyId={Company} AND NormalizedEmail={normalized}")
            .SingleOrDefaultAsync(ct);
        if (identity == null)
        {
            identity = new() { CompanyId = Company, NormalizedEmail = normalized, CreatedAt = Now };
            db.Add(identity); await db.SaveChangesAsync(ct);
        }
        return identity;
    }
    public async Task<PublicApplicationStatusView> PublicApplicationStatusAsync(string token, CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(token)||token.Length>128)throw new EmployeeRuleException(Loc.T("This application status link is unavailable."));
        var hash = RecruitmentMessaging.Hash(token); var now = Now;
        var result = await (from invitation in db.Set<ApplicationInvitation>().AsNoTracking()
            join app in db.Set<JobApplication>() on invitation.ApplicationId equals app.Id
            join vacancy in db.Set<JobVacancy>() on app.VacancyId equals vacancy.Id
            join company in db.Companies on app.AppliedCompanyId equals company.Id
            join status in db.ReferenceValues on app.StatusId equals status.Id
            where invitation.TokenHash == hash && invitation.Purpose == "APPLICATION_STATUS" && invitation.DeletedAt == null
                && invitation.RevokedAt == null && invitation.ExpiresAt > now && app.DeletedAt == null && company.IsActive && company.DeletedAt == null
            select new PublicApplicationStatusView(company.CompanyName, vacancy.Title, app.ApplicationNo, status.ValueName)).SingleOrDefaultAsync(ct);
        return result ?? throw new EmployeeRuleException(Loc.T("This application status link is unavailable."));
    }
}
