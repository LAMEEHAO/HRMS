using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Services;

// Single place responsible for issuing certificates. Called from both
// Player.cshtml.cs (no-quiz course completion) and Quiz.cshtml.cs
// (quiz passed) so the "when does a certificate get created" logic
// only lives in one spot.
public class CertificateService
{
    private readonly HrmsDbContext _db;

    public CertificateService(HrmsDbContext db)
    {
        _db = db;
    }

    // Call this right after enrollment.Status is set to "Completed",
    // before the caller's own SaveChangesAsync — the certificate is
    // added to the same tracked context and saved together.
    // Idempotent: safe to call even if a certificate already exists
    // for this enrollment (guards against double-triggering).
    public async Task IssueIfNotExistsAsync(CourseEnrollment enrollment, Course course)
    {
        var alreadyIssued = await _db.Certificates
            .AnyAsync(c => c.EnrollmentID == enrollment.EnrollmentID);

        if (alreadyIssued) return;

        var issueDate = DateTime.UtcNow;

        _db.Certificates.Add(new Certificate
        {
            EnrollmentID = enrollment.EnrollmentID,
            CertificateCode = GenerateCertificateCode(),
            IssueDate = issueDate,
            ExpiryDate = course.CertificateValidityMonths is int months
                ? issueDate.AddMonths(months)
                : null, // course has no validity period set — never expires
        });
    }

    // Short, unique, human-typeable code, e.g. "CERT-8F3K9QX2".
    // GUID-based rather than sequential-ID-based, so it doesn't need
    // a second insert-then-update once the identity value is known.
    private static string GenerateCertificateCode()
    {
        var token = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        return $"CERT-{token}";
    }
}