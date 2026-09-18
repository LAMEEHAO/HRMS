using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Learning.Catalog;

// Course Catalog — the learner-facing landing page for the Learning (LMS)
// module.
public class IndexModel : PageModel
{
    private readonly HrmsDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public IndexModel(HrmsDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public List<CatalogCourseItem> Courses { get; set; } = new();

    public List<string> Categories { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string SelectedCategory { get; set; } = "All";

    // Bound from ?SearchTerm=... — applies on top of the category chips.
    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task OnGetAsync()
    {
        var userId = _userManager.GetUserId(User)!;

        var published = await _db.Courses
            .Where(c => c.Status == "Published")
            .Include(c => c.Modules)
            .Include(c => c.Quiz)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();

        var myEnrollments = await _db.CourseEnrollments
            .Where(e => e.UserId == userId)
            .ToListAsync();

        // Categories come from ALL published courses, not the filtered
        // set, so the chip row doesn't shift around while the user types.
        Categories = published
            .Select(c => c.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!.Trim())
            .Distinct()
            .OrderBy(c => c)
            .ToList();

        var filtered = SelectedCategory == "All"
            ? published
            : published
                .Where(c => string.Equals(c.Category?.Trim(), SelectedCategory, StringComparison.OrdinalIgnoreCase))
                .ToList();

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();
            filtered = filtered
                .Where(c =>
                    c.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (c.Category is not null && c.Category.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                    (c.Description is not null && c.Description.Contains(term, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        Courses = filtered.Select(c =>
        {
            var enrollment = myEnrollments.FirstOrDefault(e => e.CourseID == c.CourseID);
            return new CatalogCourseItem
            {
                CourseID = c.CourseID,
                Title = c.Title,
                Description = c.Description ?? string.Empty,
                Category = c.Category,
                ThumbnailUrl = c.ThumbnailUrl,
                IsMandatory = c.IsMandatory == true,
                ModuleCount = c.Modules.Count,
                HasQuiz = c.Quiz is not null,
                DurationMinutes = c.DurationMinutes,
                IsEnrolled = enrollment is not null,
                ProgressPercentage = enrollment?.ProgressPercentage ?? 0,
                IsCompleted = enrollment?.Status == "Completed",
            };
        }).ToList();
    }

    public async Task<IActionResult> OnPostEnrollAsync(int id)
    {
        var userId = _userManager.GetUserId(User)!;

        var course = await _db.Courses
            .FirstOrDefaultAsync(c => c.CourseID == id && c.Status == "Published");

        if (course is null)
        {
            StatusMessage = "That course is no longer available.";
            return RedirectToPage(new { SelectedCategory, SearchTerm });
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
            StatusMessage = $"Enrolled in \"{course.Title}\".";
        }

        return RedirectToPage(new { SelectedCategory, SearchTerm });
    }
}

public class CatalogCourseItem
{
    public int CourseID { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? Category { get; set; }
    public string? ThumbnailUrl { get; set; }
    public bool IsMandatory { get; set; }
    public int ModuleCount { get; set; }
    public bool HasQuiz { get; set; }
    public int? DurationMinutes { get; set; }
    public bool IsEnrolled { get; set; }
    public int ProgressPercentage { get; set; }
    public bool IsCompleted { get; set; }
}