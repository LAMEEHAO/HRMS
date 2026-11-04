using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class SharedLibraryModel(
    ISharedCourseLibraryService sharedLibrary,
    INavigationPermissionService navigation,
    HrmsDbContext db) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanDelete { get; private set; }
    public bool CanApprove { get; private set; }

    public string CurrentTab { get; private set; } = "courses";
    public string? SearchQuery { get; private set; }
    public string? StatusFilter { get; private set; }
    public long? SelectedCourseId { get; private set; }
    public long? SelectedCompanyId { get; private set; }

    public List<SharedCourseListItem> Courses { get; private set; } = new();
    public List<SharedCourseAggregateReportItem> Report { get; private set; } = new();
    public List<SharedCourseLearnerReportItem> LearnerReport { get; private set; } = new();
    public List<Company> AvailableCompanies { get; private set; } = new();
    public List<AuditLog> AuditLogs { get; private set; } = new();

    public int TotalCourses => Courses.Count;
    public int PublishedCourses => Courses.Count(c => c.CourseStatus == "Published");
    public int DraftCourses => Courses.Count(c => c.CourseStatus == "Draft");
    public int TotalEnrolments => Courses.Sum(c => c.TotalEnrolments);

    public int ReportTotalEnrolled => Report.Sum(r => r.EnrolledCount);
    public int ReportInProgress => Report.Sum(r => r.InProgressCount);
    public int ReportCompleted => Report.Sum(r => r.CompletedCount);
    public int ReportOverdue => Report.Sum(r => r.OverdueCount);
    public int ReportCompletionRate => ReportTotalEnrolled > 0 ? (int)Math.Round((double)ReportCompleted / ReportTotalEnrolled * 100) : 0;

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(
        string? tab,
        string? q,
        string? status,
        long? courseId,
        long? companyId,
        CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct))
        {
            return Forbid();
        }

        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null) return Forbid();

        CanCreate = access.CanCreate;
        CanEdit = access.CanEdit;
        CanDelete = access.CanDelete;
        CanApprove = access.CanApprove;

        CurrentTab = string.IsNullOrWhiteSpace(tab) ? "courses" : tab.ToLowerInvariant();
        SearchQuery = q;
        StatusFilter = status;
        SelectedCourseId = courseId;
        SelectedCompanyId = companyId;

        if (CurrentTab == "report")
        {
            Report = await sharedLibrary.GetAggregateReportAsync(courseId, ct);
            LearnerReport = await sharedLibrary.GetLearnerReportAsync(courseId, companyId, status, q, ct);
            Courses = await sharedLibrary.ListCoursesAsync(null, null, ct);
            AvailableCompanies = await db.Companies
                .AsNoTracking()
                .Where(c => c.DeletedAt == null && c.IsActive)
                .OrderBy(c => c.CompanyName)
                .ToListAsync(ct);
        }
        else if (CurrentTab == "audit")
        {
            AuditLogs = await sharedLibrary.GetPlatformAuditLogsAsync(ct);
        }
        else
        {
            Courses = await sharedLibrary.ListCoursesAsync(q, status, ct);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSubmitVersionAsync(long courseId, long versionId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var result = await sharedLibrary.SubmitVersionAsync(courseId, versionId, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
        }
        else
        {
            Message = result.Message;
        }

        return RedirectToPage(new { tab = "courses" });
    }

    public async Task<IActionResult> OnPostPublishVersionAsync(long courseId, long versionId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var result = await sharedLibrary.PublishVersionAsync(courseId, versionId, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
        }
        else
        {
            Message = result.Message;
        }

        return RedirectToPage(new { tab = "courses" });
    }

    public async Task<IActionResult> OnPostRetireVersionAsync(long courseId, long versionId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var result = await sharedLibrary.RetireVersionAsync(courseId, versionId, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
        }
        else
        {
            Message = result.Message;
        }

        return RedirectToPage(new { tab = "courses" });
    }

    public async Task<IActionResult> OnPostCreateDraftAsync(long courseId, string? changeNote, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var result = await sharedLibrary.CreateDraftFromPublishedAsync(courseId, User, changeNote, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
            return RedirectToPage(new { tab = "courses" });
        }

        Message = result.Message;
        return RedirectToPage("/Learning/SharedCourseEdit", new { id = courseId, versionId = result.VersionId });
    }

    public async Task<IActionResult> OnPostMoveLearnersAsync(long courseId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var result = await sharedLibrary.MoveLearnersToLatestVersionAsync(courseId, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
        }
        else
        {
            Message = result.Message;
        }

        return RedirectToPage(new { tab = "courses" });
    }

    public async Task<IActionResult> OnPostDeleteCourseAsync(long courseId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var result = await sharedLibrary.DeleteCourseAsync(courseId, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
        }
        else
        {
            Message = result.Message;
        }

        return RedirectToPage(new { tab = "courses" });
    }
}
