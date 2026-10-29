using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class CourseCertificateService(HrmsDbContext db)
{
    public async Task<CourseCertificate?> IssueIfNotExistsAsync(CourseEnrollment enrollment, Course course, CancellationToken ct = default)
    {
        var existing = await db.CourseCertificates
            .FirstOrDefaultAsync(c => c.EnrollmentId == enrollment.Id && c.DeletedAt == null, ct);

        if (existing is not null) return existing;

        var issueDate = DateTimeOffset.UtcNow;
        var cert = new CourseCertificate
        {
            EnrollmentId = enrollment.Id,
            EmployeeId = enrollment.EmployeeId,
            CourseId = course.Id,
            CertificateCode = GenerateCertificateCode(),
            IssueDate = issueDate,
            ExpiryDate = course.CertificateValidityMonths is int months
                ? issueDate.AddMonths(months)
                : null,
            CreatedAt = issueDate
        };

        db.CourseCertificates.Add(cert);
        return cert;
    }

    public static string GenerateCertificateCode()
    {
        var token = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        return $"CERT-{token}";
    }
}
