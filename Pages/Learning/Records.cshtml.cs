using System.Text;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class RecordsModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    ICompanyTimeService? companyTime = null) : PageModel
{
    private readonly ICompanyTimeService _companyTime = companyTime ?? new CompanyTimeService(db, companyContext);

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool CanExport { get; private set; }
    public bool CanAssignUsers { get; private set; }
    public bool CanViewCatalogue { get; private set; }
    public bool CanViewMyTraining { get; private set; }
    public bool CanViewTeamTraining { get; private set; }
    public bool CanViewAudit { get; private set; }

    public const int PageSize = 25;
    public const int OverviewPageSize = 15;

    public List<CompanyCourseReportItem> CourseReports { get; private set; } = new();
    public List<CompanyCourseReportItem> PagedCourseReports { get; private set; } = new();
    public List<TrainingRecordRowView> Records { get; private set; } = new();
    public List<CourseOptionView> CourseOptions { get; private set; } = new();
    public List<DepartmentOptionView> DepartmentOptions { get; private set; } = new();

    public int TotalRecords { get; private set; }
    public int InProgressRecords { get; private set; }
    public int CompletedRecords { get; private set; }
    public int CertifiedRecords { get; private set; }
    public int ExpiredCertRecords { get; private set; }

    // Status pill counts (scoped to current search/course/department/version before status filter)
    public int StatusAllCount { get; private set; }
    public int StatusInProgressCount { get; private set; }
    public int StatusCompletedCount { get; private set; }
    public int StatusOverdueCount { get; private set; }
    public int StatusExpiredCertCount { get; private set; }

    // Pagination metadata
    public int TotalFilteredRecords { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalFilteredRecords / (double)PageSize));

    public int TotalFilteredCourses { get; private set; }
    public int TotalOverviewPages => Math.Max(1, (int)Math.Ceiling(TotalFilteredCourses / (double)OverviewPageSize));

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty(SupportsGet = true)]
    public int OverviewPageNumber { get; set; } = 1;

    // KPI Metrics across company training
    public int ActiveCompanyStaffCount { get; private set; }
    public bool IsCourseScoped => CourseId.HasValue && CourseId.Value > 0;
    public int ReportTotalEligible => IsCourseScoped
        ? CourseReports.Sum(r => r.EligibleStaff)
        : ActiveCompanyStaffCount;
    public int ReportTotalEnrolled => CourseReports.Sum(r => r.EnrolledCount);
    public int ReportInProgress => CourseReports.Sum(r => r.InProgressCount);
    public int ReportCompleted => CourseReports.Sum(r => r.CompletedCount);
    public int ReportOverdue => CourseReports.Sum(r => r.OverdueCount);
    public int ReportExpiredCerts => CourseReports.Sum(r => r.ExpiredCertCount);
    public int ReportNeedsAttention => ReportOverdue + ReportExpiredCerts;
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
    public long? DepartmentId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? VersionFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SortBy { get; set; }

    public string NormalizedView => string.Equals(View?.Trim(), "learners", StringComparison.OrdinalIgnoreCase)
        ? "learners"
        : "overview";

    public string NormalizedVersionFilter => (VersionFilter ?? "all").Trim().ToLowerInvariant() switch
    {
        "current" => "current",
        "previous" => "previous",
        _ => "all"
    };

    public string NormalizedStatus => (Status ?? "").Trim().ToLowerInvariant() switch
    {
        "completed" => "Completed",
        "in progress" or "inprogress" => "In Progress",
        "overdue" => "Overdue",
        "expiredcert" or "expired" or "expired cert" => "ExpiredCert",
        "upcoming" => "Upcoming",
        "windowclosed" or "window closed" => "WindowClosed",
        _ => string.Empty
    };

    public string NormalizedSortBy => (SortBy ?? "").Trim().ToLowerInvariant() switch
    {
        "completion_asc" => "completion_asc",
        "completion_desc" => "completion_desc",
        "overdue" => "overdue",
        "enrolled" => "enrolled",
        "name" => "name",
        "progress_asc" => "progress_asc",
        "progress_desc" => "progress_desc",
        "title" => "title",
        "recent" => "recent",
        _ => NormalizedView == "learners" ? "recent" : "title"
    };

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(Search)
        || (CourseId.HasValue && CourseId.Value > 0)
        || (DepartmentId.HasValue && DepartmentId.Value > 0)
        || !string.IsNullOrEmpty(NormalizedStatus)
        || NormalizedVersionFilter != "all";

    public string? SelectedCourseTitle => CourseId.HasValue
        ? CourseOptions.FirstOrDefault(c => c.Id == CourseId.Value)?.Title
        : null;

    public string? SelectedDepartmentName => DepartmentId.HasValue
        ? DepartmentOptions.FirstOrDefault(d => d.Id == DepartmentId.Value)?.Name
        : null;

    public sealed record CourseOptionView(long Id, string Title);
    public sealed record DepartmentOptionView(long Id, string Name);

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
        int CompletionRate,
        int ActiveVersionNo = 1,
        string? Category = null,
        bool IsShared = false,
        string CourseStatus = "Published",
        int ExpiredCertCount = 0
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
        string? CertificateCode,
        int VersionNo = 1,
        bool IsCertificateExpired = false,
        bool IsUpcoming = false,
        bool IsWindowExpired = false,
        string EnrolledDateDisplay = "",
        string? DueDateDisplay = null,
        string? CompletionDateDisplay = null,
        string? CertificateExpiryDateDisplay = null,
        DateOnly? AvailableFrom = null,
        DateOnly? AvailableUntil = null
    )
    {
        public bool IsCompletedValid => string.Equals(Status, "Completed", StringComparison.OrdinalIgnoreCase) && !IsCertificateExpired;
        public bool IsActiveInProgress => !string.Equals(Status, "Completed", StringComparison.OrdinalIgnoreCase) && !IsUpcoming && !IsWindowExpired;
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        var auth = await ResolveAccessAsync(ct);
        if (auth is null) return Forbid();

        Definition = auth.Definition;
        CanManage = auth.CanManage;
        CanExport = auth.CanExport;
        CanAssignUsers = auth.CanAssignUsers;
        CanViewCatalogue = auth.CanViewCatalogue;
        CanViewMyTraining = auth.CanViewMyTraining;
        CanViewTeamTraining = auth.CanViewTeamTraining;
        CanViewAudit = auth.CanViewAudit;
        View = NormalizedView;

        var companyId = auth.CompanyId;
        var now = DateTimeOffset.UtcNow;
        var companyZone = await LoadCompanyTimeZoneAsync(companyId, ct);
        var today = await _companyTime.GetTodayForCompanyAsync(companyId, ct);

        var (courses, allEnrollments, activeEmployees, departments) = await LoadScopedDataAsync(companyId, ct);

        DepartmentOptions = departments;
        CourseOptions = courses.Select(c => new CourseOptionView(c.Id, c.Title)).ToList();

        var filteredEmployees = DepartmentId.HasValue && DepartmentId.Value > 0
            ? activeEmployees.Where(e => e.DepartmentId == DepartmentId.Value).ToList()
            : activeEmployees;
        ActiveCompanyStaffCount = filteredEmployees.Count;

        var courseById = courses.ToDictionary(c => c.Id);

        // Apply department scope to enrollments before overview/learner aggregations
        var deptScopedEnrollments = DepartmentId.HasValue && DepartmentId.Value > 0
            ? allEnrollments.Where(e => e.DepartmentId == DepartmentId.Value).ToList()
            : allEnrollments;

        var reportList = BuildOverviewReportItems(
            courses,
            deptScopedEnrollments,
            companyId,
            filteredEmployees.Count,
            filteredEmployees,
            now,
            today,
            translate: true);

        // Filter Course Overview by CourseId, Search, and Status
        IEnumerable<CompanyCourseReportItem> filteredCourses = reportList;
        if (CourseId.HasValue && CourseId.Value > 0)
        {
            filteredCourses = filteredCourses.Where(r => r.CourseId == CourseId.Value);
        }

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var term = Search.Trim();
            filteredCourses = filteredCourses.Where(r =>
                r.CourseTitle.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(r.Category) && r.Category.Contains(term, StringComparison.OrdinalIgnoreCase))
                || r.AudienceSummary.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (courseById.TryGetValue(r.CourseId, out var crs)
                    && crs.Versions.Any(v => !string.IsNullOrWhiteSpace(v.Title) && v.Title.Contains(term, StringComparison.OrdinalIgnoreCase))));
        }

        var overviewStatusScoped = filteredCourses.ToList();

        if (!string.IsNullOrEmpty(NormalizedStatus))
        {
            filteredCourses = NormalizedStatus switch
            {
                "Completed" => overviewStatusScoped.Where(r => r.CompletedCount > 0),
                "In Progress" => overviewStatusScoped.Where(r => r.InProgressCount > 0),
                "Overdue" => overviewStatusScoped.Where(r => r.OverdueCount > 0),
                "ExpiredCert" => overviewStatusScoped.Where(r => r.ExpiredCertCount > 0),
                _ => overviewStatusScoped
            };
        }

        CourseReports = SortCourseReports(filteredCourses, NormalizedSortBy);
        TotalFilteredCourses = CourseReports.Count;
        OverviewPageNumber = Math.Clamp(OverviewPageNumber, 1, TotalOverviewPages);
        PagedCourseReports = CourseReports
            .Skip((OverviewPageNumber - 1) * OverviewPageSize)
            .Take(OverviewPageSize)
            .ToList();

        // Build all learner rows for current CourseId / DepartmentId / Search / Version scope
        var scopedLearnerRows = BuildLearnerRows(
            deptScopedEnrollments,
            courseById,
            CourseId,
            Search,
            now,
            today,
            companyZone);

        // Status pill counts reflect whichever view is active
        if (NormalizedView == "learners")
        {
            StatusAllCount = scopedLearnerRows.Count;
            StatusInProgressCount = scopedLearnerRows.Count(r => r.IsActiveInProgress);
            StatusCompletedCount = scopedLearnerRows.Count(r => r.IsCompletedValid);
            StatusOverdueCount = scopedLearnerRows.Count(r => r.IsOverdue);
            StatusExpiredCertCount = scopedLearnerRows.Count(r => r.IsCertificateExpired);
        }
        else
        {
            StatusAllCount = overviewStatusScoped.Count;
            StatusInProgressCount = overviewStatusScoped.Count(r => r.InProgressCount > 0);
            StatusCompletedCount = overviewStatusScoped.Count(r => r.CompletedCount > 0);
            StatusOverdueCount = overviewStatusScoped.Count(r => r.OverdueCount > 0);
            StatusExpiredCertCount = overviewStatusScoped.Count(r => r.ExpiredCertCount > 0);
        }

        var statusFilteredRows = ApplyLearnerStatusFilter(scopedLearnerRows, NormalizedStatus);
        var sortedRows = SortLearnerRows(statusFilteredRows, NormalizedSortBy);

        TotalRecords = sortedRows.Count;
        InProgressRecords = sortedRows.Count(r => !string.Equals(r.Status, "Completed", StringComparison.OrdinalIgnoreCase));
        CompletedRecords = sortedRows.Count(r => r.IsCompletedValid);
        CertifiedRecords = sortedRows.Count(r => r.CertificateCode != null);
        ExpiredCertRecords = sortedRows.Count(r => r.IsCertificateExpired);
        TotalFilteredRecords = sortedRows.Count;
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);
        Records = sortedRows
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .ToList();

        return Page();
    }

    public async Task<IActionResult> OnGetExportCsvAsync(CancellationToken ct)
    {
        var auth = await ResolveAccessAsync(ct);
        if (auth is null || !auth.CanExport) return Forbid();

        var companyId = auth.CompanyId;
        var now = DateTimeOffset.UtcNow;
        var companyZone = await LoadCompanyTimeZoneAsync(companyId, ct);
        var today = await _companyTime.GetTodayForCompanyAsync(companyId, ct);

        var (courses, allEnrollments, activeEmployees, _) = await LoadScopedDataAsync(companyId, ct);
        var courseById = courses.ToDictionary(c => c.Id);

        var filteredEmployees = DepartmentId.HasValue && DepartmentId.Value > 0
            ? activeEmployees.Where(e => e.DepartmentId == DepartmentId.Value).ToList()
            : activeEmployees;

        var deptScopedEnrollments = DepartmentId.HasValue && DepartmentId.Value > 0
            ? allEnrollments.Where(e => e.DepartmentId == DepartmentId.Value).ToList()
            : allEnrollments;

        if (NormalizedView == "overview")
        {
            var overviewItems = BuildOverviewReportItems(
                courses,
                deptScopedEnrollments,
                companyId,
                filteredEmployees.Count,
                filteredEmployees,
                now,
                today,
                translate: false);

            IEnumerable<CompanyCourseReportItem> filteredCourses = overviewItems;
            if (CourseId.HasValue && CourseId.Value > 0)
            {
                filteredCourses = filteredCourses.Where(r => r.CourseId == CourseId.Value);
            }

            if (!string.IsNullOrWhiteSpace(Search))
            {
                var term = Search.Trim();
                filteredCourses = filteredCourses.Where(r =>
                    r.CourseTitle.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(r.Category) && r.Category.Contains(term, StringComparison.OrdinalIgnoreCase))
                    || r.AudienceSummary.Contains(term, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrEmpty(NormalizedStatus))
            {
                filteredCourses = NormalizedStatus switch
                {
                    "Completed" => filteredCourses.Where(r => r.CompletedCount > 0),
                    "In Progress" => filteredCourses.Where(r => r.InProgressCount > 0),
                    "Overdue" => filteredCourses.Where(r => r.OverdueCount > 0),
                    "ExpiredCert" => filteredCourses.Where(r => r.ExpiredCertCount > 0),
                    _ => filteredCourses
                };
            }

            var sortedOverview = SortCourseReports(filteredCourses, NormalizedSortBy);

            var sbOverview = new StringBuilder();
            sbOverview.AppendLine("Course Title,Active Version,Category,Audience Scope,Audience Summary,Eligible Staff,Total Enrolled,In Progress,Completed,Overdue,Completion Rate %");

            foreach (var r in sortedOverview)
            {
                sbOverview.AppendLine(
                    $"{EscapeCsv(r.CourseTitle)},v{r.ActiveVersionNo},{EscapeCsv(r.Category ?? "")},{EscapeCsv(r.AudienceScope)},{EscapeCsv(r.AudienceSummary)},{r.EligibleStaff},{r.EnrolledCount},{r.InProgressCount},{r.CompletedCount},{r.OverdueCount},{r.CompletionRate}%");
            }

            var bytesOverview = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sbOverview.ToString())).ToArray();
            return File(bytesOverview, "text/csv", $"Course_Enrolment_Report_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv");
        }

        // Learner Records CSV: uses exact same non-deleted course & version filters as the UI
        var scopedRows = BuildLearnerRows(
            deptScopedEnrollments,
            courseById,
            CourseId,
            Search,
            now,
            today,
            companyZone);
        var exportRows = SortLearnerRows(ApplyLearnerStatusFilter(scopedRows, NormalizedStatus), NormalizedSortBy);

        var sb = new StringBuilder();
        sb.AppendLine("Employee No,Full Name,Department,Course Title,Version,Category,Status,Overdue,Certificate Expired,Progress %,Quiz Score %,Enrolled Date,Due Date,Completion Date,Certificate Code");

        foreach (var r in exportRows)
        {
            var effectiveStatus = r.IsCertificateExpired
                ? "Expired Cert"
                : r.IsUpcoming
                    ? "Upcoming"
                    : r.IsWindowExpired
                        ? "Window Closed"
                        : r.Status;

            var enrolled = TimeZoneInfo.ConvertTime(r.EnrolledAt, companyZone).ToString("yyyy-MM-dd");
            var due = r.DueDate.HasValue ? TimeZoneInfo.ConvertTime(r.DueDate.Value, companyZone).ToString("yyyy-MM-dd") : "";
            var completed = r.CompletionDate.HasValue ? TimeZoneInfo.ConvertTime(r.CompletionDate.Value, companyZone).ToString("yyyy-MM-dd") : "";

            sb.AppendLine(
                $"{EscapeCsv(r.EmployeeNo)},{EscapeCsv(r.FullName)},{EscapeCsv(r.DepartmentName ?? "General")},{EscapeCsv(r.CourseTitle)},v{r.VersionNo},{EscapeCsv(r.Category ?? "")},{EscapeCsv(effectiveStatus)},{(r.IsOverdue ? "Yes" : "No")},{(r.IsCertificateExpired ? "Yes" : "No")},{r.ProgressPercentage},{r.QuizScore?.ToString() ?? ""},{enrolled},{due},{completed},{EscapeCsv(r.CertificateCode ?? "")}");
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv", $"Training_Records_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv");
    }

    private sealed record ResolvedAccess(
        RoleDashboardDefinition Definition,
        long CompanyId,
        bool CanManage,
        bool CanExport,
        bool CanAssignUsers,
        bool CanViewCatalogue,
        bool CanViewMyTraining,
        bool CanViewTeamTraining,
        bool CanViewAudit
    );

    private async Task<ResolvedAccess?> ResolveAccessAsync(CancellationToken ct)
    {
        var def = await navigation.GetDefinitionAsync(User, ct);
        if (def is null) return null;

        var recordsAccess = await navigation.GetModuleAccessAsync(User, "training-records", ct);
        var coursesAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        var isSystem = await navigation.IsSystemAccountAsync(User, ct);
        if (recordsAccess is null && coursesAccess is null && !isSystem)
        {
            return null;
        }

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return null;

        var canManage = (coursesAccess is not null && (coursesAccess.CanCreate || coursesAccess.CanEdit)) || isSystem;
        var canExport = (recordsAccess?.CanExport == true) || (coursesAccess?.CanExport == true) || isSystem;
        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        var catalogAccess = await navigation.GetModuleAccessAsync(User, "course-catalogue", ct);
        var myTrainingAccess = await navigation.GetModuleAccessAsync(User, "my-training", ct);
        var teamAccess = await navigation.GetModuleAccessAsync(User, "team-training", ct)
            ?? await navigation.GetModuleAccessAsync(User, "team-training-progress", ct);
        var auditAccess = await navigation.GetModuleAccessAsync(User, "learning-audit-trail", ct);

        return new ResolvedAccess(
            def,
            companyId.Value,
            canManage,
            canExport,
            assignAccess is not null || isSystem,
            catalogAccess is not null || coursesAccess is not null || isSystem,
            myTrainingAccess is not null || coursesAccess is not null || isSystem,
            teamAccess is not null || coursesAccess is not null || isSystem,
            auditAccess is not null || canManage);
    }

    private async Task<TimeZoneInfo> LoadCompanyTimeZoneAsync(long companyId, CancellationToken ct)
    {
        var tzId = await db.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId && c.DeletedAt == null)
            .Select(c => c.Timezone)
            .FirstOrDefaultAsync(ct);
        return CompanyTimeService.Resolve(tzId);
    }

    private async Task<(
        List<RecordCourseProjection> Courses,
        List<RecordEnrollmentProjection> FilteredEnrollments,
        List<(long Id, long DepartmentId)> ActiveEmployees,
        List<DepartmentOptionView> Departments)> LoadScopedDataAsync(long companyId, CancellationToken ct)
    {
        var rawCourses = await LoadRecordCourseProjectionsAsync(companyId, ct);

        var activeEmployeesRaw = await db.Employees
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive)
            .Select(e => new { e.Id, e.DepartmentId })
            .ToListAsync(ct);

        var departments = await db.Departments
            .AsNoTracking()
            .Where(d => d.CompanyId == companyId && d.DeletedAt == null)
            .OrderBy(d => d.DepartmentName)
            .Select(d => new DepartmentOptionView(d.Id, d.DepartmentName))
            .ToListAsync(ct);

        var rawCourseIds = rawCourses.Select(c => c.Id).ToList();
        var rawEnrollments = rawCourseIds.Count == 0
            ? new List<RecordEnrollmentProjection>()
            : await LoadEnrollmentProjectionsAsync(
                db.CourseEnrollments
                    .AsNoTracking()
                    .Where(e => rawCourseIds.Contains(e.CourseId)
                        && e.CompanyId == companyId
                        && e.DeletedAt == null
                        && !e.RemovedByHr),
                ct);

        var enrolledCourseIds = rawEnrollments.Select(e => e.CourseId).ToHashSet();

        // Keep all company-owned courses + shared courses that either target this company (and are published) or have historical enrollments here
        var visibleCourses = rawCourses
            .Where(c =>
            {
                if (c.CompanyId == companyId) return true;
                if (enrolledCourseIds.Contains(c.Id)) return true;

                var isPublishedOrHasLiveVersion = string.Equals(c.Status, "Published", StringComparison.OrdinalIgnoreCase)
                    || c.Versions.Any(v => string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase));
                if (!isPublishedOrHasLiveVersion) return false;

                return string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase)
                    || c.AudienceCompanies.Any(ac => ac.CompanyId == companyId);
            })
            .ToList();

        var courseById = visibleCourses.ToDictionary(c => c.Id);
        var scopedRawEnrollments = rawEnrollments.Where(e => courseById.ContainsKey(e.CourseId)).ToList();
        var filteredEnrollments = FilterEnrollmentsForCourses(scopedRawEnrollments, courseById, NormalizedVersionFilter);

        return (
            visibleCourses,
            filteredEnrollments,
            activeEmployeesRaw.Select(e => (e.Id, e.DepartmentId)).ToList(),
            departments);
    }

    private static List<TrainingRecordRowView> BuildLearnerRows(
        List<RecordEnrollmentProjection> enrollments,
        Dictionary<long, RecordCourseProjection> courseById,
        long? courseId,
        string? search,
        DateTimeOffset now,
        DateOnly today,
        TimeZoneInfo companyZone)
    {
        IEnumerable<RecordEnrollmentProjection> filteredEnr = enrollments;

        if (courseId.HasValue && courseId.Value > 0)
        {
            filteredEnr = filteredEnr.Where(e => e.CourseId == courseId.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            filteredEnr = filteredEnr.Where(e =>
                (e.FullName != null && e.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (e.EmployeeNo != null && e.EmployeeNo.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (e.DepartmentName != null && e.DepartmentName.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (courseById.TryGetValue(e.CourseId, out var crs) && (
                    crs.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    crs.ResolveVersionTitle(e.CourseVersionId).Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(crs.ResolveVersionCategory(e.CourseVersionId))
                        && crs.ResolveVersionCategory(e.CourseVersionId)!.Contains(term, StringComparison.OrdinalIgnoreCase))
                ))
            );
        }

        return filteredEnr
            .Select(e =>
            {
                var activeCert = e.ActiveCerts.FirstOrDefault();
                courseById.TryGetValue(e.CourseId, out var crs);
                var enrVer = crs?.FindVersion(e.CourseVersionId);
                var availState = enrVer != null
                    ? CourseVersionService.ResolveAvailabilityState(enrVer.ToDescriptor(), today)
                    : CourseAvailabilityState.Active;

                var isCompletedRaw = string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase);
                var isCertExpired = isCompletedRaw && activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value < now;
                var isUpcoming = !isCompletedRaw && availState == CourseAvailabilityState.Scheduled;
                var isWindowExpired = !isCompletedRaw && availState == CourseAvailabilityState.Expired;
                var isOverdue = !isCompletedRaw && !isUpcoming && !isWindowExpired && e.DueDate.HasValue && e.DueDate.Value < now;

                var passingScore = crs?.ResolvePassingScore(e.CourseVersionId) ?? 80;
                var quizPassed = e.QuizScore.HasValue ? (isCompletedRaw || e.QuizScore.Value >= passingScore) : (bool?)null;

                var enrolledDisplay = TimeZoneInfo.ConvertTime(e.EnrolledAt, companyZone).ToString("dd MMM yyyy");
                var dueDisplay = e.DueDate.HasValue
                    ? TimeZoneInfo.ConvertTime(e.DueDate.Value, companyZone).ToString("dd MMM yyyy")
                    : null;
                var completedDisplay = e.CompletionDate.HasValue
                    ? TimeZoneInfo.ConvertTime(e.CompletionDate.Value, companyZone).ToString("dd MMM yyyy")
                    : null;
                var certExpiryDisplay = activeCert?.ExpiryDate.HasValue == true
                    ? TimeZoneInfo.ConvertTime(activeCert.ExpiryDate.Value, companyZone).ToString("dd MMM yyyy")
                    : null;

                return new TrainingRecordRowView(
                    e.Id,
                    e.EmployeeId,
                    e.EmployeeNo ?? $"EMP-{e.EmployeeId}",
                    e.FullName ?? Loc.T("Unknown Employee"),
                    e.DepartmentName,
                    e.CourseId,
                    crs?.ResolveVersionTitle(e.CourseVersionId) ?? Loc.T("Course"),
                    crs?.ResolveVersionCategory(e.CourseVersionId),
                    e.Status,
                    e.ProgressPercentage,
                    e.QuizScore,
                    quizPassed,
                    isOverdue,
                    e.EnrolledAt,
                    e.DueDate,
                    e.CompletionDate,
                    activeCert?.Id,
                    activeCert?.CertificateCode,
                    enrVer?.VersionNo ?? 1,
                    isCertExpired,
                    isUpcoming,
                    isWindowExpired,
                    enrolledDisplay,
                    dueDisplay,
                    completedDisplay,
                    certExpiryDisplay,
                    enrVer?.AvailableFrom,
                    enrVer?.AvailableUntil
                );
            })
            .ToList();
    }

    private static List<TrainingRecordRowView> ApplyLearnerStatusFilter(
        List<TrainingRecordRowView> rows,
        string normalizedStatus) =>
        normalizedStatus switch
        {
            "Completed" => rows.Where(r => r.IsCompletedValid).ToList(),
            "In Progress" => rows.Where(r => r.IsActiveInProgress).ToList(),
            "Overdue" => rows.Where(r => r.IsOverdue).ToList(),
            "ExpiredCert" => rows.Where(r => r.IsCertificateExpired).ToList(),
            "Upcoming" => rows.Where(r => r.IsUpcoming).ToList(),
            "WindowClosed" => rows.Where(r => r.IsWindowExpired).ToList(),
            _ => rows
        };

    private static List<CompanyCourseReportItem> SortCourseReports(
        IEnumerable<CompanyCourseReportItem> items,
        string sortBy) =>
        sortBy switch
        {
            "completion_asc" => items
                .OrderBy(r => r.EnrolledCount == 0 ? 1 : 0)
                .ThenBy(r => r.CompletionRate)
                .ThenByDescending(r => r.OverdueCount + r.ExpiredCertCount)
                .ThenBy(r => r.CourseTitle, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "completion_desc" => items
                .OrderByDescending(r => r.EnrolledCount > 0)
                .ThenByDescending(r => r.CompletionRate)
                .ThenBy(r => r.CourseTitle, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "overdue" => items
                .OrderByDescending(r => r.OverdueCount + r.ExpiredCertCount)
                .ThenByDescending(r => r.OverdueCount)
                .ThenBy(r => r.CourseTitle, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "enrolled" => items
                .OrderByDescending(r => r.EnrolledCount)
                .ThenBy(r => r.CourseTitle, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            _ => items
                .OrderBy(r => r.CourseTitle, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };

    private static List<TrainingRecordRowView> SortLearnerRows(
        IEnumerable<TrainingRecordRowView> rows,
        string sortBy) =>
        sortBy switch
        {
            "overdue" => rows
                .OrderByDescending(r => r.IsOverdue)
                .ThenByDescending(r => r.IsCertificateExpired)
                .ThenBy(r => r.DueDate ?? DateTimeOffset.MaxValue)
                .ThenByDescending(r => r.EnrolledAt)
                .ToList(),
            "name" => rows
                .OrderBy(r => r.FullName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.CourseTitle, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "progress_asc" => rows
                .OrderBy(r => r.ProgressPercentage)
                .ThenByDescending(r => r.IsOverdue)
                .ThenBy(r => r.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "progress_desc" => rows
                .OrderByDescending(r => r.ProgressPercentage)
                .ThenBy(r => r.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            _ => rows
                .OrderByDescending(r => r.EnrolledAt)
                .ToList()
        };

    private sealed record RecordVersionProjection(
        long Id,
        int VersionNo,
        string Status,
        DateOnly? AvailableFrom,
        DateOnly? AvailableUntil,
        int? QuizPassingScore,
        string? Title = null,
        string? Category = null
    )
    {
        public CourseVersionDescriptor ToDescriptor() => new(Id, VersionNo, Status, AvailableFrom, AvailableUntil);
    }

    private sealed record RecordTargetDepartmentProjection(long DepartmentId, string DepartmentCode);
    private sealed record RecordAudienceCompanyProjection(long CompanyId, bool AllDepartments);
    private sealed record RecordAudienceDepartmentProjection(long CompanyId, long DepartmentId);
    private sealed record RecordCertProjection(long Id, string CertificateCode, DateTimeOffset? ExpiryDate);

    private sealed class RecordCourseProjection
    {
        public long Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public string? Category { get; init; }
        public string Status { get; init; } = "Published";
        public long? CompanyId { get; init; }
        public string? AudienceScope { get; init; }
        public string? TargetAudienceType { get; init; }
        public List<RecordVersionProjection> Versions { get; init; } = new();
        public int? LegacyPassingScore { get; init; }
        public List<RecordTargetDepartmentProjection> TargetDepartments { get; init; } = new();
        public List<long> TargetEmployeeIds { get; init; } = new();
        public List<RecordAudienceCompanyProjection> AudienceCompanies { get; init; } = new();
        public List<RecordAudienceDepartmentProjection> AudienceDepartments { get; init; } = new();

        private List<CourseVersionDescriptor>? _descriptors;
        public List<CourseVersionDescriptor> VersionDescriptors =>
            _descriptors ??= Versions.Select(v => v.ToDescriptor()).ToList();

        public RecordVersionProjection? FindVersion(long? versionId) =>
            versionId.HasValue
                ? Versions.FirstOrDefault(v => v.Id == versionId.Value)
                : Versions.FirstOrDefault(v => v.VersionNo == 1);

        public string ResolveVersionTitle(long? versionId)
        {
            var ver = FindVersion(versionId);
            return ver != null && !string.IsNullOrWhiteSpace(ver.Title) ? ver.Title : Title;
        }

        public string? ResolveVersionCategory(long? versionId)
        {
            var ver = FindVersion(versionId);
            return ver != null && !string.IsNullOrWhiteSpace(ver.Title) ? ver.Category : Category;
        }

        public int ResolvePassingScore(long? versionId)
        {
            var enrVer = FindVersion(versionId);
            if (enrVer?.QuizPassingScore is { } direct) return direct;
            var fallback = Versions.FirstOrDefault(v => string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase) && v.QuizPassingScore.HasValue)
                ?? Versions.FirstOrDefault(v => v.QuizPassingScore.HasValue);
            return fallback?.QuizPassingScore ?? LegacyPassingScore ?? 80;
        }
    }

    private sealed class RecordEnrollmentProjection
    {
        public long Id { get; init; }
        public long EmployeeId { get; init; }
        public long? DepartmentId { get; init; }
        public string? EmployeeNo { get; init; }
        public string? FullName { get; init; }
        public string? DepartmentName { get; init; }
        public long CourseId { get; init; }
        public long? CourseVersionId { get; init; }
        public string Status { get; init; } = string.Empty;
        public int ProgressPercentage { get; init; }
        public int? QuizScore { get; init; }
        public DateTimeOffset EnrolledAt { get; init; }
        public DateTimeOffset? DueDate { get; init; }
        public DateTimeOffset? CompletionDate { get; init; }
        public List<RecordCertProjection> ActiveCerts { get; init; } = new();
    }

    private Task<List<RecordCourseProjection>> LoadRecordCourseProjectionsAsync(long companyId, CancellationToken ct) =>
        db.Courses
            .AsNoTracking()
            .AsSplitQuery()
            .Where(c => c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId))
            .OrderBy(c => c.Title)
            .Select(c => new RecordCourseProjection
            {
                Id = c.Id,
                Title = c.Title,
                Category = c.Category,
                Status = c.Status,
                CompanyId = c.CompanyId,
                AudienceScope = c.AudienceScope,
                TargetAudienceType = c.TargetAudienceType,
                Versions = c.Versions
                    .Where(v => v.DeletedAt == null)
                    .OrderByDescending(v => v.VersionNo)
                    .Select(v => new RecordVersionProjection(
                        v.Id,
                        v.VersionNo,
                        v.Status,
                        v.AvailableFrom,
                        v.AvailableUntil,
                        v.Quiz != null && v.Quiz.DeletedAt == null ? (int?)v.Quiz.PassingScore : null,
                        v.Title,
                        v.Category
                    ))
                    .ToList(),
                LegacyPassingScore = c.Quizzes
                    .Where(q => q.DeletedAt == null)
                    .OrderBy(q => q.Id)
                    .Select(q => (int?)q.PassingScore)
                    .FirstOrDefault(),
                TargetDepartments = c.TargetDepartments
                    .Where(td => td.DeletedAt == null && td.Department != null)
                    .Select(td => new RecordTargetDepartmentProjection(td.DepartmentId, td.Department!.DepartmentCode))
                    .ToList(),
                TargetEmployeeIds = c.TargetEmployees
                    .Where(te => te.DeletedAt == null)
                    .Select(te => te.EmployeeId)
                    .ToList(),
                AudienceCompanies = c.AudienceCompanies
                    .Where(ac => ac.DeletedAt == null)
                    .Select(ac => new RecordAudienceCompanyProjection(ac.CompanyId, ac.AllDepartments))
                    .ToList(),
                AudienceDepartments = c.AudienceDepartments
                    .Where(ad => ad.DeletedAt == null)
                    .Select(ad => new RecordAudienceDepartmentProjection(ad.CompanyId, ad.DepartmentId))
                    .ToList()
            })
            .ToListAsync(ct);

    private static Task<List<RecordEnrollmentProjection>> LoadEnrollmentProjectionsAsync(
        IQueryable<CourseEnrollment> query,
        CancellationToken ct) =>
        query
            .AsSplitQuery()
            .Select(e => new RecordEnrollmentProjection
            {
                Id = e.Id,
                EmployeeId = e.EmployeeId,
                DepartmentId = e.Employee != null ? (long?)e.Employee.DepartmentId : null,
                EmployeeNo = e.Employee != null ? e.Employee.EmployeeNo : null,
                FullName = e.Employee != null ? e.Employee.FullName : null,
                DepartmentName = e.Employee != null && e.Employee.Department != null ? e.Employee.Department.DepartmentName : null,
                CourseId = e.CourseId,
                CourseVersionId = e.CourseVersionId,
                Status = e.Status,
                ProgressPercentage = e.ProgressPercentage,
                QuizScore = e.QuizScore,
                EnrolledAt = e.EnrolledAt,
                DueDate = e.DueDate,
                CompletionDate = e.CompletionDate,
                ActiveCerts = e.Certificates
                    .Where(c => c.DeletedAt == null && c.SupersededAt == null)
                    .Select(c => new RecordCertProjection(c.Id, c.CertificateCode, c.ExpiryDate))
                    .ToList()
            })
            .ToListAsync(ct);

    private static List<RecordEnrollmentProjection> FilterEnrollmentsForCourses(
        List<RecordEnrollmentProjection> rawEnrollments,
        Dictionary<long, RecordCourseProjection> courseById,
        string versionFilter) =>
        rawEnrollments
            .Where(e =>
            {
                if (!courseById.TryGetValue(e.CourseId, out var crs)) return false;
                var descriptors = crs.VersionDescriptors;
                var verDesc = crs.FindVersion(e.CourseVersionId)?.ToDescriptor();
                return !CourseVersionService.IsSupersededIncompleteEnrollment(e.Status, e.CourseVersionId, verDesc, descriptors)
                    && CourseVersionService.MatchesVersionFilter(e.CourseVersionId, versionFilter, descriptors);
            })
            .ToList();

    private static List<CompanyCourseReportItem> BuildOverviewReportItems(
        List<RecordCourseProjection> courses,
        List<RecordEnrollmentProjection> allEnrollments,
        long companyId,
        int activeEmployeesCount,
        List<(long Id, long DepartmentId)> activeEmployees,
        DateTimeOffset now,
        DateOnly today,
        bool translate)
    {
        var enrollmentsByCourse = allEnrollments
            .GroupBy(e => e.CourseId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var reportList = new List<CompanyCourseReportItem>(courses.Count);
        foreach (var c in courses)
        {
            var courseEnr = enrollmentsByCourse.TryGetValue(c.Id, out var list) ? list : [];
            int eligibleCount;
            var isShared = c.CompanyId == null;

            if (isShared)
            {
                var isAll = string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase);
                var audComp = c.AudienceCompanies.FirstOrDefault(ac => ac.CompanyId == companyId);
                if (isAll || (audComp != null && audComp.AllDepartments))
                {
                    eligibleCount = activeEmployeesCount;
                }
                else if (audComp != null)
                {
                    var compDeptIds = c.AudienceDepartments
                        .Where(ad => ad.CompanyId == companyId)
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
                    eligibleCount = activeEmployeesCount;
                }
                else if (audType == "DEPARTMENT")
                {
                    var deptIds = c.TargetDepartments.Select(td => td.DepartmentId).ToHashSet();
                    eligibleCount = activeEmployees.Count(e => deptIds.Contains(e.DepartmentId));
                }
                else if (audType == "ASSIGNED_ONLY")
                {
                    eligibleCount = courseEnr.Select(e => e.EmployeeId).Distinct().Count();
                }
                else // INDIVIDUAL
                {
                    var empIds = c.TargetEmployeeIds.ToHashSet();
                    eligibleCount = activeEmployees.Count(e => empIds.Contains(e.Id));
                }
            }

            var enrolledCount = courseEnr.Count;
            var completedCount = 0;
            var expiredCertCount = 0;
            var inProgressCount = 0;
            var overdueCount = 0;

            foreach (var enr in courseEnr)
            {
                var isCompletedRaw = string.Equals(enr.Status, "Completed", StringComparison.OrdinalIgnoreCase);
                var activeCert = enr.ActiveCerts.FirstOrDefault();
                var isCertExpired = isCompletedRaw && activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value < now;

                if (isCompletedRaw)
                {
                    if (isCertExpired)
                    {
                        expiredCertCount++;
                    }
                    else
                    {
                        completedCount++;
                    }
                }
                else
                {
                    var enrVer = c.FindVersion(enr.CourseVersionId);
                    var availState = enrVer != null
                        ? CourseVersionService.ResolveAvailabilityState(enrVer.ToDescriptor(), today)
                        : CourseAvailabilityState.Active;
                    if (availState != CourseAvailabilityState.Scheduled && availState != CourseAvailabilityState.Expired)
                    {
                        inProgressCount++;
                        if (enr.DueDate.HasValue && enr.DueDate.Value < now)
                        {
                            overdueCount++;
                        }
                    }
                }
            }

            var completionRate = enrolledCount > 0 ? (int)Math.Round((double)completedCount / enrolledCount * 100) : 0;

            var audSummary = isShared
                ? (string.Equals(c.AudienceScope, "ALL", StringComparison.OrdinalIgnoreCase)
                    ? (translate ? Loc.T("All Employees (Shared)") : "All Employees (Shared)")
                    : (translate ? Loc.T("Selected Departments (Shared)") : "Selected Departments (Shared)"))
                : (c.TargetAudienceType switch
                {
                    "DEPARTMENT" => FormatDeptSummary(c.TargetDepartments, translate: translate),
                    "INDIVIDUAL" => translate ? Loc.T("{0} Staff", c.TargetEmployeeIds.Count) : $"{c.TargetEmployeeIds.Count} Staff",
                    "ASSIGNED_ONLY" => translate ? Loc.T("Assigned Only") : "Assigned Only",
                    _ => translate ? Loc.T("All Employees") : "All Employees"
                });

            var activeVer = c.Versions.FirstOrDefault(v => string.Equals(v.Status, "Published", StringComparison.OrdinalIgnoreCase))
                ?? c.Versions.FirstOrDefault();
            var activeVerNo = activeVer?.VersionNo ?? 1;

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
                completionRate,
                activeVerNo,
                c.Category,
                isShared,
                c.Status,
                expiredCertCount
            ));
        }

        return reportList;
    }

    private static string FormatDeptSummary(List<RecordTargetDepartmentProjection> targets, bool translate = false)
    {
        if (targets.Count == 0) return translate ? Loc.T("No Depts") : "No Depts";
        if (targets.Count <= 2)
            return string.Join(", ", targets.Select(d => d.DepartmentCode));
        return translate ? Loc.T("{0} Depts", targets.Count) : $"{targets.Count} Depts";
    }

    private static string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var sanitized = value;
        if (sanitized[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            sanitized = "'" + sanitized;
        }
        if (sanitized.Contains(',') || sanitized.Contains('"') || sanitized.Contains('\n') || sanitized.Contains('\r'))
        {
            return $"\"{sanitized.Replace("\"", "\"\"")}\"";
        }
        return sanitized;
    }
}
