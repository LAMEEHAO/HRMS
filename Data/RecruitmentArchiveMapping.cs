using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Data;

public static class RecruitmentArchiveMapping
{
    public static void ConfigureRecruitmentArchive(this ModelBuilder b)
    {
        foreach (var type in new[] { typeof(JobRequisition), typeof(JobVacancy), typeof(JobApplication), typeof(ApplicantFillUpForm), typeof(ApplicationInterview), typeof(JobOffer), typeof(OnboardingCase) })
        {
            var entity = b.Entity(type);
            entity.Property(nameof(IRecruitmentArchivable.ArchivedAt)).HasColumnName("archived_at");
            entity.Property(nameof(IRecruitmentArchivable.ArchivedBy)).HasColumnName("archived_by");
            entity.Property(nameof(IRecruitmentArchivable.ArchiveReason)).HasColumnName("archive_reason").HasMaxLength(1000);
        }
        b.Entity<RecruitmentCandidateIdentity>(e =>
        {
            e.ToTable("recruitment_candidate_identities"); e.HasKey(x => x.Id);
            e.Property(x => x.NormalizedEmail).HasMaxLength(320);
            e.HasIndex(x => new { x.CompanyId, x.NormalizedEmail }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RecruitmentEmailVerification>(e =>
        {
            e.ToTable("recruitment_email_verifications"); e.HasKey(x => x.Id);
            e.Property(x => x.NormalizedEmail).HasMaxLength(320);
            e.Property(x => x.TokenHash).HasMaxLength(32).IsFixedLength();
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.VacancyId, x.NormalizedEmail, x.CreatedAt });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JobVacancy>().WithMany().HasForeignKey(x => x.VacancyId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<JobApplication>().HasOne<RecruitmentCandidateIdentity>().WithMany()
            .HasForeignKey(x => x.CandidateIdentityId).OnDelete(DeleteBehavior.Restrict);
    }
}
