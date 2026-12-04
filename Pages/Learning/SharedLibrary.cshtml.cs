using System.Security.Claims;
using System.Text;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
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
    public bool CanExport { get; private set; }

    public string CurrentTab { get; private set; } = "courses";
    public string? SearchQuery { get; private set; }
    public string? StatusFilter { get; private set; }
    public long? SelectedCourseId { get; private set; }
    public long? SelectedCompanyId { get; private set; }

    [BindProperty(SupportsGet = true)]
    public string? VersionFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ReportView { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SortBy { get; set; }

    public string NormalizedVersionFilter => (VersionFilter ?? "all").Trim().ToLowerInvariant() switch
    {
        "current" => "current",
        "previous" => "previous",
        _ => "all"
    };

    public string NormalizedReportView => string.Equals(ReportView?.Trim(), "learners", StringComparison.OrdinalIgnoreCase)
        ? "learners"
        : "summary";

    public string NormalizedReportStatus => (StatusFilter ?? "").Trim().ToLowerInvariant() switch
    {
        "completed" => "Completed",
        "in progress" or "inprogress" => "In Progress",
        "overdue" => "Overdue",
        "expiredcert" or "expired" or "expired cert" => "ExpiredCert",
        _ => string.Empty
    };

    public string NormalizedReportSortBy => (SortBy ?? "").Trim().ToLowerInvariant() switch
    {
        "completion_asc" => "completion_asc",
        "completion_desc" => "completion_desc",
        "overdue" => "overdue",
        "enrolled" => "enrolled",
        "company" => "company",
        "name" => "name",
        "progress_asc" => "progress_asc",
        "progress_desc" => "progress_desc",
        "title" => "title",
        "recent" => "recent",
        _ => NormalizedReportView == "learners" ? "recent" : "title"
    };

    public bool HasActiveReportFilters =>
        !string.IsNullOrWhiteSpace(SearchQuery)
        || (SelectedCourseId.HasValue && SelectedCourseId.Value > 0)
        || (SelectedCompanyId.HasValue && SelectedCompanyId.Value > 0)
        || !string.IsNullOrEmpty(NormalizedReportStatus)
        || NormalizedVersionFilter != "all";

    public string? SelectedCourseTitle => SelectedCourseId.HasValue
        ? Courses.FirstOrDefault(c => c.Id == SelectedCourseId.Value)?.Title
        : null;

    public string? SelectedCompanyName => SelectedCompanyId.HasValue
        ? AvailableCompanies.FirstOrDefault(c => c.Id == SelectedCompanyId.Value)?.CompanyName
        : null;

    public List<SharedCourseListItem> Courses { get; private set; } = new();
    public List<SharedCourseRowView> CourseRows { get; private set; } = new();

    public sealed record SharedCourseRowView(
        SharedCourseListItem Course,
        bool IsDraftRevisionRow,
        long VersionId,
        int VersionNo,
        string RowStatus,
        int ModulesCount,
        bool HasQuiz,
        int? QuizQuestionsToDraw,
        int QuizBankCount,
        DateOnly? AvailableFrom,
        DateOnly? AvailableUntil,
        CourseAvailabilityState AvailabilityState,
        int? DurationMinutes,
        bool HasPlannedAudience = false,
        string? EffectiveEnrolmentMode = null,
        string? EffectiveAudienceScope = null,
        int EffectiveAudienceCompaniesCount = 0
    );

    public const int LearnerPageSize = 25;
    public const int SummaryPageSize = 15;
    public const int AuditPageSize = 25;

    public List<SharedCourseAggregateReportItem> Report { get; private set; } = new();
    public List<SharedCourseAggregateReportItem> PagedReport { get; private set; } = new();
    public List<SharedCourseLearnerReportItem> LearnerReport { get; private set; } = new();
    public List<Company> AvailableCompanies { get; private set; } = new();
    public List<AuditLog> AuditLogs { get; private set; } = new();
    public List<PlatformAuditEntryView> AuditEntries { get; private set; } = new();

    public sealed record PlatformAuditEntryView(
        long Id,
        string TimestampDisplay,
        string ActorName,
        string ActionLabel,
        string ActionTone,
        long? CourseId,
        string Summary,
        List<string> DetailChips
    );

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty(SupportsGet = true)]
    public int SummaryPageNumber { get; set; } = 1;

    [BindProperty(SupportsGet = true)]
    public int AuditPageNumber { get; set; } = 1;

    [BindProperty(SupportsGet = true)]
    public string? AuditActionFilter { get; set; }

    public string NormalizedAuditAction => (AuditActionFilter ?? "").Trim().ToLowerInvariant() switch
    {
        "created" => "created",
        "updated" => "updated",
        "published" => "published",
        "submitted" => "submitted",
        "audience" => "audience",
        "archived" => "archived",
        "discarded" => "discarded",
        _ => string.Empty
    };

    public bool HasActiveAuditFilters =>
        !string.IsNullOrWhiteSpace(SearchQuery)
        || (SelectedCourseId.HasValue && SelectedCourseId.Value > 0)
        || !string.IsNullOrEmpty(NormalizedAuditAction);

    public int TotalAuditRecords { get; private set; }
    public int AuditTotalPages => Math.Max(1, (int)Math.Ceiling(TotalAuditRecords / (double)(Filter.PageSize is 10 or 25 or 50 or 100 ? Filter.PageSize : AuditPageSize)));
    public string AuditTimeZoneDisplay { get; private set; } = "UTC";

    [BindProperty(Name = nameof(Filter), SupportsGet = true)]
    public AuditTrailFilter Filter { get; set; } = new();

    public string? AuditFilterError { get; private set; }
    public LearningAuditTrailView? PlatformAuditView { get; private set; }

    private static readonly AuditTrailModule PlatformAuditModule = new(
        "shared-course-library",
        "SHARED_COURSE_LIBRARY",
        "LEARNING",
        "Shared Course Library",
        ["SharedCourse"],
        "Track authoring, versioning, publishing, audience rules, and lifecycle changes across all shared courses."
    );

    public int TotalLearnerRecords { get; private set; }
    public int LearnerTotalPages => Math.Max(1, (int)Math.Ceiling(TotalLearnerRecords / (double)LearnerPageSize));
    public int TotalSummaryRows { get; private set; }
    public int SummaryTotalPages => Math.Max(1, (int)Math.Ceiling(TotalSummaryRows / (double)SummaryPageSize));

    // Status pill counts for Aggregate Report
    public int ReportStatusAllCount { get; private set; }
    public int ReportStatusInProgressCount { get; private set; }
    public int ReportStatusCompletedCount { get; private set; }
    public int ReportStatusOverdueCount { get; private set; }
    public int ReportStatusExpiredCertCount { get; private set; }
    public int ReportCertifiedCount { get; private set; }

    public int TotalCourses { get; private set; }
    public int PublishedCourses { get; private set; }
    public int DraftCourses { get; private set; }
    public int TotalEnrolments { get; private set; }
    public int ArchivedCoursesCount { get; private set; }
    public bool ViewingArchived => string.Equals(StatusFilter, "Archived", StringComparison.OrdinalIgnoreCase);

    public int UniqueEligibleStaffCount { get; private set; }
    public bool IsReportCourseScoped => SelectedCourseId.HasValue && SelectedCourseId.Value > 0;
    public int ReportEligibleKpi => IsReportCourseScoped
        ? Report.Sum(r => r.EligibleCount)
        : UniqueEligibleStaffCount;
    public int ReportTotalEnrolled => Report.Sum(r => r.EnrolledCount);
    public int ReportInProgress => Report.Sum(r => r.InProgressCount);
    public int ReportCompleted => Report.Sum(r => r.CompletedCount);
    public int ReportOverdue => Report.Sum(r => r.OverdueCount);
    public int ReportExpiredCerts => Report.Sum(r => r.ExpiredCertCount);
    public int ReportNeedsAttention => ReportOverdue + ReportExpiredCerts;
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
        CanExport = access.CanExport;

        CurrentTab = string.IsNullOrWhiteSpace(tab) ? "courses" : tab.ToLowerInvariant();
        SearchQuery = q;
        StatusFilter = status;
        SelectedCourseId = courseId;
        SelectedCompanyId = companyId;

        if (CurrentTab == "report")
        {
            // Load pre-status summary & learner lists so status pill counts are always accurate
            var preStatusReport = await sharedLibrary.GetAggregateReportAsync(
                courseId, NormalizedVersionFilter, ct, companyId, status: null, search: q);

            var filteredReport = string.IsNullOrEmpty(NormalizedReportStatus)
                ? preStatusReport
                : await sharedLibrary.GetAggregateReportAsync(
                    courseId, NormalizedVersionFilter, ct, companyId, status: NormalizedReportStatus, search: q);

            Report = SortSummaryRows(filteredReport, NormalizedReportSortBy);
            TotalSummaryRows = Report.Count;
            SummaryPageNumber = Math.Clamp(SummaryPageNumber, 1, SummaryTotalPages);
            PagedReport = Report
                .Skip((SummaryPageNumber - 1) * SummaryPageSize)
                .Take(SummaryPageSize)
                .ToList();

            var preStatusLearners = await sharedLibrary.GetLearnerReportAsync(
                courseId, companyId, status: null, q, NormalizedVersionFilter, ct);

            var filteredLearners = string.IsNullOrEmpty(NormalizedReportStatus)
                ? preStatusLearners
                : await sharedLibrary.GetLearnerReportAsync(
                    courseId, companyId, status: NormalizedReportStatus, q, NormalizedVersionFilter, ct);

            var sortedLearners = SortLearnerRows(filteredLearners, NormalizedReportSortBy);
            TotalLearnerRecords = sortedLearners.Count;
            ReportCertifiedCount = sortedLearners.Count(l => !string.IsNullOrEmpty(l.CertificateCode));
            PageNumber = Math.Clamp(PageNumber, 1, LearnerTotalPages);
            LearnerReport = sortedLearners
                .Skip((PageNumber - 1) * LearnerPageSize)
                .Take(LearnerPageSize)
                .ToList();

            if (NormalizedReportView == "learners")
            {
                ReportStatusAllCount = preStatusLearners.Count;
                ReportStatusInProgressCount = preStatusLearners.Count(l => l.IsActiveInProgress);
                ReportStatusCompletedCount = preStatusLearners.Count(l => l.IsCompletedValid);
                ReportStatusOverdueCount = preStatusLearners.Count(l => l.IsOverdue);
                ReportStatusExpiredCertCount = preStatusLearners.Count(l => l.IsCertificateExpired);
            }
            else
            {
                ReportStatusAllCount = preStatusReport.Count;
                ReportStatusInProgressCount = preStatusReport.Count(r => r.InProgressCount > 0);
                ReportStatusCompletedCount = preStatusReport.Count(r => r.CompletedCount > 0);
                ReportStatusOverdueCount = preStatusReport.Count(r => r.OverdueCount > 0);
                ReportStatusExpiredCertCount = preStatusReport.Count(r => r.ExpiredCertCount > 0);
            }

            // Compute unique active staff across the companies in scope (avoids summing 3 courses x 21 staff = 63)
            var activeCompanyIdsInReport = Report.Select(r => r.CompanyId).Distinct().ToList();
            if (activeCompanyIdsInReport.Count > 0)
            {
                UniqueEligibleStaffCount = await db.Employees
                    .AsNoTracking()
                    .CountAsync(e => e.DeletedAt == null && e.IsActive && activeCompanyIdsInReport.Contains(e.CompanyId), ct);
            }
            else if (companyId.HasValue && companyId.Value > 0)
            {
                UniqueEligibleStaffCount = await db.Employees
                    .AsNoTracking()
                    .CountAsync(e => e.DeletedAt == null && e.IsActive && e.CompanyId == companyId.Value, ct);
            }
            else
            {
                UniqueEligibleStaffCount = 0;
            }

            var allCourses = await sharedLibrary.ListCoursesAsync(null, null, ct);
            SetKpiSummary(allCourses);
            Courses = allCourses;
            AvailableCompanies = await db.Companies
                .AsNoTracking()
                .Where(c => c.DeletedAt == null && c.IsActive)
                .OrderBy(c => c.CompanyName)
                .ToListAsync(ct);
        }
        else if (CurrentTab == "audit")
        {
            Response.Headers.CacheControl = "no-store, private";
            Response.Headers.Pragma = "no-cache";

            var allCourses = await sharedLibrary.ListCoursesAsync(null, null, ct);
            SetKpiSummary(allCourses);
            Courses = allCourses;

            await LoadPlatformAuditTrailViewAsync(courseId, q, NormalizedAuditAction, ct);
        }
        else
        {
            ArchivedCoursesCount = await sharedLibrary.GetArchivedCoursesCountAsync(ct);
            var allCourses = await sharedLibrary.ListCoursesAsync(null, null, ct);
            SetKpiSummary(allCourses);
            Courses = ViewingArchived
                ? await sharedLibrary.ListCoursesAsync(q, "Archived", ct)
                : FilterCourseItems(allCourses, q, status);

            if (ViewingArchived)
            {
                CourseRows = Courses.Select(BuildPrimaryRowView).ToList();
            }
            else
            {
                var expanded = new List<SharedCourseRowView>(allCourses.Count);
                foreach (var item in allCourses)
                {
                    expanded.Add(BuildPrimaryRowView(item));
                    if (item.PublishedVersionId.HasValue && item.DraftRevision is { } d)
                    {
                        var draftItem = d.HasMetadataSnapshot
                            ? item with { Title = d.Title ?? item.Title, Category = d.Category }
                            : item;
                        expanded.Add(new SharedCourseRowView(
                            draftItem,
                            IsDraftRevisionRow: true,
                            d.VersionId,
                            d.VersionNo,
                            d.Status,
                            d.ModulesCount,
                            d.HasQuiz,
                            d.QuizQuestionsToDraw,
                            d.QuizBankCount,
                            d.AvailableFrom,
                            d.AvailableUntil,
                            d.AvailabilityState,
                            d.DurationMinutes,
                            HasPlannedAudience: d.HasPlannedAudience,
                            EffectiveEnrolmentMode: d.HasPlannedAudience ? d.PlannedEnrolmentMode : item.EnrolmentMode,
                            EffectiveAudienceScope: d.HasPlannedAudience ? d.PlannedAudienceScope : item.AudienceScope,
                            EffectiveAudienceCompaniesCount: d.HasPlannedAudience ? d.PlannedAudienceCompaniesCount : item.AudienceCompaniesCount
                        ));
                    }
                }

                IEnumerable<SharedCourseRowView> filteredRows = expanded;
                if (!string.IsNullOrWhiteSpace(q))
                {
                    var term = q.Trim();
                    filteredRows = filteredRows.Where(r =>
                        r.Course.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrWhiteSpace(r.Course.Category) && r.Course.Category.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                        r.Course.EnrolmentMode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                        r.Course.AudienceScope.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                        $"v{r.VersionNo}".Contains(term, StringComparison.OrdinalIgnoreCase));
                }

                if (!string.IsNullOrWhiteSpace(status))
                {
                    var st = status.Trim().ToUpperInvariant();
                    filteredRows = st switch
                    {
                        "PUBLISHED" => filteredRows.Where(r => string.Equals(r.RowStatus, "Published", StringComparison.OrdinalIgnoreCase)),
                        "DRAFT" => filteredRows.Where(r => string.Equals(r.RowStatus, "Draft", StringComparison.OrdinalIgnoreCase)),
                        "PENDINGAPPROVAL" => filteredRows.Where(r => string.Equals(r.RowStatus, "PendingApproval", StringComparison.OrdinalIgnoreCase)),
                        "SCHEDULED" => filteredRows.Where(r => r.AvailabilityState == CourseAvailabilityState.Scheduled),
                        "EXPIRED" => filteredRows.Where(r => r.AvailabilityState == CourseAvailabilityState.Expired),
                        _ => filteredRows.Where(r => string.Equals(r.RowStatus, status.Trim(), StringComparison.OrdinalIgnoreCase))
                    };
                }

                CourseRows = filteredRows.ToList();
            }
        }

        return Page();
    }

    public async Task<IActionResult> OnGetExportReportCsvAsync(
        string? reportView,
        string? q,
        string? status,
        long? courseId,
        long? companyId,
        string? versionFilter,
        string? sortBy,
        CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();
        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null || !access.CanExport) return Forbid();

        ReportView = reportView;
        VersionFilter = versionFilter;
        StatusFilter = status;
        SortBy = sortBy;

        if (NormalizedReportView == "learners")
        {
            var learners = await sharedLibrary.GetLearnerReportAsync(
                courseId, companyId, NormalizedReportStatus, q, NormalizedVersionFilter, ct);
            var sorted = SortLearnerRows(learners, NormalizedReportSortBy);

            var sb = new StringBuilder();
            sb.AppendLine("Employee No,Full Name,Company,Company Code,Department,Course Title,Version,Category,Status,Overdue,Certificate Expired,Progress %,Quiz Score %,Quiz Result,Enrolled Date,Due Date,Completion Date,Certificate Code");

            foreach (var l in sorted)
            {
                var effectiveStatus = l.IsCertificateExpired
                    ? "Expired Cert"
                    : !string.Equals(l.Status, "Completed", StringComparison.OrdinalIgnoreCase) && l.AvailabilityState == CourseAvailabilityState.Scheduled
                        ? "Upcoming"
                        : !string.Equals(l.Status, "Completed", StringComparison.OrdinalIgnoreCase) && l.AvailabilityState == CourseAvailabilityState.Expired
                            ? "Window Closed"
                            : l.Status;

                var quizResult = l.QuizPassed.HasValue ? (l.QuizPassed.Value ? "Passed" : "Failed") : "";
                sb.AppendLine(
                    $"{EscapeCsv(l.EmployeeNo)},{EscapeCsv(l.FullName)},{EscapeCsv(l.CompanyName)},{EscapeCsv(l.CompanyCode)},{EscapeCsv(l.DepartmentName ?? "General")},{EscapeCsv(l.CourseTitle)},v{l.VersionNo},{EscapeCsv(l.Category ?? "")},{EscapeCsv(effectiveStatus)},{(l.IsOverdue ? "Yes" : "No")},{(l.IsCertificateExpired ? "Yes" : "No")},{l.ProgressPercentage},{l.QuizScore?.ToString() ?? ""},{quizResult},{EscapeCsv(l.EnrolledDateDisplay)},{EscapeCsv(l.DueDateDisplay ?? "")},{EscapeCsv(l.CompletionDateDisplay ?? "")},{EscapeCsv(l.CertificateCode ?? "")}");
            }

            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
            return File(bytes, "text/csv", $"Shared_Course_Learners_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv");
        }

        var summary = await sharedLibrary.GetAggregateReportAsync(
            courseId, NormalizedVersionFilter, ct, companyId, NormalizedReportStatus, q);
        var sortedSummary = SortSummaryRows(summary, NormalizedReportSortBy);

        var sbSum = new StringBuilder();
        sbSum.AppendLine("Course Title,Active Version,Category,Company,Company Code,Eligible Staff,Total Enrolled,In Progress,Completed,Overdue,Expired Certs,Completion Rate %");

        foreach (var r in sortedSummary)
        {
            sbSum.AppendLine(
                $"{EscapeCsv(r.CourseTitle)},v{r.ActiveVersionNo},{EscapeCsv(r.Category ?? "")},{EscapeCsv(r.CompanyName)},{EscapeCsv(r.CompanyCode)},{r.EligibleCount},{r.EnrolledCount},{r.InProgressCount},{r.CompletedCount},{r.OverdueCount},{r.ExpiredCertCount},{r.CompletionPercentage}%");
        }

        var sumBytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sbSum.ToString())).ToArray();
        return File(sumBytes, "text/csv", $"Shared_Course_Aggregate_Report_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv");
    }

    public async Task<IActionResult> OnGetExportAuditCsvAsync(
        string? q,
        string? auditActionFilter,
        long? courseId,
        CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();
        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null || !access.CanExport) return Forbid();

        AuditActionFilter = auditActionFilter;
        MergeLegacyPlatformAuditQuery(courseId, q);
        if (!TryValidatePlatformAuditFilter(out _)) return BadRequest();

        var (entries, _, _, _, _, tzLabel, _) = await QueryPlatformAuditAsync(NormalizedAuditAction, ct);

        var sb = new StringBuilder();
        sb.AppendLine($"Audit ID,Date & Time ({tzLabel}),Actor,Action,Course ID,Summary,Details");
        foreach (var e in entries)
        {
            sb.AppendLine(
                $"{e.Id},{EscapeCsv(e.TimestampDisplay)},{EscapeCsv(e.ActorName)},{EscapeCsv(e.ActionLabel)},{e.CourseId?.ToString() ?? ""},{EscapeCsv(e.Summary)},{EscapeCsv(string.Join(" | ", e.DetailChips))}");
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv", $"Shared_Course_Audit_Trail_{DateTime.UtcNow:yyyyMMdd_HHmmss}.csv");
    }

    public string AuditLink(int page = 1, bool clear = false, string? remove = null,
        string? action = null, DateOnly? day = null, bool? ascending = null, string? view = null)
    {
        var values = new Dictionary<string, string?> { ["tab"] = "audit" };
        if (!clear)
        {
            values["Filter.From"] = Filter.From?.ToString("yyyy-MM-dd");
            values["Filter.To"] = Filter.To?.ToString("yyyy-MM-dd");
            values["Filter.ActivityDay"] = (day ?? Filter.ActivityDay)?.ToString("yyyy-MM-dd");
            values["Filter.Area"] = Filter.Area;
            values["Filter.Action"] = Filter.Action;
            values["Filter.Actor"] = Filter.Actor?.ToString();
            values["Filter.Search"] = Filter.Search;
            values["Filter.PageNumber"] = page.ToString();
            if (remove is not null)
            {
                if (remove == "Dates") { values.Remove("Filter.From"); values.Remove("Filter.To"); }
                else values.Remove("Filter." + remove);
            }
            if (action is not null) values["Filter.Action"] = action;
        }
        values["Filter.PageSize"] = Filter.PageSize is 10 or 50 or 100 ? Filter.PageSize.ToString() : null;
        values["Filter.View"] = (view ?? Filter.View) == "table" ? "table" : null;
        values["Filter.Ascending"] = (ascending ?? Filter.Ascending) ? "true" : null;
        var basePath = Request?.Path.HasValue == true ? (Request.PathBase + Request.Path).Value! : "/Learning/SharedLibrary";
        return QueryHelpers.AddQueryString(basePath, values);
    }

    private void MergeLegacyPlatformAuditQuery(long? courseId, string? search)
    {
        if (string.IsNullOrWhiteSpace(Filter.Area) && courseId.HasValue && courseId.Value > 0)
            Filter.Area = courseId.Value.ToString();
        if (string.IsNullOrWhiteSpace(Filter.Search) && !string.IsNullOrWhiteSpace(search))
            Filter.Search = search.Trim();
        if (Filter.PageNumber == 1 && AuditPageNumber > 1)
            Filter.PageNumber = AuditPageNumber;
    }

    private bool TryValidatePlatformAuditFilter(out string? error)
    {
        var invalidArea = !string.IsNullOrEmpty(Filter.Area) && (!long.TryParse(Filter.Area, out var areaId) || areaId <= 0);
        if (Filter.From is { Year: < 1900 or > 9998 }
            || Filter.To is { Year: < 1900 or > 9998 }
            || Filter.ActivityDay is { Year: < 1900 or > 9998 }
            || Filter.From > Filter.To
            || Filter.Actor is <= 0
            || Filter.Search?.Length > 100
            || invalidArea
            || (!string.IsNullOrEmpty(Filter.Action) && !AuditTrailReadService.Actions.Any(a => a.Key == Filter.Action))
            || Filter.PageSize is not (10 or 25 or 50 or 100)
            || Filter.View is not (null or "" or "timeline" or "table"))
        {
            error = Loc.T("Use a valid date range, area, recorded action, positive user ID and search of up to 100 characters.");
            return false;
        }
        error = null;
        return true;
    }

    private async Task LoadPlatformAuditTrailViewAsync(long? courseId, string? search, string legacyActionFilter, CancellationToken ct)
    {
        MergeLegacyPlatformAuditQuery(courseId, search);
        var courseOptions = Courses
            .Select(c => new LearningAuditAreaOption(c.Id.ToString(), c.Title))
            .ToList();
        var courseTitleById = Courses.ToDictionary(c => c.Id, c => c.Title);
        string? activeAreaLabel = long.TryParse(Filter.Area, out var selectedAreaId) && courseTitleById.TryGetValue(selectedAreaId, out var areaTitle)
            ? areaTitle
            : null;
        var hiddenFields = new Dictionary<string, string> { ["tab"] = "audit" };

        var hasFilterModelError = ModelState.Any(kv =>
            kv.Key.StartsWith("Filter.", StringComparison.OrdinalIgnoreCase) && kv.Value?.Errors.Count > 0);

        string? validationError = null;
        if (hasFilterModelError || !TryValidatePlatformAuditFilter(out validationError))
        {
            var (_, tzLabel, today) = await ResolvePlatformAuditTimeZoneAsync(ct);
            AuditTimeZoneDisplay = tzLabel;
            AuditFilterError = hasFilterModelError
                ? Loc.T("Some filter values are invalid. Clear the filters and try again.")
                : validationError;
            TotalAuditRecords = 0;
            AuditPageNumber = 1;
            AuditEntries = [];
            var emptyResult = new AuditTrailResult(
                PlatformAuditModule, [], 0, 1, true, false, Loc.T("All Companies"), tzLabel, true)
            {
                PageSize = AuditPageSize,
                Today = today,
                ActionCounts = new Dictionary<string, int>(),
                Activity = []
            };
            PlatformAuditView = new LearningAuditTrailView(
                emptyResult, Filter, AuditFilterError, "All Shared Courses", courseOptions, AuditLink, hiddenFields, null, activeAreaLabel);
            Response.StatusCode = 400;
            return;
        }

        var (entries, matchedLogs, rawLogs, actionCounts, activity, tzLabelOk, todayOk) =
            await QueryPlatformAuditAsync(legacyActionFilter, ct);

        AuditTimeZoneDisplay = tzLabelOk;
        AuditLogs = rawLogs;
        TotalAuditRecords = entries.Count;

        var pageSize = Filter.PageSize;
        var totalPages = Math.Max(1, (int)Math.Ceiling(TotalAuditRecords / (double)pageSize));
        var page = Math.Clamp(Filter.PageNumber, 1, totalPages);
        AuditPageNumber = page;

        AuditEntries = entries
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var pagedLogs = matchedLogs
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var (zone, _, _) = await ResolvePlatformAuditTimeZoneAsync(ct);
        var entryById = AuditEntries.ToDictionary(e => e.Id);
        var rows = pagedLogs
            .Select(log =>
            {
                var actorName = entryById.TryGetValue(log.Id, out var e) ? e.ActorName : null;
                return AuditTrailDisplay.Render(log, zone, actorName, sensitive: true);
            })
            .ToList();

        var rowTargetLabels = new Dictionary<long, string>();
        foreach (var log in pagedLogs)
        {
            if (log.EntityId.HasValue && courseTitleById.TryGetValue(log.EntityId.Value, out var title))
                rowTargetLabels[log.Id] = title;
        }

        var isFiltered = Filter.From.HasValue
            || Filter.To.HasValue
            || Filter.ActivityDay.HasValue
            || Filter.Actor.HasValue
            || !string.IsNullOrEmpty(Filter.Area)
            || !string.IsNullOrEmpty(Filter.Action)
            || !string.IsNullOrWhiteSpace(Filter.Search)
            || !string.IsNullOrEmpty(legacyActionFilter);

        var result = new AuditTrailResult(
            PlatformAuditModule,
            rows,
            TotalAuditRecords,
            page,
            Sensitive: true,
            CanViewGlobal: false,
            Loc.T("All Companies"),
            tzLabelOk,
            isFiltered)
        {
            PageSize = pageSize,
            Today = todayOk,
            ActionCounts = actionCounts,
            Activity = activity
        };

        PlatformAuditView = new LearningAuditTrailView(
            result,
            Filter,
            AuditFilterError,
            "All Shared Courses",
            courseOptions,
            AuditLink,
            hiddenFields,
            rowTargetLabels,
            activeAreaLabel);
    }

    private async Task<(TimeZoneInfo Zone, string TzLabel, DateOnly Today)> ResolvePlatformAuditTimeZoneAsync(CancellationToken ct)
    {
        var userCompanyId = User.GetCompanyId();
        string? tzId = null;
        if (userCompanyId.HasValue)
        {
            tzId = await db.Companies
                .AsNoTracking()
                .Where(c => c.Id == userCompanyId.Value && c.DeletedAt == null)
                .Select(c => c.Timezone)
                .FirstOrDefaultAsync(ct);
        }
        if (string.IsNullOrWhiteSpace(tzId))
        {
            tzId = await db.Companies
                .AsNoTracking()
                .Where(c => c.DeletedAt == null && c.Timezone != null)
                .OrderBy(c => c.Id)
                .Select(c => c.Timezone)
                .FirstOrDefaultAsync(ct);
        }
        var zone = CompanyTimeService.Resolve(tzId);
        var tzLabel = string.IsNullOrWhiteSpace(tzId) ? "UTC" : tzId;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
        return (zone, tzLabel, today);
    }

    private async Task<(
        List<PlatformAuditEntryView> Entries,
        List<AuditLog> MatchedLogs,
        List<AuditLog> RawLogs,
        Dictionary<string, int> ActionCounts,
        IReadOnlyList<AuditTrailDay> Activity,
        string TimeZoneLabel,
        DateOnly Today)> QueryPlatformAuditAsync(string legacyActionFilter, CancellationToken ct)
    {
        var rawLogs = await sharedLibrary.GetPlatformAuditLogsAsync(ct);
        var (zone, tzLabel, today) = await ResolvePlatformAuditTimeZoneAsync(ct);

        var actorUserIds = rawLogs
            .Where(l => l.UserId.HasValue)
            .Select(l => l.UserId!.Value)
            .Distinct()
            .ToList();

        var actorMap = actorUserIds.Count == 0
            ? new Dictionary<long, string>()
            : await (
                from u in db.Users.AsNoTracking()
                join e in db.Employees.AsNoTracking() on u.EmployeeId equals e.Id into empJoin
                from emp in empJoin.DefaultIfEmpty()
                where actorUserIds.Contains(u.Id)
                select new
                {
                    u.Id,
                    Name = emp != null && !string.IsNullOrWhiteSpace(emp.FullName)
                        ? emp.FullName
                        : (u.Email ?? $"User #{u.Id}")
                }
            ).ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        IEnumerable<(AuditLog Log, PlatformAuditEntryView Entry)> paired = rawLogs
            .Select(l => (Log: l, Entry: ParsePlatformAuditEntry(l, zone, actorMap)));

        if (Filter.From.HasValue)
        {
            var start = AuditTrailReadService.Boundary(Filter.From.Value, zone);
            paired = paired.Where(x => x.Log.CreatedAt >= start);
        }
        if (Filter.To.HasValue)
        {
            var end = AuditTrailReadService.Boundary(Filter.To.Value.AddDays(1), zone);
            paired = paired.Where(x => x.Log.CreatedAt < end);
        }
        if (long.TryParse(Filter.Area, out var areaCourseId) && areaCourseId > 0)
        {
            paired = paired.Where(x => x.Log.EntityId == areaCourseId);
        }
        if (Filter.Actor.HasValue)
        {
            paired = paired.Where(x => x.Log.UserId == Filter.Actor.Value);
        }
        if (!string.IsNullOrEmpty(legacyActionFilter))
        {
            paired = legacyActionFilter switch
            {
                "created" => paired.Where(x => x.Entry.ActionLabel is "Created" or "New Draft"),
                "updated" => paired.Where(x => x.Entry.ActionLabel == "Updated"),
                "published" => paired.Where(x => x.Entry.ActionLabel == "Published"),
                "submitted" => paired.Where(x => x.Entry.ActionLabel == "Submitted"),
                "audience" => paired.Where(x => x.Entry.ActionLabel == "Audience"),
                "archived" => paired.Where(x => x.Entry.ActionLabel is "Archived" or "Restored" or "Retired"),
                "discarded" => paired.Where(x => x.Entry.ActionLabel is "Discarded" or "Deleted"),
                _ => paired
            };
        }
        if (!string.IsNullOrWhiteSpace(Filter.Search))
        {
            var term = Filter.Search.Trim();
            paired = paired.Where(x =>
                x.Entry.Summary.Contains(term, StringComparison.OrdinalIgnoreCase)
                || x.Entry.ActorName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || x.Entry.ActionLabel.Contains(term, StringComparison.OrdinalIgnoreCase)
                || x.Entry.DetailChips.Any(c => c.Contains(term, StringComparison.OrdinalIgnoreCase))
                || x.Log.Id.ToString() == term
                || (x.Log.EntityId.HasValue && x.Log.EntityId.Value.ToString() == term)
                || (x.Log.UserId.HasValue && x.Log.UserId.Value.ToString() == term)
                || (x.Log.MetadataJson != null && x.Log.MetadataJson.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }

        var beforeAction = paired.ToList();

        var actionCounts = AuditTrailReadService.Actions.ToDictionary(
            a => a.Key,
            a => a.Code.HasValue
                ? beforeAction.Count(x => x.Log.ActionTypeId == a.Code)
                : beforeAction.Count(x => x.Log.ActionTypeId is not (158 or 159 or 160)));

        var selectedAction = AuditTrailReadService.Actions.FirstOrDefault(a => a.Key == Filter.Action);
        var afterAction = selectedAction is null
            ? beforeAction
            : selectedAction.Code is long actionCode
                ? beforeAction.Where(x => x.Log.ActionTypeId == actionCode).ToList()
                : beforeAction.Where(x => x.Log.ActionTypeId is not (158 or 159 or 160)).ToList();

        const int daysWindow = 14;
        var firstDay = today.AddDays(1 - daysWindow);
        var dayBuckets = new Dictionary<DateOnly, int>();
        foreach (var item in afterAction)
        {
            var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(item.Log.CreatedAt, zone).DateTime);
            if (localDate >= firstDay && localDate <= today)
                dayBuckets[localDate] = dayBuckets.GetValueOrDefault(localDate) + 1;
        }
        var activity = Enumerable.Range(0, daysWindow)
            .Select(i => firstDay.AddDays(i))
            .Select(d => new AuditTrailDay(d, dayBuckets.GetValueOrDefault(d)))
            .ToArray();

        var finalList = afterAction;
        if (Filter.ActivityDay is DateOnly activityDay)
        {
            var start = AuditTrailReadService.Boundary(activityDay, zone);
            var end = AuditTrailReadService.Boundary(activityDay.AddDays(1), zone);
            finalList = finalList.Where(x => x.Log.CreatedAt >= start && x.Log.CreatedAt < end).ToList();
        }

        finalList = Filter.Ascending
            ? finalList.OrderBy(x => x.Log.CreatedAt).ThenBy(x => x.Log.Id).ToList()
            : finalList.OrderByDescending(x => x.Log.CreatedAt).ThenByDescending(x => x.Log.Id).ToList();

        return (
            finalList.Select(x => x.Entry).ToList(),
            finalList.Select(x => x.Log).ToList(),
            rawLogs,
            actionCounts,
            activity,
            tzLabel,
            today);
    }

    private static PlatformAuditEntryView ParsePlatformAuditEntry(
        AuditLog log,
        TimeZoneInfo zone,
        Dictionary<long, string> actorMap)
    {
        var localTime = TimeZoneInfo.ConvertTime(log.CreatedAt, zone);
        var formattedTime = localTime.ToString("dd MMM yyyy, HH:mm");

        var actorName = log.UserId.HasValue && actorMap.TryGetValue(log.UserId.Value, out var name)
            ? name
            : (log.UserId.HasValue ? $"User #{log.UserId.Value}" : Loc.T("Platform System"));

        var summary = log.ActionDescription ?? string.Empty;
        var chips = new List<string>();
        string? metaAction = null;

        if (!string.IsNullOrWhiteSpace(log.MetadataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(log.MetadataJson);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("action", out var actEl) && actEl.ValueKind == JsonValueKind.String)
                    {
                        metaAction = actEl.GetString();
                    }
                    if (root.TryGetProperty("versionNo", out var verEl) && verEl.ValueKind == JsonValueKind.Number)
                    {
                        chips.Add($"v{verEl.GetInt32()}");
                    }
                    if (root.TryGetProperty("status", out var stEl) && stEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(stEl.GetString()))
                    {
                        chips.Add(stEl.GetString()!);
                    }
                    if (root.TryGetProperty("mode", out var modeEl) && modeEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(modeEl.GetString()))
                    {
                        var modeDisplay = modeEl.GetString() switch
                        {
                            "ASSIGNED_ONLY" => Loc.T("Assigned Only"),
                            "SELF" => Loc.T("Self-Enrol"),
                            "AUTO_REQUIRED" => Loc.T("Mandatory"),
                            _ => modeEl.GetString()!
                        };
                        chips.Add(modeDisplay);
                    }
                    if (root.TryGetProperty("scope", out var scopeEl) && scopeEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(scopeEl.GetString()))
                    {
                        var scopeDisplay = string.Equals(scopeEl.GetString(), "ALL", StringComparison.OrdinalIgnoreCase)
                            ? Loc.T("All Companies")
                            : Loc.T("Selected Companies");
                        chips.Add(scopeDisplay);
                    }
                    if (root.TryGetProperty("preAssignedEnrolledCount", out var preEl) && preEl.ValueKind == JsonValueKind.Number && preEl.GetInt32() > 0)
                    {
                        chips.Add(Loc.T("{0} pre-assigned", preEl.GetInt32()));
                    }
                    if (root.TryGetProperty("changeNote", out var noteEl) && noteEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(noteEl.GetString()))
                    {
                        var note = noteEl.GetString()!.Trim();
                        if (note.Length > 60) note = note[..57] + "...";
                        chips.Add(note);
                    }
                }
            }
            catch
            {
                // Ignore malformed historical metadata JSON
            }
        }

        var (actionLabel, actionTone) = ClassifyAuditAction(log.ActionTypeId, metaAction, summary);

        return new PlatformAuditEntryView(
            log.Id,
            formattedTime,
            actorName,
            actionLabel,
            actionTone,
            log.EntityId,
            summary,
            chips
        );
    }

    private static (string Label, string Tone) ClassifyAuditAction(long? actionTypeId, string? metaAction, string summary)
    {
        var act = (metaAction ?? string.Empty).ToLowerInvariant();
        if (act.Contains("discard") || summary.Contains("Discarded draft", StringComparison.OrdinalIgnoreCase))
            return ("Discarded", "overdue");
        if (act.Contains("publish") || summary.StartsWith("Published ", StringComparison.OrdinalIgnoreCase))
            return ("Published", "completed");
        if (act.Contains("submit") || summary.StartsWith("Submitted ", StringComparison.OrdinalIgnoreCase))
            return ("Submitted", "upcoming");
        if (act.Contains("audience") || summary.Contains("audience", StringComparison.OrdinalIgnoreCase))
            return ("Audience", "in-progress");
        if (act.Contains("archive") || summary.StartsWith("Archived ", StringComparison.OrdinalIgnoreCase))
            return ("Archived", "expired");
        if (act.Contains("restore") || summary.StartsWith("Restored ", StringComparison.OrdinalIgnoreCase))
            return ("Restored", "completed");
        if (act.Contains("retire") || summary.StartsWith("Retired ", StringComparison.OrdinalIgnoreCase))
            return ("Retired", "expired");
        if (summary.StartsWith("Created new Draft", StringComparison.OrdinalIgnoreCase))
            return ("New Draft", "draft");

        return actionTypeId switch
        {
            158 => ("Created", "completed"),
            160 => ("Deleted", "overdue"),
            _ => ("Updated", "in-progress")
        };
    }

    private static List<SharedCourseAggregateReportItem> SortSummaryRows(
        IEnumerable<SharedCourseAggregateReportItem> items,
        string sortBy) =>
        sortBy switch
        {
            "completion_asc" => items
                .OrderBy(r => r.EnrolledCount == 0 ? 1 : 0)
                .ThenBy(r => r.CompletionPercentage)
                .ThenByDescending(r => r.OverdueCount + r.ExpiredCertCount)
                .ThenBy(r => r.CourseTitle, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.CompanyName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "completion_desc" => items
                .OrderByDescending(r => r.EnrolledCount > 0)
                .ThenByDescending(r => r.CompletionPercentage)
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
            "company" => items
                .OrderBy(r => r.CompanyName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.CourseTitle, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            _ => items
                .OrderBy(r => r.CourseTitle, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.CompanyName, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };

    private static List<SharedCourseLearnerReportItem> SortLearnerRows(
        IEnumerable<SharedCourseLearnerReportItem> items,
        string sortBy) =>
        sortBy switch
        {
            "overdue" => items
                .OrderByDescending(l => l.IsOverdue)
                .ThenByDescending(l => l.IsCertificateExpired)
                .ThenBy(l => l.DueDate ?? DateTimeOffset.MaxValue)
                .ThenByDescending(l => l.EnrolledAt)
                .ToList(),
            "name" => items
                .OrderBy(l => l.FullName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(l => l.CourseTitle, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "company" => items
                .OrderBy(l => l.CompanyName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(l => l.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "progress_asc" => items
                .OrderBy(l => l.ProgressPercentage)
                .ThenByDescending(l => l.IsOverdue)
                .ThenBy(l => l.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "progress_desc" => items
                .OrderByDescending(l => l.ProgressPercentage)
                .ThenBy(l => l.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            _ => items
                .OrderByDescending(l => l.EnrolledAt)
                .ToList()
        };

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

    private static List<SharedCourseListItem> FilterCourseItems(
        List<SharedCourseListItem> items,
        string? search,
        string? status)
    {
        IEnumerable<SharedCourseListItem> filtered = items;

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            filtered = filtered.Where(item =>
                item.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(item.Category) && item.Category.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                item.EnrolmentMode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.AudienceScope.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (item.DraftRevision is { } dr && (
                    (!string.IsNullOrWhiteSpace(dr.Title) && dr.Title.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(dr.Category) && dr.Category.Contains(term, StringComparison.OrdinalIgnoreCase))
                )));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var s = status.Trim();
            if (string.Equals(s, "Scheduled", StringComparison.OrdinalIgnoreCase))
            {
                filtered = filtered.Where(item => item.AvailabilityState == CourseAvailabilityState.Scheduled);
            }
            else if (string.Equals(s, "Expired", StringComparison.OrdinalIgnoreCase))
            {
                filtered = filtered.Where(item => item.AvailabilityState == CourseAvailabilityState.Expired);
            }
            else
            {
                filtered = filtered.Where(item =>
                    string.Equals(item.CourseStatus, s, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(item.CurrentVersionStatus, s, StringComparison.OrdinalIgnoreCase));
            }
        }

        return filtered.ToList();
    }

    private static SharedCourseRowView BuildPrimaryRowView(SharedCourseListItem item) => new(
        item,
        IsDraftRevisionRow: false,
        item.PublishedVersionId ?? item.CurrentVersionId,
        item.PublishedVersionNo ?? item.CurrentVersionNo,
        item.PublishedVersionId.HasValue ? "Published" : item.CurrentVersionStatus,
        item.ModulesCount,
        item.HasQuiz,
        item.QuizQuestionsToDraw,
        item.QuizBankCount,
        item.AvailableFrom,
        item.AvailableUntil,
        item.AvailabilityState,
        item.DurationMinutes,
        HasPlannedAudience: false,
        EffectiveEnrolmentMode: item.EnrolmentMode,
        EffectiveAudienceScope: item.AudienceScope,
        EffectiveAudienceCompaniesCount: item.AudienceCompaniesCount
    );

    private void SetKpiSummary(List<SharedCourseListItem> allCourses)
    {
        TotalCourses = allCourses.Count;
        PublishedCourses = allCourses.Count(c => c.CourseStatus == "Published");
        DraftCourses = allCourses.Count(c =>
            c.CourseStatus == "Draft" ||
            c.CourseStatus == "PendingApproval" ||
            c.HasDraftVersion);
        TotalEnrolments = allCourses.Sum(c => c.TotalEnrolments);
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

    public async Task<IActionResult> OnPostDiscardDraftAsync(long courseId, long versionId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var result = await sharedLibrary.DiscardDraftVersionAsync(courseId, versionId, User, ct);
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

    public async Task<IActionResult> OnPostArchiveCourseAsync(long courseId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var result = await sharedLibrary.ArchiveCourseAsync(courseId, User, ct);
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

    public async Task<IActionResult> OnPostRestoreCourseAsync(long courseId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var result = await sharedLibrary.RestoreCourseAsync(courseId, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
            return RedirectToPage(new { tab = "courses", status = "Archived" });
        }

        Message = result.Message;
        return RedirectToPage(new { tab = "courses" });
    }
}
