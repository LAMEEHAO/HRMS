using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class TeamTrainingModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext,
    IHrmsAuditWriter audit,
    IHrmsEmailSender? emailSender = null,
    EmailTemplateRenderer? templates = null,
    ILogger<TeamTrainingModel>? logger = null,
    ICompanyTimeService? companyTime = null,
    IOptions<NotificationOptions>? notificationOptions = null) : PageModel
{
    private readonly ICompanyTimeService _companyTime = companyTime ?? new CompanyTimeService(db, companyContext);

    public const int PageSize = 10;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanManage { get; private set; }
    public bool CanAssignUsers { get; private set; }
    public bool CanSendReminders { get; private set; }
    public bool CanViewCatalogue { get; private set; }
    public bool CanViewMyTraining { get; private set; }
    public bool IsManager { get; private set; }

    public List<TeamMemberView> TeamMembers { get; private set; } = new();
    public List<CourseFilterOption> CourseOptions { get; private set; } = new();

    // Full-team KPI metrics (computed across all direct reports before search/status/page filters)
    public int TotalTeamMembers { get; private set; }
    public int TotalAssignedCourses { get; private set; }
    public int TotalCompletedCourses { get; private set; }
    public int TotalIncompleteCourses { get; private set; }
    public int TotalOverdueCourses { get; private set; }
    public int TotalExpiredCerts { get; private set; }
    public int TotalNeedsAttention => TotalOverdueCourses + TotalExpiredCerts;
    public bool HasAssignedCourses => TotalAssignedCourses > 0;
    public int TeamComplianceRate => TotalAssignedCourses > 0
        ? (int)Math.Round((double)TotalCompletedCourses / TotalAssignedCourses * 100)
        : 0;

    // Filter counts for status pills
    public int FilterAllCount { get; private set; }
    public int FilterAttentionCount { get; private set; }
    public int FilterOverdueCount { get; private set; }
    public int FilterExpiredCertCount { get; private set; }
    public int FilterInProgressCount { get; private set; }
    public int FilterCompletedCount { get; private set; }

    // Pagination metadata
    public int TotalFilteredMembers { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalFilteredMembers / (double)PageSize));

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? StatusFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? CourseFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SortBy { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    public string NormalizedStatusFilter => (StatusFilter ?? "all").Trim().ToLowerInvariant() switch
    {
        "attention" => "attention",
        "overdue" => "overdue",
        "expired" => "expired",
        "inprogress" => "inprogress",
        "completed" => "completed",
        _ => "all"
    };

    public string NormalizedSortBy => (SortBy ?? "attention").Trim().ToLowerInvariant() switch
    {
        "name" => "name",
        "compliance_asc" => "compliance_asc",
        "compliance_desc" => "compliance_desc",
        _ => "attention"
    };

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(Search)
        || NormalizedStatusFilter != "all"
        || (CourseFilter.HasValue && CourseFilter.Value > 0);

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed record CourseFilterOption(long Id, string Title);

    public sealed class TeamMemberView
    {
        public long EmployeeId { get; set; }
        public string EmployeeNo { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string DepartmentName { get; set; } = string.Empty;
        public bool HasActiveLoginAccount { get; set; }
        public string? AccountIssueLabel { get; set; }
        public bool DefaultExpanded { get; set; }
        public List<TeamMemberCourseView> Courses { get; set; } = new();

        public int TotalCourses => Courses.Count;
        public int CompletedCount => Courses.Count(c => c.IsCompletedValid);
        public int InProgressCount => Courses.Count(c => c.IsActiveInProgress);
        public int UpcomingCount => Courses.Count(c => c.IsUpcoming);
        public int WindowExpiredCount => Courses.Count(c => c.IsWindowExpired);
        public int OverdueCount => Courses.Count(c => c.IsOverdue);
        public int ExpiredCertCount => Courses.Count(c => c.IsCertificateExpired);
        public int NeedsAttentionCount => OverdueCount + ExpiredCertCount;
        public int CompletionRate => TotalCourses > 0 ? (int)Math.Round((double)CompletedCount / TotalCourses * 100) : 0;
    }

    public sealed class TeamMemberCourseView
    {
        public long CourseId { get; set; }
        public long EnrollmentId { get; set; }
        public int VersionNo { get; set; } = 1;
        public string Title { get; set; } = string.Empty;
        public string? Category { get; set; }
        public string Status { get; set; } = "In Progress";
        public int ProgressPercentage { get; set; }
        public int? QuizScore { get; set; }
        public bool? QuizPassed { get; set; }
        public DateTimeOffset EnrolledAt { get; set; }
        public DateTimeOffset? DueDate { get; set; }
        public string? DueDateDisplay { get; set; }
        public DateTimeOffset? CompletionDate { get; set; }
        public DateOnly? AvailableFrom { get; set; }
        public DateOnly? AvailableUntil { get; set; }
        public bool IsUpcoming { get; set; }
        public bool IsWindowExpired { get; set; }
        public bool IsOverdue { get; set; }
        public bool IsCertificateExpired { get; set; }
        public long? CertificateId { get; set; }
        public string? CertificateExpiryDateDisplay { get; set; }
        public bool RemindedRecently { get; set; }
        public int? PreviousCompletedVersionNo { get; set; }
        public long? PreviousCompletedCertificateId { get; set; }

        public bool IsCompletedValid => Status == "Completed" && !IsCertificateExpired;
        public bool IsActiveInProgress => Status != "Completed" && !IsUpcoming && !IsWindowExpired;
        public bool CanRemindRow => (!IsCompletedValid && !IsUpcoming && !IsWindowExpired) || IsCertificateExpired;
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var teamAccess = await navigation.GetModuleAccessAsync(User, "team-training", ct)
            ?? await navigation.GetModuleAccessAsync(User, "team-training-progress", ct);
        var coursesAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        if (teamAccess is null && coursesAccess is null)
        {
            return Forbid();
        }

        var isHrOrAdmin = (coursesAccess is not null && (coursesAccess.CanCreate || coursesAccess.CanEdit))
            || await navigation.IsSystemAccountAsync(User, ct);
        CanManage = coursesAccess is not null && (coursesAccess.CanCreate || coursesAccess.CanEdit);
        CanSendReminders = isHrOrAdmin || teamAccess is not null;

        var assignAccess = await navigation.GetModuleAccessAsync(User, "learning-assign-users", ct);
        CanAssignUsers = assignAccess is not null;

        var catalogAccess = await navigation.GetModuleAccessAsync(User, "course-catalogue", ct);
        CanViewCatalogue = catalogAccess is not null || coursesAccess is not null;
        var myTrainingAccess = await navigation.GetModuleAccessAsync(User, "my-training", ct);
        CanViewMyTraining = myTrainingAccess is not null || coursesAccess is not null;

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var employeeId = GetCurrentEmployeeId();

        if (!employeeId.HasValue)
        {
            IsManager = false;
            TeamMembers = new();
            return Page();
        }

        // Subordinates-only view: Only active employees whose Reports to (SuperiorId) points directly to the current user are shown.
        var allDirectReports = await db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .Where(e =>
                e.CompanyId == companyId.Value &&
                e.DeletedAt == null &&
                e.IsActive &&
                e.SuperiorId == employeeId.Value &&
                e.Id != employeeId.Value)
            .OrderBy(e => e.FullName)
            .ToListAsync(ct);

        IsManager = allDirectReports.Count > 0;
        if (allDirectReports.Count == 0)
        {
            TeamMembers = new();
            return Page();
        }

        var allMemberIds = allDirectReports.Select(e => e.Id).ToList();

        // Batch-load login account status for all direct reports
        var userAccounts = await db.Users
            .AsNoTracking()
            .Where(u => u.EmployeeId.HasValue && allMemberIds.Contains(u.EmployeeId.Value) && u.DeletedAt == null)
            .Select(u => new { EmployeeId = u.EmployeeId!.Value, u.Id, u.IsActive, u.LockedAt })
            .ToListAsync(ct);

        var userByEmpId = userAccounts
            .GroupBy(u => u.EmployeeId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(u => u.IsActive && u.LockedAt == null).First());

        var activeUserIds = userByEmpId.Values
            .Where(u => u.IsActive && u.LockedAt == null)
            .Select(u => u.Id)
            .ToList();

        var now = DateTimeOffset.UtcNow;
        var cutoff24h = now.AddHours(-24);

        var recentReminderKeys = activeUserIds.Count == 0
            ? new HashSet<(long UserId, long CourseId)>()
            : (await db.NotificationRecipients
                .AsNoTracking()
                .Where(n => activeUserIds.Contains(n.UserId)
                    && n.Category == "LEARNING"
                    && n.Kind == "REMINDER"
                    && n.EntityType == "Course"
                    && n.CreatedAt >= cutoff24h)
                .Select(n => new { n.UserId, CourseId = n.EntityId })
                .ToListAsync(ct))
                .Select(x => (x.UserId, x.CourseId))
                .ToHashSet();

        var rawEnrollments = await db.CourseEnrollments
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.Course)
                .ThenInclude(c => c!.Versions)
            .Include(e => e.Course)
                .ThenInclude(c => c!.Quizzes)
            .Include(e => e.Version)
                .ThenInclude(v => v!.Quiz)
            .Include(e => e.Certificates)
            .Where(e => allMemberIds.Contains(e.EmployeeId)
                && e.CompanyId == companyId.Value
                && e.DeletedAt == null
                && !e.RemovedByHr
                && e.Course != null
                && e.Course.DeletedAt == null)
            .OrderByDescending(e => e.EnrolledAt)
            .ToListAsync(ct);

        // Keep completed history even if course later unpublished, but exclude superseded incomplete enrollments & unpublished incomplete drafts
        var validEnrollments = rawEnrollments
            .Where(e => !CourseVersionService.IsSupersededIncompleteEnrollment(e, e.Course))
            .Where(e => string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(e.Course!.Status, "Published", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var companyTzId = await db.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId.Value && c.DeletedAt == null)
            .Select(c => c.Timezone)
            .FirstOrDefaultAsync(ct);
        var companyZone = CompanyTimeService.Resolve(companyTzId);
        var today = await _companyTime.GetTodayForCompanyAsync(companyId.Value, ct);

        var enrollmentsByEmp = validEnrollments
            .GroupBy(e => e.EmployeeId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var courseOptionDict = new Dictionary<long, string>();

        var allMembers = allDirectReports.Select(emp =>
        {
            userByEmpId.TryGetValue(emp.Id, out var userAcc);
            var hasActiveLogin = userAcc is not null && userAcc.IsActive && userAcc.LockedAt == null;
            string? accountIssue = userAcc is null
                ? Loc.T("No Login Account")
                : !userAcc.IsActive
                    ? Loc.T("Account Inactive")
                    : userAcc.LockedAt.HasValue
                        ? Loc.T("Account Locked")
                        : null;

            var empEnrollments = enrollmentsByEmp.TryGetValue(emp.Id, out var list) ? list : [];

            // Deduplicate multi-version enrollments per course so compliance is never double-counted:
            // show the active current version (or newest completion) as primary, and attach any older completed version as metadata.
            var courses = empEnrollments
                .GroupBy(e => e.CourseId)
                .Select(grp =>
                {
                    var primary = grp
                        .OrderByDescending(e => !string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                        .ThenByDescending(e => e.Version?.VersionNo ?? 1)
                        .ThenByDescending(e => e.EnrolledAt)
                        .First();

                    var prevCompleted = !string.Equals(primary.Status, "Completed", StringComparison.OrdinalIgnoreCase)
                        ? grp
                            .Where(e => e.Id != primary.Id && string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(e => e.Version?.VersionNo ?? 1)
                            .FirstOrDefault()
                        : null;
                    var prevCert = prevCompleted?.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);

                    var ver = primary.Version;
                    var availState = ver != null
                        ? CourseVersionService.ResolveAvailabilityState(ver, today)
                        : CourseAvailabilityState.Active;
                    var isCompleted = string.Equals(primary.Status, "Completed", StringComparison.OrdinalIgnoreCase);
                    var isUpcoming = !isCompleted && availState == CourseAvailabilityState.Scheduled;
                    var isWindowExpired = !isCompleted && availState == CourseAvailabilityState.Expired;

                    var activeCert = primary.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
                    var isCertExpired = isCompleted && activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value < now;
                    var isOverdue = !isCompleted && !isUpcoming && !isWindowExpired && primary.DueDate.HasValue && primary.DueDate.Value < now;

                    var passingScore = ver?.Quiz?.PassingScore ?? primary.Course?.Quiz?.PassingScore ?? 80;
                    var quizPassed = primary.QuizScore.HasValue ? (isCompleted || primary.QuizScore.Value >= passingScore) : (bool?)null;

                    var resolvedTitle = ver is not null ? ver.ResolveTitle(primary.Course) : primary.Course!.Title;
                    var resolvedCategory = ver is not null ? ver.ResolveCategory(primary.Course) : primary.Course?.Category;
                    courseOptionDict.TryAdd(primary.CourseId, resolvedTitle);

                    var dueDateDisplay = primary.DueDate.HasValue
                        ? TimeZoneInfo.ConvertTime(primary.DueDate.Value, companyZone).ToString("dd MMM yyyy")
                        : null;
                    var certExpiryDisplay = activeCert?.ExpiryDate.HasValue == true
                        ? TimeZoneInfo.ConvertTime(activeCert.ExpiryDate.Value, companyZone).ToString("dd MMM yyyy")
                        : null;

                    var remindedRecently = hasActiveLogin && userAcc != null && recentReminderKeys.Contains((userAcc.Id, primary.CourseId));

                    return new TeamMemberCourseView
                    {
                        CourseId = primary.CourseId,
                        EnrollmentId = primary.Id,
                        VersionNo = ver?.VersionNo ?? 1,
                        Title = resolvedTitle,
                        Category = resolvedCategory,
                        Status = primary.Status,
                        ProgressPercentage = primary.ProgressPercentage,
                        QuizScore = primary.QuizScore,
                        QuizPassed = quizPassed,
                        EnrolledAt = primary.EnrolledAt,
                        DueDate = primary.DueDate,
                        DueDateDisplay = dueDateDisplay,
                        CompletionDate = primary.CompletionDate,
                        AvailableFrom = ver?.AvailableFrom,
                        AvailableUntil = ver?.AvailableUntil,
                        IsUpcoming = isUpcoming,
                        IsWindowExpired = isWindowExpired,
                        IsOverdue = isOverdue,
                        IsCertificateExpired = isCertExpired,
                        CertificateId = activeCert?.Id,
                        CertificateExpiryDateDisplay = certExpiryDisplay,
                        RemindedRecently = remindedRecently,
                        PreviousCompletedVersionNo = prevCompleted is not null ? (prevCompleted.Version?.VersionNo ?? 1) : null,
                        PreviousCompletedCertificateId = prevCert?.Id
                    };
                })
                .OrderByDescending(c => c.IsOverdue)
                .ThenByDescending(c => c.IsCertificateExpired)
                .ThenByDescending(c => c.IsActiveInProgress)
                .ThenBy(c => c.IsCompletedValid)
                .ThenByDescending(c => c.EnrolledAt)
                .ToList();

            return new TeamMemberView
            {
                EmployeeId = emp.Id,
                EmployeeNo = emp.EmployeeNo ?? $"EMP-{emp.Id}",
                FullName = emp.FullName ?? Loc.T("Unnamed Employee"),
                DepartmentName = emp.Department?.DepartmentName ?? Loc.T("General"),
                HasActiveLoginAccount = hasActiveLogin,
                AccountIssueLabel = accountIssue,
                Courses = courses
            };
        }).ToList();

        CourseOptions = courseOptionDict
            .OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new CourseFilterOption(kv.Key, kv.Value))
            .ToList();

        // Full-team KPI metrics (independent of search/status/pagination)
        TotalTeamMembers = allMembers.Count;
        TotalAssignedCourses = allMembers.Sum(m => m.TotalCourses);
        TotalCompletedCourses = allMembers.Sum(m => m.CompletedCount);
        TotalIncompleteCourses = allMembers.Sum(m => m.InProgressCount);
        TotalOverdueCourses = allMembers.Sum(m => m.OverdueCount);
        TotalExpiredCerts = allMembers.Sum(m => m.ExpiredCertCount);

        // Apply search and course filter first to compute accurate status pill counts
        IEnumerable<TeamMemberView> scoped = allMembers;
        if (!string.IsNullOrWhiteSpace(Search))
        {
            var term = Search.Trim();
            scoped = scoped.Where(m =>
                m.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.EmployeeNo.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.DepartmentName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                m.Courses.Any(c =>
                    c.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(c.Category) && c.Category.Contains(term, StringComparison.OrdinalIgnoreCase)))
            );
        }

        if (CourseFilter.HasValue && CourseFilter.Value > 0)
        {
            var cid = CourseFilter.Value;
            scoped = scoped
                .Where(m => m.Courses.Any(c => c.CourseId == cid))
                .Select(m => new TeamMemberView
                {
                    EmployeeId = m.EmployeeId,
                    EmployeeNo = m.EmployeeNo,
                    FullName = m.FullName,
                    DepartmentName = m.DepartmentName,
                    HasActiveLoginAccount = m.HasActiveLoginAccount,
                    AccountIssueLabel = m.AccountIssueLabel,
                    Courses = m.Courses.Where(c => c.CourseId == cid).ToList()
                });
        }

        var scopedList = scoped.ToList();
        FilterAllCount = scopedList.Count;
        FilterAttentionCount = scopedList.Count(m => m.NeedsAttentionCount > 0);
        FilterOverdueCount = scopedList.Count(m => m.OverdueCount > 0);
        FilterExpiredCertCount = scopedList.Count(m => m.ExpiredCertCount > 0);
        FilterInProgressCount = scopedList.Count(m => m.InProgressCount > 0);
        FilterCompletedCount = scopedList.Count(m => m.TotalCourses > 0 && m.CompletedCount == m.TotalCourses);

        // Apply status filter
        IEnumerable<TeamMemberView> filtered = NormalizedStatusFilter switch
        {
            "attention" => scopedList.Where(m => m.NeedsAttentionCount > 0),
            "overdue" => scopedList.Where(m => m.OverdueCount > 0),
            "expired" => scopedList.Where(m => m.ExpiredCertCount > 0),
            "inprogress" => scopedList.Where(m => m.InProgressCount > 0),
            "completed" => scopedList.Where(m => m.TotalCourses > 0 && m.CompletedCount == m.TotalCourses),
            _ => scopedList
        };

        // Apply sorting
        var sorted = NormalizedSortBy switch
        {
            "name" => filtered.OrderBy(m => m.FullName, StringComparer.OrdinalIgnoreCase).ToList(),
            "compliance_asc" => filtered
                .OrderBy(m => m.TotalCourses == 0 ? 1 : 0)
                .ThenBy(m => m.CompletionRate)
                .ThenByDescending(m => m.NeedsAttentionCount)
                .ThenBy(m => m.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            "compliance_desc" => filtered
                .OrderByDescending(m => m.TotalCourses > 0)
                .ThenByDescending(m => m.CompletionRate)
                .ThenBy(m => m.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            _ => filtered
                .OrderByDescending(m => m.NeedsAttentionCount)
                .ThenByDescending(m => m.OverdueCount)
                .ThenByDescending(m => m.InProgressCount)
                .ThenBy(m => m.FullName, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };

        TotalFilteredMembers = sorted.Count;
        PageNumber = Math.Clamp(PageNumber, 1, TotalPages);

        var pageMembers = sorted
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .ToList();

        // Smart default expansion: expand all for small teams (<=3); for larger teams, expand first 3 needing attention (or first 1) so the page stays compact
        if (pageMembers.Count <= 3)
        {
            foreach (var m in pageMembers) m.DefaultExpanded = true;
        }
        else
        {
            var expandedCount = 0;
            foreach (var m in pageMembers)
            {
                if (m.NeedsAttentionCount > 0 && expandedCount < 3)
                {
                    m.DefaultExpanded = true;
                    expandedCount++;
                }
            }
            if (expandedCount == 0 && pageMembers.Count > 0)
            {
                pageMembers[0].DefaultExpanded = true;
            }
        }

        TeamMembers = pageMembers;

        return Page();
    }

    public async Task<IActionResult> OnPostSendReminderAsync(
        long employeeId,
        long courseId,
        CancellationToken ct = default,
        long? enrollmentId = null,
        string? roleDashboard = null)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var teamAccess = await navigation.GetModuleAccessAsync(User, "team-training", ct)
            ?? await navigation.GetModuleAccessAsync(User, "team-training-progress", ct);
        var coursesAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
        var isHrOrAdmin = (coursesAccess is not null && (coursesAccess.CanCreate || coursesAccess.CanEdit))
            || await navigation.IsSystemAccountAsync(User, ct);

        if (!isHrOrAdmin && teamAccess is null)
        {
            return Forbid();
        }

        var companyId = companyContext.CompanyId ?? User.GetCompanyId();
        if (!companyId.HasValue) return Forbid();

        var callerEmployeeId = GetCurrentEmployeeId();

        IActionResult RedirectBack() => RedirectToPage(new
        {
            roleDashboard = string.IsNullOrWhiteSpace(roleDashboard) ? Definition.Slug : roleDashboard,
            Search,
            StatusFilter = NormalizedStatusFilter == "all" ? null : NormalizedStatusFilter,
            CourseFilter,
            SortBy = NormalizedSortBy == "attention" ? null : NormalizedSortBy,
            PageNumber = PageNumber > 1 ? (int?)PageNumber : null
        });

        // Verify target employee is active in caller's company
        var targetEmp = await db.Employees.FirstOrDefaultAsync(
            e => e.Id == employeeId && e.CompanyId == companyId.Value && e.DeletedAt == null && e.IsActive, ct);
        var course = await db.Courses
            .Include(c => c.Versions)
            .FirstOrDefaultAsync(c => c.Id == courseId && c.DeletedAt == null && (c.CompanyId == null || c.CompanyId == companyId.Value), ct);

        if (targetEmp == null || course == null)
        {
            ErrorMessage = Loc.T("Target employee or course not found in current company.");
            return RedirectBack();
        }

        if (!isHrOrAdmin)
        {
            if (!callerEmployeeId.HasValue) return Forbid();

            var isDirectReport = targetEmp.SuperiorId == callerEmployeeId.Value && targetEmp.Id != callerEmployeeId.Value;

            if (!isDirectReport)
            {
                ErrorMessage = Loc.T("Target employee is outside your direct reporting scope.");
                return RedirectBack();
            }
        }

        var now = DateTimeOffset.UtcNow;

        // Resolve non-superseded enrollment for this company, employee, and course
        var candidateEnrollments = await db.CourseEnrollments
            .Include(e => e.Version)
            .Include(e => e.Certificates)
            .Where(e => e.CourseId == courseId
                && e.EmployeeId == employeeId
                && e.CompanyId == companyId.Value
                && e.DeletedAt == null
                && !e.RemovedByHr)
            .ToListAsync(ct);

        var activeEnrollments = candidateEnrollments
            .Where(e => !CourseVersionService.IsSupersededIncompleteEnrollment(e, course))
            .ToList();

        CourseEnrollment? enrollment = null;
        if (enrollmentId.HasValue && enrollmentId.Value > 0)
        {
            enrollment = activeEnrollments.FirstOrDefault(e => e.Id == enrollmentId.Value);
        }
        enrollment ??= activeEnrollments
            .OrderByDescending(e => !string.Equals(e.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(e => e.Version?.VersionNo ?? 1)
            .ThenByDescending(e => e.EnrolledAt)
            .FirstOrDefault();

        if (enrollment is null)
        {
            ErrorMessage = Loc.T("Course '{0}' is not assigned to {1}.", course.Title, targetEmp.FullName ?? Loc.T("Employee"));
            return RedirectBack();
        }

        var resolvedTitle = enrollment.Version is not null ? enrollment.Version.ResolveTitle(course) : course.Title;
        var resolvedCategory = (enrollment.Version is not null ? enrollment.Version.ResolveCategory(course) : course.Category) ?? "General";
        var companyTzId = await db.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId.Value && c.DeletedAt == null)
            .Select(c => c.Timezone)
            .FirstOrDefaultAsync(ct);
        var companyZone = CompanyTimeService.Resolve(companyTzId);
        var today = await _companyTime.GetTodayForCompanyAsync(companyId.Value, ct);

        var isRecertificationReminder = false;
        DateTimeOffset? expiredCertDate = null;

        if (string.Equals(enrollment.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            var activeCert = enrollment.Certificates.FirstOrDefault(c => c.DeletedAt == null && c.SupersededAt == null);
            var isCertExpired = activeCert?.ExpiryDate.HasValue == true && activeCert.ExpiryDate.Value < now;
            if (!isCertExpired)
            {
                ErrorMessage = Loc.T("{0} has already completed '{1}'.", targetEmp.FullName ?? Loc.T("Employee"), resolvedTitle);
                return RedirectBack();
            }

            isRecertificationReminder = true;
            expiredCertDate = activeCert!.ExpiryDate;
        }
        else
        {
            if (!string.Equals(course.Status, "Published", StringComparison.OrdinalIgnoreCase))
            {
                ErrorMessage = Loc.T("Cannot send reminder: '{0}' is not currently published.", resolvedTitle);
                return RedirectBack();
            }

            if (enrollment.Version is not null)
            {
                var availState = CourseVersionService.ResolveAvailabilityState(enrollment.Version, today);
                if (availState == CourseAvailabilityState.Scheduled && enrollment.Version.AvailableFrom.HasValue)
                {
                    ErrorMessage = Loc.T("Cannot send reminder: '{0}' does not open until {1}.", resolvedTitle, enrollment.Version.AvailableFrom.Value.ToString("dd MMM yyyy"));
                    return RedirectBack();
                }
                if (availState == CourseAvailabilityState.Expired && enrollment.Version.AvailableUntil.HasValue)
                {
                    ErrorMessage = Loc.T("Cannot send reminder: '{0}' closed on {1}.", resolvedTitle, enrollment.Version.AvailableUntil.Value.ToString("dd MMM yyyy"));
                    return RedirectBack();
                }
            }
        }

        // Require an active, unlocked login account so the recipient can actually receive the in-app notification & sign in
        var targetUser = await db.Users
            .Where(u => u.EmployeeId == targetEmp.Id && u.DeletedAt == null)
            .OrderByDescending(u => u.IsActive && u.LockedAt == null)
            .FirstOrDefaultAsync(ct);

        if (targetUser == null)
        {
            ErrorMessage = Loc.T("Cannot send reminder: No active login account is associated with {0}.", targetEmp.FullName ?? Loc.T("Employee"));
            return RedirectBack();
        }
        if (!targetUser.IsActive || targetUser.LockedAt.HasValue)
        {
            ErrorMessage = Loc.T("Cannot send reminder: The login account for {0} is inactive or locked.", targetEmp.FullName ?? Loc.T("Employee"));
            return RedirectBack();
        }

        // Rate limit: One reminder per employee and course per 24 hours
        var cutoff24h = now.AddHours(-24);
        var recentReminderExists = await db.NotificationRecipients
            .AnyAsync(n => n.UserId == targetUser.Id
                && n.CompanyId == companyId.Value
                && n.Category == "LEARNING"
                && n.Kind == "REMINDER"
                && n.EntityType == "Course"
                && n.EntityId == course.Id
                && n.CreatedAt >= cutoff24h, ct);

        if (recentReminderExists)
        {
            ErrorMessage = Loc.T("A reminder for '{0}' was already sent to {1} within the last 24 hours.", resolvedTitle, targetEmp.FullName ?? Loc.T("Employee"));
            return RedirectBack();
        }

        var notifEvent = new NotificationEvent
        {
            OperationId = Guid.NewGuid(),
            EntityType = "Course",
            EntityId = course.Id,
            State = isRecertificationReminder ? "RECERTIFICATION_REMINDER" : "REMINDER",
            CreatedAt = now,
            Status = "PROCESSED",
            Attempts = 1,
            NextAttemptAt = now
        };
        db.NotificationEvents.Add(notifEvent);
        await db.SaveChangesAsync(ct);

        db.NotificationRecipients.Add(new NotificationRecipient
        {
            EventId = notifEvent.Id,
            UserId = targetUser.Id,
            CompanyId = companyId.Value,
            Category = "LEARNING",
            Kind = "REMINDER",
            EntityType = "Course",
            EntityId = course.Id,
            State = isRecertificationReminder ? "RECERTIFICATION_REMINDER" : "REMINDER",
            DeduplicationKey = $"learning-reminder-{course.Id}-{targetUser.Id}-{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}",
            Title = isRecertificationReminder ? "Certificate Renewal Reminder" : "Training Reminder",
            Summary = isRecertificationReminder
                ? $"Supervisor Reminder: Your certificate for '{resolvedTitle}' has expired. Please complete the refresher course."
                : $"Supervisor Reminder: Please complete your assigned training course '{resolvedTitle}'.",
            ModuleSlug = "my-training",
            RequiresAction = true,
            InAppVisible = true,
            CreatedAt = now
        });

        audit.Record(
            "LearningNudge",
            AuditAction.Create,
            course.Id,
            isRecertificationReminder
                ? $"Sent certificate renewal reminder to {targetEmp.FullName} for '{resolvedTitle}'"
                : $"Sent training reminder to {targetEmp.FullName} for '{resolvedTitle}'",
            new
            {
                action = isRecertificationReminder ? "nudge_recertification" : "nudge",
                courseId = course.Id,
                enrollmentId = enrollment.Id,
                versionNo = enrollment.Version?.VersionNo ?? 1,
                courseTitle = resolvedTitle,
                isRecertification = isRecertificationReminder,
                recipientEmployeeId = targetEmp.Id,
                recipientName = targetEmp.FullName,
                companyId = companyId.Value
            }
        );
        await db.SaveChangesAsync(ct);

        var emailSent = false;
        string? emailError = null;

        if (emailSender is not null && !string.IsNullOrWhiteSpace(targetUser.Email))
        {
            try
            {
                var configuredRoot = notificationOptions?.Value.PublicBaseUrl ?? string.Empty;
                if (!Uri.TryCreate(configuredRoot, UriKind.Absolute, out var root)
                    || (root.Scheme != Uri.UriSchemeHttps && !(root.IsLoopback && root.Scheme == Uri.UriSchemeHttp))
                    || root.UserInfo.Length != 0 || root.Query.Length != 0 || root.Fragment.Length != 0)
                {
                    logger?.LogWarning("No valid public URL is configured for training reminder emails.");
                    Message = Loc.T("Reminder notification delivered to {0} for '{1}'.", targetEmp.FullName ?? Loc.T("Employee"), resolvedTitle);
                    return RedirectBack();
                }

                var myTrainingUrl = root.AbsoluteUri.TrimEnd('/') + "/Learning/MyTraining";

                var recipientCulture = await HrmsLogin.Services.EmailLanguage.ForUserAsync(db, targetUser.Id, ct);
                var supervisorName = User.Identity?.Name ?? HrmsLogin.Services.Localization.Loc.For(recipientCulture, "Your Supervisor");
                if (callerEmployeeId.HasValue)
                {
                    var callerFullName = await db.Employees
                        .Where(e => e.Id == callerEmployeeId.Value)
                        .Select(e => e.FullName)
                        .FirstOrDefaultAsync(ct);
                    if (!string.IsNullOrWhiteSpace(callerFullName))
                    {
                        supervisorName = callerFullName;
                    }
                }

                var templateCode = isRecertificationReminder ? "TRAINING_RECERTIFICATION_REMINDER" : "TRAINING_REMINDER";
                Dictionary<string, string> templateValues;

                if (isRecertificationReminder)
                {
                    var expiredDateStr = expiredCertDate.HasValue
                        ? TimeZoneInfo.ConvertTime(expiredCertDate.Value, companyZone).ToString("dd MMM yyyy")
                        : HrmsLogin.Services.Localization.Loc.For(recipientCulture, "Expired");

                    templateValues = new Dictionary<string, string>
                    {
                        ["EmployeeName"] = targetEmp.FullName ?? "Employee",
                        ["SupervisorName"] = supervisorName,
                        ["CourseTitle"] = resolvedTitle,
                        ["Category"] = resolvedCategory,
                        ["ExpiredDate"] = expiredDateStr,
                        ["ActionLink"] = myTrainingUrl
                    };
                }
                else
                {
                    var dueDateStr = enrollment.DueDate.HasValue
                        ? TimeZoneInfo.ConvertTime(enrollment.DueDate.Value, companyZone).ToString("dd MMM yyyy")
                        : HrmsLogin.Services.Localization.Loc.For(recipientCulture, "No specific deadline");

                    templateValues = new Dictionary<string, string>
                    {
                        ["EmployeeName"] = targetEmp.FullName ?? "Employee",
                        ["SupervisorName"] = supervisorName,
                        ["CourseTitle"] = resolvedTitle,
                        ["Category"] = resolvedCategory,
                        ["Progress"] = enrollment.ProgressPercentage.ToString(),
                        ["DueDate"] = dueDateStr,
                        ["ActionLink"] = myTrainingUrl
                    };
                }

                string subject;
                string textBody;
                string? htmlBody;
                IReadOnlyList<EmailInlineImage>? inlineImages;

                if (templates != null)
                {
                    var rendered = await templates.RenderAsync(templateCode, templateValues, ct, companyId.Value, recipientCulture);
                    subject = rendered.Subject;
                    textBody = rendered.Text;
                    htmlBody = rendered.Html;
                    inlineImages = rendered.Images;
                }
                else
                {
                    var definition = EmailTemplateCatalog.Find(templateCode);
                    var rendered = EmailTemplateRenderer.Render(definition, definition.Subject, definition.Body, templateValues);
                    subject = rendered.Subject;
                    textBody = rendered.Text;
                    htmlBody = rendered.Html;
                    inlineImages = rendered.Images;
                }

                var emailMessage = new EmailMessage(
                    targetUser.Email,
                    subject,
                    textBody,
                    htmlBody,
                    InlineImages: inlineImages,
                    CompanyId: companyId.Value
                );
                await emailSender.SendAsync(emailMessage, ct);
                emailSent = true;
            }
            catch (Exception ex)
            {
                emailError = ex.Message;
                logger?.LogWarning(ex, "Failed to send training reminder email to {Email} for course {CourseId}", targetUser.Email, course.Id);
            }
        }

        if (emailSent)
        {
            Message = Loc.T("Reminder notification and email delivered to {0} ({1}) for '{2}'.", targetEmp.FullName ?? Loc.T("Employee"), targetUser.Email!, resolvedTitle);
        }
        else if (emailError != null)
        {
            Message = Loc.T("In-system reminder notification delivered to {0}. (Email note: {1})", targetEmp.FullName ?? Loc.T("Employee"), emailError);
        }
        else
        {
            Message = Loc.T("Reminder notification delivered to {0} for '{1}'.", targetEmp.FullName ?? Loc.T("Employee"), resolvedTitle);
        }

        return RedirectBack();
    }

    private long? GetCurrentEmployeeId()
    {
        var claim = User.FindFirstValue("employee_id");
        return long.TryParse(claim, out var empId) ? empId : null;
    }
}
