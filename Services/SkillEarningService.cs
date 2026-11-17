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
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<EarnedSkillView>> AwardSkillsForCourseCompletionAsync(long enrollmentId, CancellationToken ct = default)
    {
        var enrollment = await db.CourseEnrollments
            .Include(e => e.Course)
            .Include(e => e.Certificates.Where(c => c.DeletedAt == null))
            .FirstOrDefaultAsync(e => e.Id == enrollmentId && e.DeletedAt == null, ct);

        if (enrollment?.Course == null || string.IsNullOrWhiteSpace(enrollment.Course.Skills))
            return [];

        var skillNames = ParseSkillNames(enrollment.Course.Skills);
        if (skillNames.Count == 0) return [];

        var existing = await db.EmployeeSkills
            .Where(s => s.EmployeeId == enrollment.EmployeeId && s.CourseId == enrollment.CourseId && s.DeletedAt == null)
            .ToListAsync(ct);

        var earnedDate = enrollment.CompletionDate ?? DateTimeOffset.UtcNow;
        var newSkills = new List<EmployeeSkill>();

        foreach (var skillName in skillNames)
        {
            if (!existing.Any(e => string.Equals(e.SkillName, skillName, StringComparison.OrdinalIgnoreCase)))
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
        }

        if (newSkills.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            audit.Record(
                "EmployeeSkill",
                AuditAction.Create,
                enrollment.EmployeeId,
                $"Earned {newSkills.Count} skill(s) from course '{enrollment.Course.Title}': {string.Join(", ", newSkills.Select(s => s.SkillName))}",
                new
                {
                    action = "skills_earned",
                    employeeId = enrollment.EmployeeId,
                    courseId = enrollment.CourseId,
                    courseTitle = enrollment.Course.Title,
                    skills = newSkills.Select(s => s.SkillName).ToList()
                }
            );
        }

        var activeCert = enrollment.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
        return newSkills.Select(s => new EarnedSkillView(
            s.Id,
            s.EmployeeId,
            s.SkillName,
            enrollment.Course.Title,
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
            .Include(s => s.Course)
            .Include(s => s.Enrollment)
                .ThenInclude(e => e!.Certificates.Where(c => c.DeletedAt == null))
            .Where(s => s.EmployeeId == employeeId && s.DeletedAt == null)
            .ToListAsync(ct);

        // 2. Check for completed enrollments that might have skills not yet recorded in EmployeeSkill (seamless backfill)
        var completedEnrollments = await db.CourseEnrollments
            .Include(e => e.Course)
            .Include(e => e.Certificates.Where(c => c.DeletedAt == null))
            .Where(e => e.EmployeeId == employeeId && e.Status == "Completed" && e.DeletedAt == null && e.Course != null && !string.IsNullOrEmpty(e.Course.Skills))
            .ToListAsync(ct);

        bool needsSave = false;
        foreach (var enr in completedEnrollments)
        {
            var courseSkills = ParseSkillNames(enr.Course!.Skills);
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
                        EarnedAt = enr.CompletionDate ?? enr.UpdatedAt ?? enr.CreatedAt,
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
                return new EarnedSkillView(
                    s.Id,
                    s.EmployeeId,
                    s.SkillName,
                    s.Course?.Title ?? Loc.T("Training Course"),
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
