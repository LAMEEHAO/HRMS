namespace HrmsLogin.Models;

public interface IRecruitmentArchivable
{
    DateTimeOffset? ArchivedAt { get; set; }
    long? ArchivedBy { get; set; }
    string? ArchiveReason { get; set; }
}
public sealed partial class JobRequisition : IRecruitmentArchivable
{ public DateTimeOffset? ArchivedAt { get; set; } public long? ArchivedBy { get; set; } public string? ArchiveReason { get; set; } }
public sealed partial class JobVacancy : IRecruitmentArchivable
{ public DateTimeOffset? ArchivedAt { get; set; } public long? ArchivedBy { get; set; } public string? ArchiveReason { get; set; } }
public sealed partial class JobApplication : IRecruitmentArchivable
{
    public DateTimeOffset? ArchivedAt { get; set; } public long? ArchivedBy { get; set; } public string? ArchiveReason { get; set; }
    public long? CandidateIdentityId { get; set; }
}
public sealed partial class ApplicantFillUpForm : IRecruitmentArchivable
{ public DateTimeOffset? ArchivedAt { get; set; } public long? ArchivedBy { get; set; } public string? ArchiveReason { get; set; } }
public sealed partial class ApplicationInterview : IRecruitmentArchivable
{ public DateTimeOffset? ArchivedAt { get; set; } public long? ArchivedBy { get; set; } public string? ArchiveReason { get; set; } }
public sealed partial class JobOffer : IRecruitmentArchivable
{ public DateTimeOffset? ArchivedAt { get; set; } public long? ArchivedBy { get; set; } public string? ArchiveReason { get; set; } }
public sealed partial class OnboardingCase : IRecruitmentArchivable
{ public DateTimeOffset? ArchivedAt { get; set; } public long? ArchivedBy { get; set; } public string? ArchiveReason { get; set; } }

// An email identity belongs to one company, not to a login account or global profile.
// Legacy application records are never merged/backfilled automatically.
public sealed class RecruitmentCandidateIdentity
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string NormalizedEmail { get; set; } = "";
    public DateTimeOffset? EmailVerifiedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
public sealed class RecruitmentEmailVerification
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long VacancyId { get; set; }
    public string NormalizedEmail { get; set; } = "";
    public byte[] TokenHash { get; set; } = [];
    public byte[] EncryptedRequest { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
