using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HQHRMS.Services;

namespace HQHRMS.Pages.Learning.Catalog;

// Module Player — renders one module's content blocks (video/markdown/pdf/ppt)
// and lets the learner mark it complete, advancing their enrollment progress.
public class PlayerModel : PageModel
{
    private readonly HrmsDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly CertificateService _certificateService;

    public PlayerModel(HrmsDbContext db, UserManager<ApplicationUser> userManager, CertificateService certificateService)
    {
        _db = db;
        _userManager = userManager;
        _certificateService = certificateService;
    }

    public Course CourseData { get; set; } = default!;
    public CourseModule ActiveModule { get; set; } = default!;
    public bool IsCompleted { get; set; }

    public async Task<IActionResult> OnGetAsync(int courseId, int moduleId)
    {
        var gate = await LoadAndGateAsync(courseId, moduleId);
        return gate ?? Page();
    }

    public async Task<IActionResult> OnPostCompleteAsync(int courseId, int moduleId)
    {
        var gate = await LoadAndGateAsync(courseId, moduleId);
        if (gate is not null) return gate;

        var userId = _userManager.GetUserId(User)!;
        var enrollment = await _db.CourseEnrollments
            .FirstOrDefaultAsync(e => e.CourseID == courseId && e.UserId == userId);

        if (enrollment is null) return RedirectToPage("/Learning/Catalog/Index");

        var completed = SplitCsv(enrollment.CompletedItemsCsv);
        if (!completed.Contains(moduleId.ToString()))
        {
            completed.Add(moduleId.ToString());
        }

        var totalItems = CourseData.Modules.Count + (CourseData.Quiz is not null ? 1 : 0);
        var progress = totalItems == 0 ? 100 : (int)Math.Round(completed.Count * 100.0 / totalItems);

        enrollment.CompletedItemsCsv = string.Join(",", completed);
        enrollment.ProgressPercentage = Math.Min(progress, 100);

        // No quiz to gate completion on — finishing the last module finishes the course.
        if (CourseData.Quiz is null && completed.Count >= CourseData.Modules.Count)
        {
            enrollment.Status = "Completed";
            enrollment.ProgressPercentage = 100;
            enrollment.CompletionDate = DateTime.UtcNow;
            await _certificateService.IssueIfNotExistsAsync(enrollment, CourseData);
        }

        await _db.SaveChangesAsync();

        return RedirectToPage("/Learning/Catalog/Track", new { id = courseId });
    }
    
    // Turns a YouTube/Vimeo watch-page URL into its embeddable iframe URL.
    // Returns null for anything else (assumed to be a direct video file
    // URL, which gets played with a plain <video> tag instead).
    public static string? GetVideoEmbedUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        var yt = System.Text.RegularExpressions.Regex.Match(url,
            @"(?:youtube\.com/watch\?v=|youtu\.be/|youtube\.com/embed/)([\w-]{6,})");
        if (yt.Success)
        {
            return $"https://www.youtube.com/embed/{yt.Groups[1].Value}";
        }

        var vimeo = System.Text.RegularExpressions.Regex.Match(url, @"vimeo\.com/(\d+)");
        if (vimeo.Success)
        {
            return $"https://player.vimeo.com/video/{vimeo.Groups[1].Value}";
        }

        return null;
    }

    // Loads the course/module and enforces sequential unlocking; returns a
    // redirect if access isn't allowed (wrong module, not enrolled, locked),
    // or null if it's fine for the caller to keep going.
    private async Task<IActionResult?> LoadAndGateAsync(int courseId, int moduleId)
    {
        var course = await _db.Courses
            .Include(c => c.Modules.OrderBy(m => m.SortOrder))
                .ThenInclude(m => m.Blocks.OrderBy(b => b.SortOrder))
            .Include(c => c.Quiz)
            .FirstOrDefaultAsync(c => c.CourseID == courseId && c.Status == "Published");

        if (course is null) return RedirectToPage("/Learning/Catalog/Index");

        var module = course.Modules.FirstOrDefault(m => m.ModuleID == moduleId);
        if (module is null) return RedirectToPage("/Learning/Catalog/Track", new { id = courseId });

        var userId = _userManager.GetUserId(User)!;
        var enrollment = await _db.CourseEnrollments
            .FirstOrDefaultAsync(e => e.CourseID == courseId && e.UserId == userId);

        if (enrollment is null) return RedirectToPage("/Learning/Catalog/Index");

        var completed = SplitCsv(enrollment.CompletedItemsCsv);

        // Sequential gate: every module before this one must already be done.
        foreach (var m in course.Modules)
        {
            if (m.ModuleID == moduleId) break;
            if (!completed.Contains(m.ModuleID.ToString()))
            {
                return RedirectToPage("/Learning/Catalog/Track", new { id = courseId });
            }
        }

        CourseData = course;
        ActiveModule = module;
        IsCompleted = completed.Contains(moduleId.ToString());
        return null;
    }

    private static List<string> SplitCsv(string? csv) =>
        (csv ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    
}