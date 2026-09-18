using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Learning.Catalog;

// Course Syllabus & Tracking — shown after a learner clicks Continue/Review
// on a catalog card. Mirrors learnhr's CourseTrackingView: modules unlock
// sequentially, and the quiz (if any) unlocks once every module is done.
public class TrackModel : PageModel
{
    private readonly HrmsDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public TrackModel(HrmsDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public Course CourseData { get; set; } = default!;
    public CourseEnrollment Enrollment { get; set; } = default!;
    public List<string> CompletedItems { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var course = await _db.Courses
            .Include(c => c.Modules.OrderBy(m => m.SortOrder))
                .ThenInclude(m => m.Blocks)
            .Include(c => c.Quiz)
                .ThenInclude(q => q!.Questions)
            .FirstOrDefaultAsync(c => c.CourseID == id && c.Status == "Published");

        if (course is null)
        {
            return RedirectToPage("/Learning/Catalog/Index");
        }

        var userId = _userManager.GetUserId(User)!;
        var enrollment = await _db.CourseEnrollments
            .FirstOrDefaultAsync(e => e.CourseID == id && e.UserId == userId);

        // Can't track a course you haven't enrolled in — send them back to enroll first.
        if (enrollment is null)
        {
            return RedirectToPage("/Learning/Catalog/Index");
        }

        CourseData = course;
        Enrollment = enrollment;
        CompletedItems = (enrollment.CompletedItemsCsv ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        return Page();
    }
}