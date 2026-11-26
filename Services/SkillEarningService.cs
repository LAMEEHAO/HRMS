using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record EarnedSkillView(
    long Id,
    long EmployeeId,
    string SkillName,
    string CourseTitle,
    long CourseId,
    long? EnrollmentId,
    DateTimeOffset EarnedAt,
    long? CertificateId,
    string? CertificateCode
);

public interface ISkillEarningService
{
    Task<IReadOnlyList<EarnedSkillView>> AwardSkillsForCourseCompletionAsync(long enrollmentId, CancellationToken ct = default);
    Task<IReadOnlyList<EarnedSkillView>> GetEmployeeEarnedSkillsAsync(long employeeId, CancellationToken ct = default);
    IReadOnlyList<string> ParseSkillNames(string? skillsRaw);
}

public sealed class SkillEarningService(HrmsDbContext db, IHrmsAuditWriter audit) : ISkillEarningService
{
    public IReadOnlyList<string> ParseSkillNames(string? skillsRaw)
    {
        if (string.IsNullOrWhiteSpace(skillsRaw)) return [];
        return skillsRaw
            .Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.Length > 100 ? s[..100].Trim() : s)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<EarnedSkillView>> AwardSkillsForCourseCompletionAsync(long enrollmentId, CancellationToken ct = default)
    {
        var enrollment = await db.CourseEnrollments
            .AsSplitQuery()
            .Include(e => e.Course)
            .Include(e => e.Version)
            .Include(e => e.Certificates.Where(c => c.DeletedAt == null))
            .FirstOrDefaultAsync(e => e.Id == enrollmentId && e.DeletedAt == null, ct);

        if (enrollment?.Course == null)
            return [];

        var skillsRaw = enrollment.Version is not null
            ? enrollment.Version.ResolveSkills(enrollment.Course)
            : enrollment.Course.Skills;
        if (string.IsNullOrWhiteSpace(skillsRaw))
            return [];

        var skillNames = ParseSkillNames(skillsRaw);
        if (skillNames.Count == 0) return [];

        var courseTitle = enrollment.Version is not null
            ? enrollment.Version.ResolveTitle(enrollment.Course)
            : enrollment.Course.Title;

        var existing = await db.EmployeeSkills
            .Where(s => s.EmployeeId == enrollment.EmployeeId && s.CourseId == enrollment.CourseId && s.DeletedAt == null)
            .ToListAsync(ct);

        var earnedDate = enrollment.CompletionDate ?? DateTimeOffset.UtcNow;
        var newSkills = new List<EmployeeSkill>();
        var refreshedSkills = new List<EmployeeSkill>();

        foreach (var skillName in skillNames)
        {
            var matched = existing.FirstOrDefault(e => string.Equals(e.SkillName, skillName, StringComparison.OrdinalIgnoreCase));
            if (matched is null)
            {
                var skillEntity = new EmployeeSkill
                {
                    CompanyId = enrollment.CompanyId,
                    EmployeeId = enrollment.EmployeeId,
                    SkillName = skillName,
                    CourseId = enrollment.CourseId,
                    EnrollmentId = enrollment.Id,
                    EarnedAt = earnedDate,
                    CreatedAt = DateTimeOffset.UtcNow
                };
                db.EmployeeSkills.Add(skillEntity);
                newSkills.Add(skillEntity);
            }
            else if ((matched.EnrollmentId != enrollment.Id && earnedDate >= matched.EarnedAt)
                     || earnedDate > matched.EarnedAt)
            {
                matched.EnrollmentId = enrollment.Id;
                matched.EarnedAt = earnedDate;
                matched.SkillName = skillName;
                refreshedSkills.Add(matched);
            }
        }

        if (newSkills.Count > 0 || refreshedSkills.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            var auditAction = newSkills.Count > 0 && refreshedSkills.Count > 0
                ? "skills_earned_and_refreshed"
                : (newSkills.Count > 0 ? "skills_earned" : "skills_refreshed");
            var descParts = new List<string>(2);
            if (newSkills.Count > 0)
            {
                descParts.Add($"Earned {newSkills.Count} skill(s): {string.Join(", ", newSkills.Select(s => s.SkillName))}");
            }
            if (refreshedSkills.Count > 0)
            {
                descParts.Add($"Refreshed {refreshedSkills.Count} skill(s): {string.Join(", ", refreshedSkills.Select(s => s.SkillName))}");
            }

            audit.Record(
                "EmployeeSkill",
                newSkills.Count > 0 ? AuditAction.Create : AuditAction.Update,
                enrollment.EmployeeId,
                $"{string.Join("; ", descParts)} from course '{courseTitle}'",
                new
                {
                    action = auditAction,
                    employeeId = enrollment.EmployeeId,
                    courseId = enrollment.CourseId,
                    courseVersionId = enrollment.CourseVersionId,
                    courseTitle,
                    skills = newSkills.Select(s => s.SkillName).ToList(),
                    refreshedSkills = refreshedSkills.Select(s => s.SkillName).ToList()
                }
            );
        }

        var activeCert = enrollment.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
        return newSkills.Concat(refreshedSkills).Select(s => new EarnedSkillView(
            s.Id,
            s.EmployeeId,
            s.SkillName,
            courseTitle,
            enrollment.CourseId,
            enrollment.Id,
            s.EarnedAt,
            activeCert?.Id,
            activeCert?.CertificateCode
        )).ToList();
    }

    public async Task<IReadOnlyList<EarnedSkillView>> GetEmployeeEarnedSkillsAsync(long employeeId, CancellationToken ct = default)
    {
        // 1. Direct recorded skills
        var recordedSkills = await db.EmployeeSkills
            .AsSplitQuery()
            .Include(s => s.Course)
            .Include(s => s.Enrollment)
                .ThenInclude(e => e!.Version)
            .Include(s => s.Enrollment)
                .ThenInclude(e => e!.Certificates.Where(c => c.DeletedAt == null))
            .Where(s => s.EmployeeId == employeeId && s.DeletedAt == null)
            .ToListAsync(ct);

        // 2. Check for completed enrollments that might have skills not yet recorded in EmployeeSkill (version-aware backfill)
        var completedEnrollments = await db.CourseEnrollments
            .AsSplitQuery()
            .Include(e => e.Course)
            .Include(e => e.Version)
            .Include(e => e.Certificates.Where(c => c.DeletedAt == null))
            .Where(e => e.EmployeeId == employeeId
                && e.Status == "Completed"
                && e.DeletedAt == null
                && e.Course != null
                && ((e.Version != null && e.Version.Skills != null && e.Version.Skills != "")
                    || ((e.Version == null || e.Version.Title == null) && e.Course.Skills != null && e.Course.Skills != "")))
            .OrderBy(e => e.CompletionDate ?? e.UpdatedAt ?? e.CreatedAt)
            .ToListAsync(ct);

        bool needsSave = false;
        foreach (var enr in completedEnrollments)
        {
            var skillsRaw = enr.Version is not null
                ? enr.Version.ResolveSkills(enr.Course)
                : enr.Course!.Skills;
            var courseSkills = ParseSkillNames(skillsRaw);
            var enrEarnedAt = enr.CompletionDate ?? enr.UpdatedAt ?? enr.CreatedAt;

            foreach (var skillName in courseSkills)
            {
                if (!recordedSkills.Any(r => r.CourseId == enr.CourseId && string.Equals(r.SkillName, skillName, StringComparison.OrdinalIgnoreCase)))
                {
                    var newSkill = new EmployeeSkill
                    {
                        CompanyId = enr.CompanyId,
                        EmployeeId = employeeId,
                        SkillName = skillName,
                        CourseId = enr.CourseId,
                        EnrollmentId = enr.Id,
                        Enrollment = enr,
                        Course = enr.Course,
                        EarnedAt = enrEarnedAt,
                        CreatedAt = DateTimeOffset.UtcNow
                    };
                    db.EmployeeSkills.Add(newSkill);
                    recordedSkills.Add(newSkill);
                    needsSave = true;
                }
            }
        }

        if (needsSave)
        {
            await db.SaveChangesAsync(ct);
        }

        return recordedSkills
            .Select(s =>
            {
                var activeCert = s.Enrollment?.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
                var resolvedTitle = s.Enrollment?.Version is not null
                    ? s.Enrollment.Version.ResolveTitle(s.Course)
                    : (s.Course?.Title ?? Loc.T("Training Course"));
                return new EarnedSkillView(
                    s.Id,
                    s.EmployeeId,
                    s.SkillName,
                    resolvedTitle,
                    s.CourseId,
                    s.EnrollmentId,
                    s.EarnedAt,
                    activeCert?.Id,
                    activeCert?.CertificateCode
                );
            })
            .OrderByDescending(s => s.EarnedAt)
            .ThenBy(s => s.SkillName)
            .ToList();
    }
}
