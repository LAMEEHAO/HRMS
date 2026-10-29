using System.Text;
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
    public int InProgressRecords => Records.Count(r => r.Status == "In Progress");
    public int CompletedRecords => Records.Count(r => r.Status == "Completed");
    public int CertifiedRecords => Records.Count(r => r.CertificateCode != null);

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
        DateTimeOffset? DueDate,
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
        if (!companyId.HasValue) return Forbid();

        CourseOptions = await db.Courses
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId.Value))
            .OrderBy(c => c.Title)
            .Select(c => new CourseOptionView(c.Id, c.Title))
            .ToListAsync(ct);

        var query = BuildQuery(companyId.Value);

        var list = await query
            .OrderByDescending(e => e.EnrolledAt)
            .ToListAsync(ct);

        Records = list.Select(e =>
        {
            var activeCert = e.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
            return new TrainingRecordRowView(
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
                e.DueDate,
                e.CompletionDate,
                activeCert?.Id,
                activeCert?.CertificateCode
            );
        }).ToList();

        return Page();
    }

    public async Task<IActionResult> OnGetExportCsvAsync(CancellationToken ct)
    {
        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var query = BuildQuery(companyId.Value);

        var list = await query
            .OrderByDescending(e => e.EnrolledAt)
            .ToListAsync(ct);

        var sb = new StringBuilder();
        sb.AppendLine("Employee No,Full Name,Department,Course Title,Category,Status,Progress %,Quiz Score %,Enrolled Date,Due Date,Completion Date,Certificate Code");

        foreach (var e in list)
        {
            var activeCert = e.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
            var empNo = EscapeCsv(e.Employee?.EmployeeNo ?? "");
            var name = EscapeCsv(e.Employee?.FullName ?? "");
            var dept = EscapeCsv(e.Employee?.Department?.DepartmentName ?? "General");
            var course = EscapeCsv(e.Course?.Title ?? "");
            var cat = EscapeCsv(e.Course?.Category ?? "");
            var st = EscapeCsv(e.Status);
            var prog = e.ProgressPercentage.ToString();
            var score = e.QuizScore?.ToString() ?? "";
            var enrolled = e.EnrolledAt.ToString("yyyy-MM-dd");
            var due = e.DueDate?.ToString("yyyy-MM-dd") ?? "";
            var completed = e.CompletionDate?.ToString("yyyy-MM-dd") ?? "";
            var cert = EscapeCsv(activeCert?.CertificateCode ?? "");

            sb.AppendLine($"{empNo},{name},{dept},{course},{cat},{st},{prog},{score},{enrolled},{due},{completed},{cert}");
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv", $"Training_Records_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv");
    }

    private IQueryable<CourseEnrollment> BuildQuery(long companyId)
    {
        var query = db.CourseEnrollments
            .AsNoTracking()
            .Include(e => e.Employee)
                .ThenInclude(emp => emp!.Department)
            .Include(e => e.Course)
            .Include(e => e.Certificates)
            .Where(e => e.DeletedAt == null && e.CompanyId == companyId);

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

        return query;
    }

    private static string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
        return value;
    }
}
