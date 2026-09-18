using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Learning.Dashboard;

// Learner-facing "my learning" snapshot (mirrors learnhr's DashboardView) —
// separate from the Course Catalog (browse everything) and Manage Courses
// (admin CRUD). Reachable by all four roles via the "Learning (LMS)"
// sidebar link (see NavConfig.cs), unlike Catalog which is still
// admin-gated while that page is being tested.
public class IndexModel : PageModel
{
    private readonly HrmsDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public IndexModel(HrmsDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public string FirstName { get; set; } = string.Empty;

    public List<ActionRequiredItem> ActionRequired { get; set; } = new();
    public List<InProgressItem> InProgress { get; set; } = new();
    public List<CompletedItem> Completed { get; set; } = new();

    public async Task OnGetAsync()
    {
        var userId = _userManager.GetUserId(User)!;
        var user = await _userManager.GetUserAsync(User);
        FirstName = string.IsNullOrWhiteSpace(user?.FullName)
            ? "there"
            : user!.FullName.Split(' ')[0];

        var myEnrollments = await _db.CourseEnrollments
            .Include(e => e.Course)
            .Where(e => e.UserId == userId)
            .ToListAsync();

        var enrollmentIds = myEnrollments.Select(e => e.EnrollmentID).ToList();
        var myCertificates = await _db.Certificates
            .Where(c => enrollmentIds.Contains(c.EnrollmentID))
            .ToListAsync();

        var mandatoryCourses = await _db.Courses
            .Where(c => c.IsMandatory == true && c.Status == "Published")
            .ToListAsync();

        var completedCourseIds = myEnrollments
            .Where(e => e.Status == "Completed")
            .Select(e => e.CourseID)
            .ToHashSet();

        // ---- Action Required: mandatory + published, not yet completed ----
        ActionRequired = mandatoryCourses
            .Where(c => !completedCourseIds.Contains(c.CourseID))
            .Select(c =>
            {
                var enrollment = myEnrollments.FirstOrDefault(e => e.CourseID == c.CourseID);
                return new ActionRequiredItem
                {
                    CourseID = c.CourseID,
                    Title = c.Title,
                    Description = c.Description ?? string.Empty,
                    IsEnrolled = enrollment is not null,
                    ProgressPercentage = enrollment?.ProgressPercentage ?? 0,
                };
            })
            .ToList();

        // A mandatory course already shown above doesn't need to repeat
        // below — Action Required is the more useful place for it.
        var actionRequiredCourseIds = ActionRequired.Select(a => a.CourseID).ToHashSet();

        // ---- In Progress: everything else not completed ----
        InProgress = myEnrollments
            .Where(e => e.Status != "Completed"
                        && e.Course is not null
                        && !actionRequiredCourseIds.Contains(e.CourseID))
            .Select(e => new InProgressItem
            {
                CourseID = e.CourseID,
                Title = e.Course!.Title,
                ThumbnailUrl = e.Course.ThumbnailUrl,
                ProgressPercentage = e.ProgressPercentage,
            })
            .ToList();

        // ---- Completed: link straight to the certificate when one exists ----
        Completed = myEnrollments
            .Where(e => e.Status == "Completed" && e.Course is not null)
            .Select(e =>
            {
                var cert = myCertificates.FirstOrDefault(c => c.EnrollmentID == e.EnrollmentID);
                return new CompletedItem
                {
                    CourseID = e.CourseID,
                    Title = e.Course!.Title,
                    CompletedOn = e.CompletionDate ?? e.EnrolledAt,
                    CertificateID = cert?.CertificateID,
                };
            })
            .OrderByDescending(c => c.CompletedOn)
            .ToList();
    }

    // Lets "Start Course" enroll directly from the Dashboard instead of
    // routing through Catalog/Index — Catalog is admin-gated right now,
    // but the Dashboard (and mandatory courses on it) needs to work for
    // every role.
    public async Task<IActionResult> OnPostEnrollAsync(int id)
    {
        var userId = _userManager.GetUserId(User)!;

        var course = await _db.Courses
            .FirstOrDefaultAsync(c => c.CourseID == id && c.Status == "Published");

        if (course is null)
        {
            return RedirectToPage();
        }

        var alreadyEnrolled = await _db.CourseEnrollments
            .AnyAsync(e => e.CourseID == id && e.UserId == userId);

        if (!alreadyEnrolled)
        {
            _db.CourseEnrollments.Add(new CourseEnrollment
            {
                CourseID = id,
                UserId = userId,
                Status = "In Progress",
                ProgressPercentage = 0,
            });
            await _db.SaveChangesAsync();
        }

        return RedirectToPage("/Learning/Catalog/Track", new { id });
    }
}

public class ActionRequiredItem
{
    public int CourseID { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsEnrolled { get; set; }
    public int ProgressPercentage { get; set; }
}

public class InProgressItem
{
    public int CourseID { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? ThumbnailUrl { get; set; }
    public int ProgressPercentage { get; set; }
}

public class CompletedItem
{
    public int CourseID { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime CompletedOn { get; set; }
    public int? CertificateID { get; set; }
}