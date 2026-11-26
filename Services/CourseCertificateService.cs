using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class CourseCertificateService(HrmsDbContext db)
{
    public const int DefaultRecertificationWindowDays = 60;

    public static bool IsEligibleForRecertification(CourseCertificate? cert, DateTimeOffset now, int windowDays = DefaultRecertificationWindowDays)
    {
        if (cert is null) return false;
        if (!cert.ExpiryDate.HasValue) return false;
        return cert.ExpiryDate.Value <= now.AddDays(windowDays);
    }

    public async Task<CourseCertificate?> IssueOrRenewCertificateAsync(CourseEnrollment enrollment, Course course, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        var activeCert = await db.CourseCertificates
            .FirstOrDefaultAsync(c => c.EnrollmentId == enrollment.Id && c.DeletedAt == null && c.SupersededAt == null, ct);

        if (activeCert is not null)
        {
            // If already has an unexpired certificate outside the recertification window, return it
            if (activeCert.ExpiryDate.HasValue && activeCert.ExpiryDate.Value > now.AddDays(DefaultRecertificationWindowDays))
            {
                return activeCert;
            }

            // Certificate is expired or within renewal window -> Mark active certificate as superseded
            activeCert.SupersededAt = now;
            activeCert.UpdatedAt = now;
        }

        var version = enrollment.Version;
        if (version is null && enrollment.CourseVersionId.HasValue)
        {
            version = await db.CourseVersions
                .AsNoTracking()
                .FirstOrDefaultAsync(v => v.Id == enrollment.CourseVersionId.Value && v.DeletedAt == null, ct);
        }
        var validityMonths = version is not null
            ? version.ResolveCertificateValidityMonths(course)
            : course.CertificateValidityMonths;

        var newCert = new CourseCertificate
        {
            EnrollmentId = enrollment.Id,
            EmployeeId = enrollment.EmployeeId,
            CourseId = course.Id,
            CertificateCode = GenerateCertificateCode(),
            IssueDate = now,
            ExpiryDate = validityMonths is int months
                ? now.AddMonths(months)
                : null,
            CreatedAt = now
        };

        db.CourseCertificates.Add(newCert);

        try
        {
            await db.SaveChangesAsync(ct);
            return newCert;
        }
        catch (DbUpdateException)
        {
            // Gracefully handle concurrent double-submit unique-index collision
            db.ChangeTracker.Clear();
            var existing = await db.CourseCertificates
                .FirstOrDefaultAsync(c => c.EnrollmentId == enrollment.Id && c.DeletedAt == null && c.SupersededAt == null, ct);
            return existing ?? newCert;
        }
    }

    // Keep IssueIfNotExistsAsync for backward compatibility
    public Task<CourseCertificate?> IssueIfNotExistsAsync(CourseEnrollment enrollment, Course course, CancellationToken ct = default)
        => IssueOrRenewCertificateAsync(enrollment, course, ct);

    public static string GenerateCertificateCode()
    {
        var token = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        return $"CERT-{token}";
    }
}
