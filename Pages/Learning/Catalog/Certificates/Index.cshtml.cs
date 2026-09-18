using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Learning.Catalog.Certificates;

// "My Certificates" — every certificate the signed-in learner has earned.
// Status (Active / Expiring Soon / Expired) is computed here at render
// time from ExpiryDate vs. today; it is never stored, so no background
// job is needed to keep a status column in sync.
public class IndexModel : PageModel
{
    private readonly HrmsDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public IndexModel(HrmsDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public List<CertificateListItem> Certificates { get; set; } = new();

    public async Task OnGetAsync()
    {
        var userId = _userManager.GetUserId(User)!;

        var certs = await _db.Certificates
            .Include(c => c.Enrollment!)
                .ThenInclude(e => e.Course!)
            .Where(c => c.Enrollment!.UserId == userId)
            .OrderByDescending(c => c.IssueDate)
            .ToListAsync();

        Certificates = certs.Select(c => new CertificateListItem
        {
            CertificateID = c.CertificateID,
            CourseTitle = c.Enrollment!.Course!.Title,
            CertificateCode = c.CertificateCode,
            IssueDate = c.IssueDate,
            ExpiryDate = c.ExpiryDate,
            Status = ComputeStatus(c.ExpiryDate),
        }).ToList();
    }

    // Null ExpiryDate means the course has no validity period set, so
    // there's nothing to show a status badge for at all (returns null).
    public static string? ComputeStatus(DateTime? expiryDate)
    {
        if (expiryDate is null) return null;

        var daysLeft = (expiryDate.Value.Date - DateTime.UtcNow.Date).TotalDays;
        if (daysLeft < 0) return "Expired";
        if (daysLeft <= 30) return "Expiring Soon";
        return "Active";
    }
}

public class CertificateListItem
{
    public int CertificateID { get; set; }
    public string CourseTitle { get; set; } = string.Empty;
    public string CertificateCode { get; set; } = string.Empty;
    public DateTime IssueDate { get; set; }
    public DateTime? ExpiryDate { get; set; }
    public string? Status { get; set; }
}