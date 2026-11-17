using System.Text;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class RecordsModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }

    public List<CompanyCourseReportItem> CourseReports { get; private set; } = new();
    public List<TrainingRecordRowView> Records { get; private set; } = new();
    public List<CourseOptionView> CourseOptions { get; private set; } = new();

    public int TotalRecords => Records.Count;
    public int InProgressRecords => Records.Count(r => r.Status != "Completed");
    public int CompletedRecords => Records.Count(r => r.Status == "Completed");
    public int CertifiedRecords => Records.Count(r => r.CertificateCode != null);

    // KPI Metrics across company training
    public int ReportTotalEligible => CourseReports.Sum(r => r.EligibleStaff);
    public int ReportTotalEnrolled => CourseReports.Sum(r => r.EnrolledCount);
    public int ReportInProgress => CourseReports.Sum(r => r.InProgressCount);
    public int ReportCompleted => CourseReports.Sum(r => r.CompletedCount);
    public int ReportOverdue => CourseReports.Sum(r => r.OverdueCount);
    public int ReportCompletionRate => ReportTotalEnrolled > 0
        ? (int)Math.Round((double)ReportCompleted / ReportTotalEnrolled * 100)
        : 0;

    [BindProperty(SupportsGet = true)]
    public string View { get; set; } = "overview";

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? CourseId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    public sealed record CourseOptionView(long Id, string Title);

    public sealed record CompanyCourseReportItem(
        long CourseId,
        string CourseTitle,
        string AudienceScope,
        string AudienceSummary,
        int EligibleStaff,
        int EnrolledCount,
        int InProgressCount,
        int CompletedCount,
        int OverdueCount,
        int CompletionRate
    );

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
        bool? QuizPassed,
        bool IsOverdue,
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

        var courses = await db.Courses
            .AsNoTracking()
            .Include(c => c.TargetDepartments)
                .ThenInclude(td => td.Department)
            .Include(c => c.TargetEmployees)
            .Include(c => c.AudienceCompanies)
            .Include(c => c.AudienceDepartments)
            .Where(c => c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId.Value))
            .OrderBy(c => c.Title)
            .ToListAsync(ct);

        var activeEmployees = await db.Employees
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId.Value && e.DeletedAt == null && e.IsActive)
            .Select(e => new { e.Id, e.CompanyId, e.DepartmentId })
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var courseIds = courses.Select(c => c.Id).ToList();

        var allEnrollments = await db.CourseEnrollments
            .AsNoTracking()
            .Include(e => e.Employee)
                .ThenInclude(emp => emp!.Department)
            .Include(e => e.Course)
                .ThenInclude(c => c!.Quizzes)
            .Include(e => e.Certificates)
            .Where(e => courseIds.Contains(e.CourseId) && e.CompanyId == companyId.Value && e.DeletedAt == null && !e.RemovedByHr)
            .ToListAsync(ct);

        var reportList = new List<CompanyCourseReportItem>();
        foreach (var c in courses)
        {
            int eligibleCount;
            var isShared = c.CompanyId == null;

            if (isShared)
            {
                var isAll = string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase);
                var audComp = c.AudienceCompanies.FirstOrDefault(ac => ac.CompanyId == companyId.Value && ac.DeletedAt == null);
                if (isAll || (audComp != null && audComp.AllDepartments))
                {
                    eligibleCount = activeEmployees.Count;
                }
                else if (audComp != null)
                {
                    var compDeptIds = c.AudienceDepartments
                        .Where(ad => ad.CompanyId == companyId.Value && ad.DeletedAt == null)
                        .Select(ad => ad.DepartmentId)
                        .ToHashSet();
                    eligibleCount = activeEmployees.Count(e => compDeptIds.Contains(e.DepartmentId));
                }
                else
                {
                    eligibleCount = 0;
                }
            }
            else
            {
                var audType = c.TargetAudienceType ?? "ALL";
                if (audType == "ALL")
                {
                    eligibleCount = activeEmployees.Count;
                }
                else if (audType == "DEPARTMENT")
                {
                    var deptIds = c.TargetDepartments.Where(td => td.DeletedAt == null).Select(td => td.DepartmentId).ToHashSet();
                    eligibleCount = activeEmployees.Count(e => deptIds.Contains(e.DepartmentId));
                }
                else // INDIVIDUAL
                {
                    var empIds = c.TargetEmployees.Where(te => te.DeletedAt == null).Select(te => te.EmployeeId).ToHashSet();
                    eligibleCount = activeEmployees.Count(e => empIds.Contains(e.Id));
                }
            }

            var courseEnr = allEnrollments.Where(e => e.CourseId == c.Id).ToList();
            var enrolledCount = courseEnr.Count;
            var completedCount = courseEnr.Count(e => e.Status == "Completed");
            var inProgressCount = courseEnr.Count(e => e.Status != "Completed");
            var overdueCount = courseEnr.Count(e => e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now);
            var completionRate = enrolledCount > 0 ? (int)Math.Round((double)completedCount / enrolledCount * 100) : 0;

            var audSummary = isShared
                ? (string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase) ? Loc.T("All Employees (Shared)") : Loc.T("Selected Departments (Shared)"))
                : (c.TargetAudienceType switch
                {
                    "DEPARTMENT" => FormatDeptSummary(c.TargetDepartments, translate: true),
                    "INDIVIDUAL" => Loc.T("{0} Staff", c.TargetEmployees.Count(te => te.DeletedAt == null)),
                    _ => Loc.T("All Employees")
                });

            reportList.Add(new CompanyCourseReportItem(
                c.Id,
                c.Title,
                isShared ? (c.AudienceScope ?? "ALL") : (c.TargetAudienceType ?? "ALL"),
                audSummary,
                eligibleCount,
                enrolledCount,
                inProgressCount,
                completedCount,
                overdueCount,
                completionRate
            ));
        }

        if (CourseId.HasValue && CourseId.Value > 0)
        {
            CourseReports = reportList.Where(r => r.CourseId == CourseId.Value).ToList();
        }
        else
        {
            CourseReports = reportList;
        }

        var filteredEnr = allEnrollments.AsEnumerable();

        if (CourseId.HasValue && CourseId.Value > 0)
        {
            filteredEnr = filteredEnr.Where(e => e.CourseId == CourseId.Value);
        }

        if (!string.IsNullOrWhiteSpace(Status))
        {
            if (string.Equals(Status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                filteredEnr = filteredEnr.Where(e => e.Status == "Completed");
            }
            else if (string.Equals(Status, "In Progress", StringComparison.OrdinalIgnoreCase))
            {
                filteredEnr = filteredEnr.Where(e => e.Status != "Completed");
            }
            else if (string.Equals(Status, "Overdue", StringComparison.OrdinalIgnoreCase))
            {
                filteredEnr = filteredEnr.Where(e => e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now);
            }
        }

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var term = Search.Trim();
            filteredEnr = filteredEnr.Where(e =>
                (e.Employee != null && (
                    (e.Employee.FullName != null && e.Employee.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                    (e.Employee.EmployeeNo != null && e.Employee.EmployeeNo.Contains(term, StringComparison.OrdinalIgnoreCase))
                )) ||
                (e.Course != null && e.Course.Title.Contains(term, StringComparison.OrdinalIgnoreCase))
            );
        }

        Records = filteredEnr
            .OrderByDescending(e => e.EnrolledAt)
            .Select(e =>
            {
                var activeCert = e.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
                var passingScore = e.Course?.Quiz?.PassingScore ?? 80;
                var quizPassed = e.QuizScore.HasValue ? (e.Status == "Completed" || e.QuizScore.Value >= passingScore) : (bool?)null;
                var isOverdue = e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now;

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
                    quizPassed,
                    isOverdue,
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

        var now = DateTimeOffset.UtcNow;

        if (string.Equals(View, "overview", StringComparison.OrdinalIgnoreCase))
        {
            var courses = await db.Courses
                .AsNoTracking()
                .Include(c => c.TargetDepartments)
                    .ThenInclude(td => td.Department)
                .Include(c => c.TargetEmployees)
                .Include(c => c.AudienceCompanies)
                .Include(c => c.AudienceDepartments)
                .Where(c => c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId.Value))
                .OrderBy(c => c.Title)
                .ToListAsync(ct);

            var activeEmployees = await db.Employees
                .AsNoTracking()
                .Where(e => e.CompanyId == companyId.Value && e.DeletedAt == null && e.IsActive)
                .Select(e => new { e.Id, e.CompanyId, e.DepartmentId })
                .ToListAsync(ct);

            var courseIds = courses.Select(c => c.Id).ToList();
            var allEnrollments = await db.CourseEnrollments
                .AsNoTracking()
                .Where(e => courseIds.Contains(e.CourseId) && e.CompanyId == companyId.Value && e.DeletedAt == null && !e.RemovedByHr)
                .ToListAsync(ct);

            var sbOverview = new StringBuilder();
            sbOverview.AppendLine("Course Title,Audience Scope,Audience Summary,Eligible Staff,Total Enrolled,In Progress,Completed,Overdue,Completion Rate %");

            foreach (var c in courses)
            {
                if (CourseId.HasValue && CourseId.Value > 0 && c.Id != CourseId.Value) continue;

                int eligibleCount;
                var isShared = c.CompanyId == null;

                if (isShared)
                {
                    var isAll = string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase);
                    var audComp = c.AudienceCompanies.FirstOrDefault(ac => ac.CompanyId == companyId.Value && ac.DeletedAt == null);
                    if (isAll || (audComp != null && audComp.AllDepartments))
                    {
                        eligibleCount = activeEmployees.Count;
                    }
                    else if (audComp != null)
                    {
                        var compDeptIds = c.AudienceDepartments
                            .Where(ad => ad.CompanyId == companyId.Value && ad.DeletedAt == null)
                            .Select(ad => ad.DepartmentId)
                            .ToHashSet();
                        eligibleCount = activeEmployees.Count(e => compDeptIds.Contains(e.DepartmentId));
                    }
                    else
                    {
                        eligibleCount = 0;
                    }
                }
                else
                {
                    var audType = c.TargetAudienceType ?? "ALL";
                    if (audType == "ALL")
                    {
                        eligibleCount = activeEmployees.Count;
                    }
                    else if (audType == "DEPARTMENT")
                    {
                        var deptIds = c.TargetDepartments.Where(td => td.DeletedAt == null).Select(td => td.DepartmentId).ToHashSet();
                        eligibleCount = activeEmployees.Count(e => deptIds.Contains(e.DepartmentId));
                    }
                    else
                    {
                        var empIds = c.TargetEmployees.Where(te => te.DeletedAt == null).Select(te => te.EmployeeId).ToHashSet();
                        eligibleCount = activeEmployees.Count(e => empIds.Contains(e.Id));
                    }
                }

                var courseEnr = allEnrollments.Where(e => e.CourseId == c.Id).ToList();
                var enrolledCount = courseEnr.Count;
                var completedCount = courseEnr.Count(e => e.Status == "Completed");
                var inProgressCount = courseEnr.Count(e => e.Status != "Completed");
                var overdueCount = courseEnr.Count(e => e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now);
                var completionRate = enrolledCount > 0 ? (int)Math.Round((double)completedCount / enrolledCount * 100) : 0;

                var audSummary = isShared
                    ? (string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase) ? "All Employees (Shared)" : "Selected Departments (Shared)")
                    : (c.TargetAudienceType switch
                    {
                        "DEPARTMENT" => FormatDeptSummary(c.TargetDepartments),
                        "INDIVIDUAL" => $"{c.TargetEmployees.Count(te => te.DeletedAt == null)} Staff",
                        _ => "All Employees"
                    });

                sbOverview.AppendLine($"{EscapeCsv(c.Title)},{EscapeCsv(isShared ? (c.AudienceScope ?? "ALL") : (c.TargetAudienceType ?? "ALL"))},{EscapeCsv(audSummary)},{eligibleCount},{enrolledCount},{inProgressCount},{completedCount},{overdueCount},{completionRate}%");
            }

            var bytesOverview = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sbOverview.ToString())).ToArray();
            return File(bytesOverview, "text/csv", $"Course_Enrolment_Report_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv");
        }

        var query = BuildQuery(companyId.Value);

        var list = await query
            .OrderByDescending(e => e.EnrolledAt)
            .ToListAsync(ct);

        var sb = new StringBuilder();
        sb.AppendLine("Employee No,Full Name,Department,Course Title,Category,Status,Overdue,Progress %,Quiz Score %,Enrolled Date,Due Date,Completion Date,Certificate Code");

        foreach (var e in list)
        {
            var activeCert = e.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
            var isOverdue = e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now ? "Yes" : "No";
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

            sb.AppendLine($"{empNo},{name},{dept},{course},{cat},{st},{isOverdue},{prog},{score},{enrolled},{due},{completed},{cert}");
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv", $"Training_Records_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv");
    }

    private IQueryable<CourseEnrollment> BuildQuery(long companyId)
    {
        var now = DateTimeOffset.UtcNow;
        var query = db.CourseEnrollments
            .AsNoTracking()
            .Include(e => e.Employee)
                .ThenInclude(emp => emp!.Department)
            .Include(e => e.Course)
                .ThenInclude(c => c!.Quizzes)
            .Include(e => e.Certificates)
            .Where(e => e.DeletedAt == null && e.CompanyId == companyId && !e.RemovedByHr);

        if (CourseId.HasValue && CourseId.Value > 0)
        {
            query = query.Where(e => e.CourseId == CourseId.Value);
        }

        if (!string.IsNullOrWhiteSpace(Status))
        {
            if (string.Equals(Status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => e.Status == "Completed");
            }
            else if (string.Equals(Status, "In Progress", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => e.Status != "Completed");
            }
            else if (string.Equals(Status, "Overdue", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(e => e.Status != "Completed" && e.DueDate.HasValue && e.DueDate.Value < now);
            }
        }

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var term = Search.Trim();
            query = query.Where(e =>
                (e.Employee != null && (
                    (e.Employee.FullName != null && e.Employee.FullName.Contains(term)) ||
                    (e.Employee.EmployeeNo != null && e.Employee.EmployeeNo.Contains(term))
                )) ||
                (e.Course != null && e.Course.Title.Contains(term))
            );
        }

        return query;
    }

    private static string FormatDeptSummary(List<CourseTargetDepartment> targets, bool translate = false)
    {
        var active = targets.Where(t => t.DeletedAt == null && t.Department != null).ToList();
        if (active.Count == 0) return translate ? Loc.T("No Depts") : "No Depts";
        if (active.Count <= 2)
            return string.Join(", ", active.Select(d => d.Department!.DepartmentCode));
        return translate ? Loc.T("{0} Depts", active.Count) : $"{active.Count} Depts";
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
