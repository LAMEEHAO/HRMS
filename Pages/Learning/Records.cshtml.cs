using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class RecordsModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }

    public List<TrainingRecordRowView> Records { get; private set; } = new();
    public List<CourseOptionView> CourseOptions { get; private set; } = new();

    public int TotalRecords => Records.Count;
    public int CompletedCount => Records.Count(r => r.Status == "Completed");
    public int InProgressCount => Records.Count(r => r.Status == "In Progress");
    public int PassingCount => Records.Count(r => r.QuizScore >= 80);

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? CourseId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    public sealed record CourseOptionView(long Id, string Title);

    public sealed record TrainingRecordRowView(
        long EnrollmentId,
        long EmployeeId,
        string EmployeeNo,
        string FullName,
        string? DepartmentName,
        long CourseId,
        string CourseTitle,
        string? Category,
        string Status,
        int ProgressPercentage,
        int? QuizScore,
        DateTimeOffset EnrolledAt,
        DateTimeOffset? CompletionDate,
        long? CertificateId,
        string? CertificateCode
    );

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await navigation.GetModuleAccessAsync(User, "training-records", ct);
        if (access is null)
        {
            access = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
            if (access is null) return Forbid();
        }

        CanManage = access.CanCreate || access.CanEdit;
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();

        CourseOptions = await db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId))
            .OrderBy(c => c.Title)
            .Select(c => new CourseOptionView(c.Id, c.Title))
            .ToListAsync(ct);

        var query = db.CourseEnrollments
            .AsNoTracking()
            .Include(e => e.Employee)
                .ThenInclude(emp => emp!.Department)
            .Include(e => e.Course)
            .Include(e => e.Certificate)
            .Where(e => e.DeletedAt == null && (e.CompanyId == companyId || (e.Employee != null && e.Employee.CompanyId == companyId)));

        if (CourseId.HasValue)
        {
            query = query.Where(e => e.CourseId == CourseId.Value);
        }

        if (!string.IsNullOrWhiteSpace(Status))
        {
            query = query.Where(e => e.Status == Status);
        }

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var term = Search.Trim();
            query = query.Where(e =>
                (e.Employee != null && (e.Employee.FullName != null && e.Employee.FullName.Contains(term) || (e.Employee.EmployeeNo != null && e.Employee.EmployeeNo.Contains(term)))) ||
                (e.Course != null && e.Course.Title.Contains(term))
            );
        }

        var list = await query
            .OrderByDescending(e => e.EnrolledAt)
            .ToListAsync(ct);

        Records = list.Select(e => new TrainingRecordRowView(
            e.Id,
            e.EmployeeId,
            e.Employee?.EmployeeNo ?? $"EMP-{e.EmployeeId}",
            e.Employee?.FullName ?? "Unknown Employee",
            e.Employee?.Department?.DepartmentName,
            e.CourseId,
            e.Course?.Title ?? "Course",
            e.Course?.Category,
            e.Status,
            e.ProgressPercentage,
            e.QuizScore,
            e.EnrolledAt,
            e.CompletionDate,
            e.Certificate?.Id,
            e.Certificate?.CertificateCode
        )).ToList();

        return Page();
    }
}
