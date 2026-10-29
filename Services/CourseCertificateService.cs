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

        var now = DateTimeOffset.UtcNow;

        if (existing is not null)
        {
            // If the certificate is expired, renew it upon successful recertification
            if (existing.ExpiryDate.HasValue && existing.ExpiryDate.Value < now)
            {
                existing.CertificateCode = GenerateCertificateCode();
                existing.IssueDate = now;
                existing.ExpiryDate = course.CertificateValidityMonths is int m
                    ? now.AddMonths(m)
                    : null;
                existing.UpdatedAt = now;
            }
            return existing;
        }

        var cert = new CourseCertificate
        {
            EnrollmentId = enrollment.Id,
            EmployeeId = enrollment.EmployeeId,
            CourseId = course.Id,
            CertificateCode = GenerateCertificateCode(),
            IssueDate = now,
            ExpiryDate = course.CertificateValidityMonths is int months
                ? now.AddMonths(months)
                : null,
            CreatedAt = now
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
