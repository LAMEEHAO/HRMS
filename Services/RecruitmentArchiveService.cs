using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record RecruitmentArchiveSelection(long Id, string Version);
public sealed record RecruitmentArchiveEligibility(bool Allowed, string? Reason);

public sealed partial class RecruitmentArchiveService(HrmsDbContext db, RecruitmentSecurity security,
    RecruitmentService recruitment, EmployeeLifecycleService lifecycle, IHrmsAuditWriter audit)
{
    public static readonly string[] Sections = ["requisitions", "job-vacancies", "candidates-applicants", "employee-fill-up-forms", "interviews", "job-offers", "recruitment-records"];
    public async Task<IRecruitmentArchivable> GetAsync(string section, long id, CancellationToken ct)
    {
        var company = security.Company;
        IRecruitmentArchivable? result = section switch
        {
            "requisitions" => await db.Set<JobRequisition>().SingleOrDefaultAsync(x => x.Id == id && x.CompanyId == company && x.DeletedAt == null, ct),
            "job-vacancies" => await db.Set<JobVacancy>().SingleOrDefaultAsync(x => x.Id == id && x.CompanyId == company && x.DeletedAt == null, ct),
            "candidates-applicants" => await db.Set<JobApplication>().SingleOrDefaultAsync(x => x.Id == id && x.AppliedCompanyId == company && x.DeletedAt == null, ct),
            "employee-fill-up-forms" => await db.Set<ApplicantFillUpForm>().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null && db.Set<JobApplication>().Any(a => a.Id == x.ApplicationId && a.AppliedCompanyId == company && a.DeletedAt == null), ct),
            "interviews" => await db.Set<ApplicationInterview>().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null && db.Set<JobApplication>().Any(a => a.Id == x.ApplicationId && a.AppliedCompanyId == company && a.DeletedAt == null), ct),
            "job-offers" => await db.Set<JobOffer>().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null && db.Set<JobApplication>().Any(a => a.Id == x.ApplicationId && a.AppliedCompanyId == company && a.DeletedAt == null), ct),
            "recruitment-records" => await db.Set<OnboardingCase>().SingleOrDefaultAsync(x => x.Id == id && x.DeletedAt == null && db.Employees.Any(e => e.Id == x.EmployeeId && e.CompanyId == company && e.DeletedAt == null), ct),
            _ => null
        };
        return result ?? throw new EmployeeRuleException("This recruitment record is unavailable in your company.");
    }
    public async Task<RecruitmentArchiveEligibility> EligibilityAsync(IRecruitmentArchivable record, CancellationToken ct)
    {
        var section = record switch
        {
            JobRequisition => "requisitions", JobVacancy => "job-vacancies", JobApplication => "candidates-applicants",
            ApplicantFillUpForm => "employee-fill-up-forms", ApplicationInterview => "interviews",
            JobOffer => "job-offers", OnboardingCase => "recruitment-records", _ => ""
        };
        var id = Convert.ToInt64(db.Entry(record).Property("Id").CurrentValue);
        return (await EligibilityBatchAsync(section, [id], ct)).GetValueOrDefault(id)
            ?? new(false, "This record is unavailable.");
    }
    public Task<int> ChangeAsync(string section, IReadOnlyList<RecruitmentArchiveSelection> selections, bool restore, string reason, CancellationToken ct)
        => lifecycle.TransactionAsync(async () =>
        {
            await security.RequireAsync("delete", ct, RecruitmentStageAccess.ForSection(section));
            var access = await security.AccessAsync(RecruitmentStageAccess.ForSection(section), ct);
            if (section is not ("requisitions" or "job-vacancies") && !access.CanViewSensitive) throw new EmployeeRuleException("Sensitive recruitment access is required to manage these records.");
            if (!Sections.Contains(section) || selections.Count is < 1 or > 50 || selections.Select(x => x.Id).Distinct().Count() != selections.Count)
                throw new EmployeeRuleException("Select 1–50 distinct records.");
            reason = reason.Trim(); if (reason.Length is < 5 or > 1000) throw new EmployeeRuleException("Enter an archive/restore reason (5–1000 characters).");
            var records = new List<IRecruitmentArchivable>();
            foreach (var selected in selections.OrderBy(x => x.Id))
            {
                var record = await GetAsync(section, selected.Id, ct);
                recruitment.Version((object)record, selected.Version, allowArchived: true);
                if (restore && record.ArchivedAt == null) throw new EmployeeRuleException("A selected record is not archived. Refresh the list.");
                records.Add(record);
            }
            if (!restore)
            {
                var ids=records.Select(x=>Convert.ToInt64(db.Entry(x).Property("Id").CurrentValue)).ToArray();
                var eligibility=await EligibilityBatchAsync(section,ids,ct);
                foreach(var id in ids)
                    if(!eligibility.TryGetValue(id,out var result)||!result.Allowed)
                        throw new EmployeeRuleException(result?.Reason??"A selected record is unavailable.");
            }
            var now = DateTimeOffset.UtcNow;
            foreach (var record in records)
            {
                var id = Convert.ToInt64(db.Entry(record).Property("Id").CurrentValue);
                record.ArchivedAt = restore ? null : now; record.ArchivedBy = restore ? null : security.Actor; record.ArchiveReason = restore ? null : reason;
                db.Entry(record).Property("UpdatedAt").CurrentValue = now; db.Entry(record).Property("UpdatedBy").CurrentValue = security.Actor;
                if (!restore)
                {
                    var invitations = db.Set<ApplicationInvitation>().Where(x => x.DeletedAt == null && x.ConsumedAt == null && x.RevokedAt == null);
                    invitations = record switch
                    {
                        JobApplication a => invitations.Where(x => x.ApplicationId == a.Id),
                        ApplicantFillUpForm f => invitations.Where(x => x.ApplicationId == f.ApplicationId && x.Purpose == "FILLUP"),
                        JobOffer o => invitations.Where(x => x.OfferId == o.Id),
                        JobVacancy v => invitations.Where(x => db.Set<JobApplication>().Any(a => a.Id == x.ApplicationId && a.VacancyId == v.Id)),
                        OnboardingCase o => invitations.Where(x => x.ApplicationId == o.ApplicationId && x.Purpose == "PREHIRE"),
                        _ => invitations.Where(x => false)
                    };
                    foreach (var invite in await invitations.ToListAsync(ct)) invite.RevokedAt = now;
                    if (record is JobVacancy vacancy) foreach (var request in await db.Set<RecruitmentEmailVerification>().Where(x => x.CompanyId == security.Company && x.VacancyId == vacancy.Id && x.ConsumedAt == null && x.RevokedAt == null).ToListAsync(ct)) request.RevokedAt = now;
                    await db.NotificationRecipients.Where(x => x.CompanyId == security.Company && x.EntityType == record.GetType().Name && x.EntityId == id && x.RequiresAction && x.ResolvedAt == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.ResolvedAt, now), ct);
                }
                audit.Record("Recruitment archive", AuditAction.Update, id, restore ? "Recruitment record restored; workflow status retained." : "Recruitment record archived; no related records deleted.",
                    new { companyId = security.Company, section, entity = record.GetType().Name,
                        action = restore ? "restore" : "archive", protectedReason = Convert.ToBase64String(recruitment.ProtectArchiveReason(reason)) });
            }
            return records.Count;
        }, ct);
}
