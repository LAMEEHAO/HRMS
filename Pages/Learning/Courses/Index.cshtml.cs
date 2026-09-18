using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Learning.Courses;

// Course management (create/edit/delete) — this folder is gated to
// hr_manager and superadmin only via Program.cs's
// AuthorizeFolder("/Learning/Courses", "CourseManagementAccess") convention.
public class IndexModel : PageModel
{
    private readonly HrmsDbContext _db;

    public IndexModel(HrmsDbContext db)
    {
        _db = db;
    }

    public List<Course> Courses { get; set; } = new();

    // Bound from ?SearchTerm=... so the search box survives page reloads
    // and can be linked to directly.
    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task OnGetAsync()
    {
        var query = _db.Courses
            .Include(c => c.Modules)
            .Include(c => c.Quiz)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();
            query = query.Where(c =>
                c.Title.Contains(term) ||
                (c.Category != null && c.Category.Contains(term)));
        }

        Courses = await query
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();
    }

    // Mirrors the prototype's handleTogglePublish: same publish-guard rules
    // (needs at least one content block, and an attached quiz must have questions).
    public async Task<IActionResult> OnPostTogglePublishAsync(int id)
    {
        var course = await _db.Courses
            .Include(c => c.Modules).ThenInclude(m => m.Blocks)
            .Include(c => c.Quiz).ThenInclude(q => q!.Questions)
            .FirstOrDefaultAsync(c => c.CourseID == id);

        if (course is null)
        {
            return RedirectToPage(new { SearchTerm });
        }

        if (course.Status == "Published")
        {
            course.Status = "Draft";
            StatusMessage = $"\"{course.Title}\" was unpublished.";
        }
        else
        {
            var hasBlocks = course.Modules.Any(m => m.Blocks.Count > 0);
            if (!hasBlocks)
            {
                StatusMessage = "Cannot publish: add at least one content block to a module first.";
                return RedirectToPage(new { SearchTerm });
            }

            if (course.Quiz is not null && course.Quiz.Questions.Count == 0)
            {
                StatusMessage = "Cannot publish: the attached quiz has no questions. Edit the course to add questions or remove the quiz.";
                return RedirectToPage(new { SearchTerm });
            }

            course.Status = "Published";

            // This is a plain status toggle — it never touches Modules,
            // Blocks, or Quiz, so nothing about the content actually
            // changed. Existing enrollments' progress is still valid
            // against the unchanged module/block IDs, so leave it alone.
            StatusMessage = $"\"{course.Title}\" was published.";
        }

        await _db.SaveChangesAsync();
        return RedirectToPage(new { SearchTerm });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var course = await _db.Courses.FindAsync(id);
        if (course is null)
        {
            return RedirectToPage(new { SearchTerm });
        }

        _db.Courses.Remove(course);

        try
        {
            await _db.SaveChangesAsync();
            StatusMessage = $"\"{course.Title}\" and all its enrollment and certificate records were deleted.";
        }
        catch (DbUpdateException)
        {
            _db.Entry(course).State = EntityState.Unchanged;
            StatusMessage = $"Cannot delete \"{course.Title}\": it is still referenced by other records that couldn't be removed automatically.";
        }

        return RedirectToPage(new { SearchTerm });
    }
}