using System.Globalization;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace HrmsLogin.Pages.Dashboard;

public sealed record WorkspaceTab(string Key, string Label, int ActionCount, bool HasOverdue = false);
public sealed record WorkspaceAttentionStat(string Label, int Count, string Detail, string Module, string Icon, string Tone, string Section);
public sealed record WorkspaceItem(
    string Title,
    string Meta,
    string Status,
    string Module,
    string Icon = "calendar",
    string? Value = null,
    string Section = "overview",
    string? Trend = null,
    string? TrendTone = null,
    int? ProgressPercent = null,
    IReadOnlyList<decimal>? Sparkline = null,
    bool DefaultOverview = false,
    int OverviewPriority = 100);
public sealed record WorkspaceBar(string Label, decimal First, decimal Second = 0);
public sealed record WorkspaceCalendarDayPattern(
    int DayOfWeek,
    bool IsWorkingDay,
    decimal Hours,
    string? ShiftTime);
public sealed record WorkspaceCalendarHoliday(
    string Date,
    string Name,
    bool IsRecurring,
    string? ScopeLabel);
internal sealed record CachedHolidayRow(
    DateTime Date,
    string Name,
    bool IsRecurringYearly,
    long? BranchId,
    string? BranchName,
    string? ApplicableState);
public sealed record WorkspaceCalendarLeave(
    string FromDate,
    string ToDate,
    string LeaveType);
public sealed record WorkspaceCalendarInterview(
    string Date,
    string StartTime,
    string EndTime,
    string Title,
    int RoundNo,
    string? Mode);
public sealed record WorkspaceCalendarData(
    string Today,
    string SourceLabel,
    string? BranchName,
    bool ObservePublicHolidays,
    IReadOnlyList<WorkspaceCalendarDayPattern> WeekPattern,
    IReadOnlyList<WorkspaceCalendarHoliday> Holidays,
    IReadOnlyList<WorkspaceCalendarLeave> ApprovedLeaves,
    IReadOnlyList<WorkspaceCalendarInterview>? BookedInterviews = null,
    string? InterviewsUrl = null);
public sealed record WorkspacePanel(
    string Title,
    string Module,
    IReadOnlyList<WorkspaceItem> Rows,
    IReadOnlyList<WorkspaceBar>? Bars = null,
    bool Paired = false,
    IReadOnlyList<WorkspaceBar>? Movement = null,
    string? MovementModule = null,
    string Section = "overview",
    string ChartType = "bars",
    IReadOnlyList<WorkspaceBar>? TrendSeries = null,
    string? TrendTitle = null,
    bool DefaultOverview = false,
    WorkspaceCalendarData? Calendar = null);

public sealed partial class RoleModel
{
    public string GreetingName { get; private set; } = "";
    public DateOnly? DashboardDate { get; private set; }
    public List<WorkspaceTab> Tabs { get; } = [];
    public WorkspacePanel? CalendarPanel { get; private set; }
    public List<WorkspaceAttentionStat> AttentionStats { get; } = [];
    public List<WorkspacePanel> AttentionPanels { get; } = [];
    public List<WorkspaceItem> Metrics { get; } = [];
    public List<WorkspaceItem> Actions { get; } = [];
    public List<WorkspacePanel> Panels { get; } = [];
    public List<WorkspacePanel> MorePanels { get; } = [];

    private async Task LoadWorkspaceAsync(CancellationToken ct)
    {
        var company = companyContext.CompanyId;
        if (company is not long companyId) return;
        ActiveCompanyId = companyId;
        var today = await companyTime.GetTodayAsync(ct);
        DashboardDate = today;
        var day = today.ToDateTime(TimeOnly.MinValue);
        var horizon = day.AddDays(60);
        var dayStart = new DateTimeOffset(day, TimeSpan.Zero);
        var horizonEnd = new DateTimeOffset(horizon, TimeSpan.Zero);
        var month = new DateOnly(today.Year, today.Month, 1);
        var nextMonth = month.AddMonths(1);
        if (systemParameters is not null)
        {
            try
            {
                var runtime = await systemParameters.GetRuntimeValuesAsync(ct);
                if (!string.IsNullOrWhiteSpace(runtime.DefaultCurrency))
                    CurrencyCode = runtime.DefaultCurrency.Trim().ToUpperInvariant();
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                HttpContext?.RequestServices.GetService<ILogger<RoleModel>>()
                    ?.LogWarning("System parameter lookup failed on dashboard ({ErrorType})", ex.GetType().Name);
            }
        }
        var cacheTtl = Math.Clamp(navigationOptions?.Value.CacheSeconds ?? 60, 0, 300);
        async Task<T> CachedCompanyAsync<T>(string key, Func<Task<T>> loader)
        {
            if (cache is null || cacheTtl <= 0) return await loader();
            var cacheKey = $"hrms:dashboard:company:{companyId}:{key}";
            if (cache.TryGetValue(cacheKey, out T? cached) && cached is not null) return cached;
            var value = await loader();
            cache.Set(cacheKey, value, TimeSpan.FromSeconds(cacheTtl));
            return value;
        }
        var employees = db.Employees.AsNoTracking().Where(e => e.CompanyId == companyId && e.DeletedAt == null);
        var me = await employees.FirstOrDefaultAsync(e => e.Id == EmployeeId, ct);
        GreetingName = me?.PreferredName ?? me?.FullName ?? "";
        if (carouselService is not null)
            CarouselSlides = await carouselService.GetActiveSlidesForUserAsync(companyId, me?.DepartmentId, DateTimeOffset.UtcNow, ct);
        var grants = new Dictionary<string, ModuleAccess?>(StringComparer.OrdinalIgnoreCase);
        async Task<ModuleAccess?> Access(string slug)
        {
            if (!grants.TryGetValue(slug, out var grant))
                grants[slug] = grant = await navigation.GetModuleAccessAsync(User, slug, ct);
            return grant;
        }

        static bool Company(ModuleAccess? grant) => grant?.DataScope is "COMPANY" or "ORGANIZATION";
        void Metric(
            string title,
            string value,
            string meta,
            string module,
            string icon,
            string status = "",
            string section = "overview",
            string? trend = null,
            string? trendTone = null,
            int? progressPercent = null,
            IReadOnlyList<decimal>? sparkline = null,
            int priority = 100) =>
            Metrics.Add(new(title, meta, status, module, icon, value, section, trend, trendTone, progressPercent, sparkline, false, priority));

        var sectionActions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var sectionOverdue = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        void RecordAction(string section, int count, bool overdue = false)
        {
            if (count > 0) sectionActions[section] = sectionActions.GetValueOrDefault(section) + count;
            if (overdue) sectionOverdue[section] = true;
        }
        int totalOverdueItems = 0;
        string? primaryOverdueModule = null;
        void RecordOverdue(int count, string module)
        {
            if (count <= 0) return;
            totalOverdueItems += count;
            primaryOverdueModule ??= module;
        }
        int personalQueueCount = 0;
        string? personalQueueModule = null;
        bool personalQueueHasOverdue = false;
        int companyQueuePendingTotal = 0;
        string? companyQueueModule = null;
        int hrFollowupCount = 0;
        bool hrFollowupOverdue = false;
        int openClearanceTotal = -1;
        int myPendingRequestCount = -1;
        string? myPendingRequestModule = null;
        int myActiveCourseCount = -1;
        int myOverdueCourseCount = 0;
        int myPendingAppraisalActions = 0;
        string? myPrimaryAppraisalModule = null;
        static string Number(int value) => value.ToString("N0");
        static string Date(DateOnly value) => value.ToString("d MMM yyyy");
        string Money(decimal value) => $"{CurrencyCode} {value:N2}";
        static string StageLabel(string workflowState, DateTimeOffset? releasedAt) => workflowState switch
        {
            "GOAL_DRAFT" => "Goal setting",
            "GOALS_PENDING" => "Goals pending approval",
            "SELF_ASSESSMENT" => "Self-assessment",
            "MANAGER_REVIEW" => "Manager review",
            "HR_REVIEW" => "HR review",
            "FINALIZED" => releasedAt.HasValue ? "Released" : "Finalized",
            "RELEASED" => "Released",
            "ACKNOWLEDGED" => "Acknowledged",
            _ => workflowState
        };
        var mine = employees.Where(e => e.Id == (me == null ? 0 : me.Id));
        var team = employees.Where(e => me != null && e.SuperiorId == me.Id && e.IsActive);
        var companyActive = EmployeeDirectoryFilters.ApplyView(employees, "current", today);
        var approvalModules = new Dictionary<string, (string Slug, string Name)>
        {
            [ApprovalProcess.Leave] = ("leave-approval", "Leave"),
            [ApprovalProcess.Claim] = ("claim-approval", "Claims"),
            [ApprovalProcess.Overtime] = ("claim-approval", "Overtime")
        };

        async Task<List<WorkspaceItem>> ApprovalRows(bool companyQueue = false)
        {
            var allowed = new List<string>();
            foreach (var (process, target) in approvalModules)
            {
                var grant = await Access(target.Slug);
                if (companyQueue ? Company(grant) : grant?.CanApprove == true) allowed.Add(process);
            }
            var rows = new List<WorkspaceItem>();
            if (companyQueue)
            {
                var offerQueueAccess = Company(await Access(RecruitmentModuleSlugs.Offers));
                var reqQueueAccess = Company(await Access(RecruitmentModuleSlugs.Requisitions));
                var courseQueueAccess = Company(await Access("courses-training"));
                var exitClearanceAccess = Company(await Access(AssetExitClearanceService.Slug));
                if (allowed.Count > 0)
                {
                    var processKey = string.Join(",", allowed.OrderBy(x => x, StringComparer.Ordinal));
                    var counts = await CachedCompanyAsync($"queues:{processKey}", () =>
                        db.ApprovalFlowRequests.AsNoTracking()
                            .Where(r => r.CompanyId == companyId && r.Status == ApprovalStatuses.Pending && allowed.Contains(r.ProcessCode))
                            .GroupBy(r => r.ProcessCode)
                            .Select(g => new { Process = g.Key, Count = g.Count() })
                            .ToDictionaryAsync(r => r.Process, r => r.Count, ct));
                    rows.AddRange(allowed.Select(p => new WorkspaceItem(approvalModules[p].Name,
                        $"{counts.GetValueOrDefault(p)} pending", counts.GetValueOrDefault(p) > 0 ? "Pending" : "", approvalModules[p].Slug, "clock", Section: "hr")));
                }
                if (offerQueueAccess)
                {
                    var offerCount = await CachedCompanyAsync("queue-offers", () =>
                        db.Set<ApprovalRequest>().AsNoTracking()
                            .CountAsync(r => r.CompanyId == companyId && r.ProcessCode == "JOB_OFFER" && r.Status == "PENDING" && r.DeletedAt == null, ct));
                    rows.Add(new("Recruitment offers", $"{offerCount} pending", offerCount > 0 ? "Pending" : "", RecruitmentModuleSlugs.Offers, "briefcase", Section: "hr"));
                }
                if (reqQueueAccess)
                {
                    var reqCount = await CachedCompanyAsync("queue-requisitions", () =>
                        (from route in db.Set<RequisitionHrRoute>().AsNoTracking()
                         join req in db.Set<JobRequisition>().AsNoTracking() on route.RequisitionId equals req.Id
                         where route.CompanyId == companyId && route.DeletedAt == null && req.DeletedAt == null &&
                             (route.Stage == "PENDING_HR" || route.Stage == "PENDING_MANAGEMENT")
                         select route.Id).CountAsync(ct));
                    rows.Add(new("Job requisitions", $"{reqCount} pending", reqCount > 0 ? "Pending" : "", RecruitmentModuleSlugs.Requisitions, "briefcase", Section: "hr"));
                }
                if (courseQueueAccess)
                {
                    var courseApprovalCount = await CachedCompanyAsync("queue-course-approvals", () =>
                        (from version in db.CourseVersions.AsNoTracking()
                         join course in db.Courses.AsNoTracking() on version.CourseId equals course.Id
                         where course.CompanyId == companyId && course.DeletedAt == null && version.DeletedAt == null && version.Status == "PendingApproval"
                         select version.Id).CountAsync(ct));
                    rows.Add(new("Course approvals", $"{courseApprovalCount} pending", courseApprovalCount > 0 ? "Pending" : "", "courses-training", "layers", Section: "hr"));
                }
                if (exitClearanceAccess)
                {
                    var clearanceCount = await CachedCompanyAsync("queue-asset-clearances", () =>
                        db.Set<AssetExitClearance>().AsNoTracking()
                            .CountAsync(c => c.CompanyId == companyId && c.Status == "OPEN", ct));
                    rows.Add(new("Asset exit clearances", $"{clearanceCount} pending", clearanceCount > 0 ? "Pending" : "", AssetExitClearanceService.Slug, "shield-check", Section: "hr"));
                }
                if (Company(await Access("staff-scorecard")))
                {
                    var hrAppraisalCount = await CachedCompanyAsync("queue-hr-appraisals", () =>
                        (from appraisal in db.Set<Appraisal>().AsNoTracking()
                         join cycle in db.Set<AppraisalCycle>().AsNoTracking() on appraisal.AppraisalCycleId equals cycle.Id
                         where cycle.CompanyId == companyId && cycle.DeletedAt == null && cycle.IsActive && cycle.WorkflowVersion == 2 &&
                             appraisal.DeletedAt == null && appraisal.WorkflowVersion != 1 && appraisal.WorkflowState == "HR_REVIEW"
                         select appraisal.Id).CountAsync(ct));
                    rows.Add(new("HR appraisal reviews", $"{hrAppraisalCount} pending", hrAppraisalCount > 0 ? "Pending" : "", "staff-scorecard", "check", Section: "hr"));
                }
                if (await Access("compensation-reviews") is { CanViewSensitive: true } compCompany && Company(compCompany) &&
                    compensationReviews is not null && await compensationReviews.ReadyAsync(ct))
                {
                    var compCount = await CachedCompanyAsync("queue-comp-reviews", () =>
                        db.Set<CompensationReview>().AsNoTracking()
                            .CountAsync(r => r.CompanyId == companyId && r.Status == "Submitted", ct));
                    rows.Add(new("Compensation reviews", $"{compCount} pending", compCount > 0 ? "Pending" : "", "compensation-reviews", "briefcase", Section: "hr"));
                }
                return rows;
            }
            if (allowed.Count > 0)
            {
                var account = await approvals.GetContextAsync(UserId, ct, companyId);
                var inbox = await approvals.GetInboxAsync(companyId, account, ct,
                    approvalModules.Keys.Append(ApprovalProcess.Bonus).Except(allowed).ToArray());
                rows.AddRange(inbox.Where(item => allowed.Contains(item.Request.ProcessCode))
                    .OrderBy(item => item.Request.SubmittedAt).ThenBy(item => item.Request.Id)
                    .Select(item =>
                    {
                        var days = Math.Max(0, (day - item.Request.SubmittedAt.Date).Days);
                        var status = days switch { 0 => "Submitted today", 1 => "1 day waiting", _ => $"{days} days waiting" };
                        var detail = System.Text.RegularExpressions.Regex.Replace(item.Request.Summary, @"\b\d{1,2}/\d{1,2}/\d{4}\b",
                            match => DateOnly.TryParseExact(match.Value, ["d/M/yyyy", "dd/MM/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                                ? Date(date) : match.Value);
                        return new WorkspaceItem(item.ApplicantName, detail, status, approvalModules[item.Request.ProcessCode].Slug, "clock", Section: "my-team");
                    }));
            }
            if ((await Access(RecruitmentModuleSlugs.Offers))?.CanApprove == true)
            {
                var offerTasks = await (from task in db.Set<ApprovalTask>().AsNoTracking()
                                        join req in db.Set<ApprovalRequest>().AsNoTracking() on task.ApprovalRequestId equals req.Id
                                        join offer in db.Set<JobOffer>().AsNoTracking() on req.EntityId equals offer.Id
                                        where req.CompanyId == companyId && req.ProcessCode == "JOB_OFFER" &&
                                            req.Status == "PENDING" && req.DeletedAt == null &&
                                            task.DeletedAt == null && task.Status == "PENDING" &&
                                            task.AssignedUserId == UserId && offer.DeletedAt == null
                                        orderby req.SubmittedAt, task.Id
                                        select new { offer.OfferNo, task.StepName, req.SubmittedAt })
                    .Take(5).ToListAsync(ct);
                rows.AddRange(offerTasks.Select(o =>
                {
                    var days = Math.Max(0, (day - o.SubmittedAt.Date).Days);
                    var status = days switch { 0 => "Submitted today", 1 => "1 day waiting", _ => $"{days} days waiting" };
                    return new WorkspaceItem(o.OfferNo,
                        string.IsNullOrWhiteSpace(o.StepName) ? "Recruitment offer approval" : o.StepName,
                        status, RecruitmentModuleSlugs.Offers, "briefcase", Section: "my-team");
                }));
            }
            if (await Access(RecruitmentModuleSlugs.Requisitions) is { } reqAccess)
            {
                var reqTasks = await (from route in db.Set<RequisitionHrRoute>().AsNoTracking()
                                      join req in db.Set<JobRequisition>().AsNoTracking() on route.RequisitionId equals req.Id
                                      where route.CompanyId == companyId && route.DeletedAt == null && req.DeletedAt == null &&
                                          req.CreatedBy != UserId &&
                                          ((route.Stage == "PENDING_HR" && route.ReviewerUserId == UserId) ||
                                           (route.Stage == "PENDING_MANAGEMENT" && reqAccess.CanApprove && route.ManagementUserId == UserId && route.ReviewedBy != UserId))
                                      orderby req.CreatedAt, req.Id
                                      select new { req.RequisitionNo, route.Stage, req.CreatedAt })
                    .Take(5).ToListAsync(ct);
                rows.AddRange(reqTasks.Select(r =>
                {
                    var days = Math.Max(0, (day - r.CreatedAt.Date).Days);
                    var status = days switch { 0 => "Submitted today", 1 => "1 day waiting", _ => $"{days} days waiting" };
                    var stageText = r.Stage == "PENDING_HR" ? "HR requisition review" : "Management requisition approval";
                    return new WorkspaceItem(r.RequisitionNo, stageText, status, RecruitmentModuleSlugs.Requisitions, "briefcase", Section: "my-team");
                }));
            }
            if ((await Access("courses-training"))?.CanApprove == true)
            {
                var pendingCourses = await (from version in db.CourseVersions.AsNoTracking()
                                            join course in db.Courses.AsNoTracking() on version.CourseId equals course.Id
                                            where course.CompanyId == companyId && course.DeletedAt == null &&
                                                version.DeletedAt == null && version.Status == "PendingApproval"
                                            orderby version.Id descending
                                            select new { version.Title, CourseTitle = course.Title, version.VersionNo })
                    .Take(5).ToListAsync(ct);
                rows.AddRange(pendingCourses.Select(c => new WorkspaceItem(
                    string.IsNullOrWhiteSpace(c.Title) ? c.CourseTitle : c.Title,
                    $"Course version v{c.VersionNo}",
                    "Pending",
                    "courses-training",
                    "layers",
                    Section: "my-team")));
            }
            if (me is not null && feedbackService is not null)
            {
                var feedbackKinds = new List<string>();
                if (await Access("assigned-peer-reviews") is not null) feedbackKinds.Add("PEER");
                if (await Access("assigned-360-reviews") is not null) feedbackKinds.Add("360");
                if (feedbackKinds.Count > 0 && await feedbackService.Ready(ct))
                {
                    var pendingFeedback = await (from assignment in db.Set<FeedbackAssignment>().AsNoTracking()
                                                 join round in db.Set<FeedbackRound>().AsNoTracking() on assignment.RoundId equals round.Id
                                                 join subject in employees on assignment.EmployeeId equals subject.Id
                                                 where round.CompanyId == companyId && round.State == "OPEN" &&
                                                     feedbackKinds.Contains(round.Kind) &&
                                                     assignment.ReviewerId == me.Id && assignment.SubmittedAt == null
                                                 orderby round.DueDate, assignment.Id
                                                 select new { round.Name, round.Kind, round.DueDate, Subject = subject.FullName })
                        .Take(5).ToListAsync(ct);
                    rows.AddRange(pendingFeedback.Select(f => new WorkspaceItem(
                        f.Subject ?? f.Name,
                        $"{f.Name} · Due {Date(f.DueDate)}",
                        f.DueDate < today ? "Overdue" : "Pending",
                        f.Kind == "PEER" ? "assigned-peer-reviews" : "assigned-360-reviews",
                        "check",
                        Section: "my-team")));
                }
            }
            if (await Access("compensation-reviews") is { CanApprove: true, CanViewSensitive: true } compApprove && Company(compApprove) &&
                compensationReviews is not null && await compensationReviews.ReadyAsync(ct))
            {
                var pendingComps = await (from review in db.Set<CompensationReview>().AsNoTracking()
                                          join emp in employees on review.EmployeeId equals emp.Id
                                          where review.CompanyId == companyId && review.Status == "Submitted" && review.CreatedBy != UserId
                                          orderby review.EffectiveDate, review.Id
                                          select new { emp.FullName, review.PayPeriod, review.EffectiveDate })
                    .Take(5).ToListAsync(ct);
                rows.AddRange(pendingComps.Select(c => new WorkspaceItem(
                    c.FullName ?? "",
                    $"Compensation · {c.PayPeriod} · {Date(c.EffectiveDate)}",
                    "Pending",
                    "compensation-reviews",
                    "briefcase",
                    Section: "my-team")));
            }
            return rows.OrderBy(r => r.Status == "Overdue" ? 0 : 1).ToList();
        }

        async Task<List<(DateOnly Due, WorkspaceItem Row)>> Appraisals(string module, IQueryable<Employee> scope, string section)
        {
            var ids = scope.Select(e => e.Id);
            var tasks = await db.Set<AppraisalTask>().AsNoTracking()
                .Where(t => t.CompanyId == companyId && ids.Contains(t.EmployeeId) &&
                    t.Status != "CANCELLED" && t.Status != "COMPLETED" && t.FirstSubmittedAt == null)
                .OrderBy(t => t.DueDate).Take(5).Select(t => new { t.Title, t.DueDate }).ToListAsync(ct);
            return tasks.Select(t => (t.DueDate, new WorkspaceItem(t.Title, Date(t.DueDate),
                t.DueDate < today ? "Overdue" : "Pending", module, "check", Section: section))).ToList();
        }

        {
            var queue = await ApprovalRows();
            string? queueModule = queue.FirstOrDefault()?.Module;
            if (queueModule is null)
            {
                foreach (var target in approvalModules.Values)
                    if ((await Access(target.Slug))?.CanApprove == true) { queueModule = target.Slug; break; }
                if (queueModule is null && (await Access(RecruitmentModuleSlugs.Offers))?.CanApprove == true)
                    queueModule = RecruitmentModuleSlugs.Offers;
                if (queueModule is null && (await Access(RecruitmentModuleSlugs.Requisitions))?.CanApprove == true)
                    queueModule = RecruitmentModuleSlugs.Requisitions;
                if (queueModule is null && (await Access("courses-training"))?.CanApprove == true)
                    queueModule = "courses-training";
                if (queueModule is null && (await Access("assigned-peer-reviews") ?? await Access("assigned-360-reviews")) is not null)
                    queueModule = await Access("assigned-peer-reviews") is not null ? "assigned-peer-reviews" : "assigned-360-reviews";
                if (queueModule is null && await Access("compensation-reviews") is { CanApprove: true, CanViewSensitive: true } compFallback && Company(compFallback))
                    queueModule = "compensation-reviews";
            }
            if (queueModule is not null)
            {
                var queueOverdue = queue.Count(q => q.Status == "Overdue");
                personalQueueCount = queue.Count;
                personalQueueModule = queueModule;
                personalQueueHasOverdue = queueOverdue > 0;
                RecordAction("my-team", queue.Count, queueOverdue > 0);
                RecordOverdue(queueOverdue, queue.FirstOrDefault(q => q.Status == "Overdue")?.Module ?? queueModule);
                Metric("Approvals waiting for me", Number(queue.Count), queue.FirstOrDefault()?.Status ?? "No approvals waiting", queueModule, "clock",
                    queueOverdue > 0 ? "Overdue" : queue.Count > 0 ? "Pending" : "", "my-team", priority: queue.Count > 0 ? 10 : 45);
                AttentionPanels.Add(new("My approval queue", queueModule, queue.Take(5).ToArray(), Section: "my-team"));
            }
        }

        if (me is not null)
        {
            var recent = new List<(DateTime Date, int Id, WorkspaceItem Row)>();
            var upcoming = new List<(DateTime Date, WorkspaceItem Row)>();
            var pending = 0;
            string? pendingModule = null;
            foreach (var (module, label, icon) in new[] { ("my-leave", "Apply for leave", "calendar"), ("my-claims", "Submit a claim", "edit"), ("overtime-claim", "Submit overtime", "clock") })
            {
                if (await Access(module) is not { } grant) continue;
                pendingModule ??= module;
                if (grant.CanCreate) Actions.Add(new(label, "", "", module, icon, Section: "my-space"));
                IQueryable<RequestRow> query = module switch
                {
                    "my-leave" => db.LeaveApplications.AsNoTracking().Where(x => x.UserId == UserId.ToString() &&
                        (x.CompanyId == companyId || x.CompanyId == null)).Select(x => new RequestRow { Id = x.Id, Title = x.LeaveType, Submitted = x.SubmittedAt, Status = x.Status }),
                    "my-claims" => db.ClaimApplications.AsNoTracking().Where(x => x.UserId == UserId && x.EmployeeId == me.Id)
                        .Select(x => new RequestRow { Id = x.Id, Title = x.ClaimType, Submitted = x.SubmittedAt, Status = x.Status }),
                    _ => db.EmployeeOvertimePay.AsNoTracking().Where(x => x.EmployeeID == me.Id)
                        .Select(x => new RequestRow { Id = x.EmployeeOvertimeID, Title = "Overtime", Submitted = x.CreatedAt, Status = x.Status })
                };
                pending += await query.CountAsync(r => r.Status == "Pending", ct);
                var requests = await query.OrderByDescending(r => r.Submitted).ThenByDescending(r => r.Id).Take(5).ToListAsync(ct);
                var process = module == "my-leave" ? ApprovalProcess.Leave : module == "my-claims" ? ApprovalProcess.Claim : ApprovalProcess.Overtime;
                var ids = requests.Select(r => (long)r.Id).ToArray();
                var chains = await db.ApprovalFlowRequests.AsNoTracking().Include(r => r.Steps)
                    .Where(r => r.CompanyId == companyId && r.ApplicantUserId == UserId && r.ProcessCode == process && ids.Contains(r.EntityId))
                    .OrderByDescending(r => r.Id).ToListAsync(ct);
                foreach (var request in requests)
                {
                    var chain = chains.FirstOrDefault(r => r.EntityId == request.Id && r.Status == ApprovalStatuses.Pending);
                    var step = chain?.Steps.FirstOrDefault(s => s.LevelOrder == chain.CurrentLevel && s.Status == ApprovalStatuses.Pending);
                    var metadata = request.Submitted.ToString("d MMM yyyy");
                    if (request.Status == "Pending" && !string.IsNullOrWhiteSpace(step?.AssignedLabel)) metadata += " · " + step.AssignedLabel;
                    recent.Add((request.Submitted, request.Id, new(request.Title, metadata, request.Status ?? "", module, icon, Section: "my-space")));
                }
            }
            if (await Access("my-leave") is not null)
            {
                var period = await years.GetPeriodAsync(companyId, day, ct);
                var leaveBalances = await (from balance in db.LeaveBalances.AsNoTracking()
                                           join type in db.LeaveTypes.AsNoTracking() on balance.LeaveTypeID equals type.LeaveTypeID
                                           where balance.EmployeeID == me.Id && balance.Year == period.Label &&
                                               type.CompanyId == companyId && type.IsActive
                                           select new { type.Name, type.IsPaid, Remaining = (decimal)(balance.TotalDays - balance.UsedDays) })
                    .ToListAsync(ct);
                var annual = leaveBalances.FirstOrDefault(x => string.Equals(x.Name, "Annual Leave", StringComparison.OrdinalIgnoreCase))?.Remaining
                    ?? leaveBalances.Where(x => x.IsPaid)
                        .OrderByDescending(x => x.Name.Contains("Annual", StringComparison.OrdinalIgnoreCase))
                        .ThenByDescending(x => x.Remaining)
                        .Select(x => (decimal?)x.Remaining)
                        .FirstOrDefault();
                Metric("Annual leave available", annual is decimal amount ? Math.Max(0, amount).ToString("0.##") : "—", $"Leave year {period.Label}", "my-leave", "calendar", "", "my-space", priority: 40);
                var approved = await db.LeaveApplications.AsNoTracking().Where(x => x.UserId == UserId.ToString() &&
                    (x.CompanyId == companyId || x.CompanyId == null) && x.Status == "Approved" && x.ToDate >= day && x.FromDate <= horizon)
                    .OrderBy(x => x.FromDate).Take(5).ToListAsync(ct);
                upcoming.AddRange(approved.Select(x => (x.FromDate < day ? day : x.FromDate, new WorkspaceItem(x.LeaveType,
                    x.FromDate < day ? $"Through {x.ToDate:d MMM yyyy}" : $"Starts {x.FromDate:d MMM yyyy}",
                    "Approved", "my-leave", Section: "my-space"))));
            }
            if (pendingModule is not null)
            {
                myPendingRequestCount = pending;
                myPendingRequestModule = pendingModule;
                RecordAction("my-space", pending);
                Metric("My pending requests", Number(pending), $"{recent.Select(x => x.Row.Module).Distinct().Count()} request types with recent activity", pendingModule, "clock", pending > 0 ? "Pending" : "", "my-space", priority: 41);
                Panels.Add(new("My requests", pendingModule, recent.OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).Take(5).Select(x => x.Row).ToArray(), Section: "my-space"));
            }
            if (await Access("my-payslip") is { } payslipAccess)
            {
                Actions.Add(new("View payslip", "", "", "my-payslip", "download", Section: "my-space"));
                var pay = await (from p in db.Payslips.AsNoTracking()
                                 join r in db.PayrollRuns.AsNoTracking() on p.PayrollRunID equals r.PayrollRunID
                                 where p.EmployeeID == me.Id && r.CompanyId == companyId &&
                                     (r.Status == "Approved" || r.Status == "Paid" || r.Status == "Bank File Sent" || r.Status == "Bank File Generated")
                                 orderby r.PayDate descending, r.PayrollRunID descending
                                 select new { NetPay = payslipAccess.CanViewSensitive ? (decimal?)p.NetPay : null, r.PayPeriod }).FirstOrDefaultAsync(ct);
                Metric("Latest payslip", pay?.NetPay is decimal netPay ? Money(netPay) : "—", pay?.PayPeriod ?? "No payslip available", "my-payslip", "download", "", "my-space", priority: 42);
            }
            if (await Access("company-calendar") is not null)
            {
                var upcomingCompanyState = await CachedCompanyAsync("company-state", async () =>
                    (await db.Companies.AsNoTracking()
                        .Where(c => c.Id == companyId)
                        .Select(c => c.State)
                        .FirstOrDefaultAsync(ct))?.Trim() ?? "");
                var allCompanyHolidays = await CachedCompanyAsync("public-holidays", async () =>
                    await db.PublicHolidays.AsNoTracking()
                        .Where(h => h.CompanyId == companyId)
                        .OrderBy(h => h.Date)
                        .Select(h => new CachedHolidayRow(h.Date, h.Name, h.IsRecurringYearly, h.BranchId, h.Branch != null ? h.Branch.SiteName : null, h.ApplicableState))
                        .ToListAsync(ct));
                var holidays = allCompanyHolidays
                    .Where(h =>
                        (h.BranchId == null || h.BranchId == me.BranchId) &&
                        (h.IsRecurringYearly || h.Date >= day) &&
                        (string.IsNullOrWhiteSpace(h.ApplicableState) ||
                         string.Equals(h.ApplicableState, "ALL", StringComparison.OrdinalIgnoreCase) ||
                         (!string.IsNullOrWhiteSpace(upcomingCompanyState) &&
                          string.Equals(h.ApplicableState, upcomingCompanyState, StringComparison.OrdinalIgnoreCase))));
                foreach (var holiday in holidays)
                {
                    var date = holiday.Date;
                    if (holiday.IsRecurringYearly)
                    {
                        date = new DateTime(day.Year, date.Month, 1).AddDays(Math.Min(date.Day, DateTime.DaysInMonth(day.Year, date.Month)) - 1);
                        if (date < day) date = date.AddYears(1);
                    }
                    upcoming.Add((date, new(holiday.Name.Length > 0 ? char.ToUpper(holiday.Name[0]) + holiday.Name[1..] : holiday.Name, date.ToString("d MMM yyyy"), "Holiday", "company-calendar", Section: "my-space")));
                }
            }
            if (await Access(AppraisalTaskService.PersonalSlug) is not null)
                upcoming.AddRange((await Appraisals(AppraisalTaskService.PersonalSlug, mine, "my-space")).Select(x =>
                    (x.Due.ToDateTime(TimeOnly.MinValue), x.Row)));
            var comingUp = upcoming
                .Where(x => x.Row.Status == "Overdue" || (x.Date >= day && x.Date <= horizon))
                .OrderBy(x => x.Date).Take(5).Select(x => x.Row).ToArray();
            var upcomingModule = comingUp.FirstOrDefault()?.Module;
            if (upcomingModule is null)
                foreach (var module in new[] { "my-leave", "company-calendar", AppraisalTaskService.PersonalSlug })
                    if (await Access(module) is not null) { upcomingModule = module; break; }
            if (upcomingModule is not null)
                Panels.Add(new("Coming up", upcomingModule, comingUp, Section: "my-space"));

            if (await Access("my-training") is not null)
            {
                Actions.Add(new("View my training", "", "", "my-training", "layers", Section: "my-space"));
                var myCourses = await (from enr in db.CourseEnrollments.AsNoTracking()
                                       join course in db.Courses.AsNoTracking() on enr.CourseId equals course.Id
                                       where enr.CompanyId == companyId && enr.EmployeeId == me.Id &&
                                           enr.DeletedAt == null && !enr.RemovedByHr && course.DeletedAt == null
                                       select new { course.Title, enr.Status, enr.ProgressPercentage, enr.DueDate })
                    .ToListAsync(ct);
                var openCourses = myCourses.Where(x => !string.Equals(x.Status, "Completed", StringComparison.OrdinalIgnoreCase)).ToList();
                var overdueCourses = openCourses.Count(x => x.DueDate.HasValue && x.DueDate.Value < dayStart);
                myActiveCourseCount = openCourses.Count;
                myOverdueCourseCount = overdueCourses;
                RecordAction("my-space", overdueCourses, overdueCourses > 0);
                RecordOverdue(overdueCourses, "my-training");
                Metric("Active courses", Number(openCourses.Count), overdueCourses > 0 ? $"{overdueCourses} overdue" : "Assigned to you", "my-training", "layers", overdueCourses > 0 ? "Overdue" : "", "my-space", priority: overdueCourses > 0 ? 28 : 43);

                var expiringCerts = await (from cert in db.CourseCertificates.AsNoTracking()
                                           join course in db.Courses.AsNoTracking() on cert.CourseId equals course.Id
                                           where cert.EmployeeId == me.Id && cert.DeletedAt == null && cert.SupersededAt == null &&
                                               cert.ExpiryDate != null && cert.ExpiryDate >= dayStart && cert.ExpiryDate <= horizonEnd &&
                                               course.CompanyId == companyId && course.DeletedAt == null
                                           orderby cert.ExpiryDate
                                           select new { course.Title, Expiry = cert.ExpiryDate!.Value })
                    .Take(3).ToListAsync(ct);

                var trainingRows = openCourses
                    .OrderBy(x => x.DueDate.HasValue && x.DueDate.Value < dayStart ? 0 : 1)
                    .ThenBy(x => x.DueDate ?? DateTimeOffset.MaxValue)
                    .Take(5)
                    .Select(x =>
                    {
                        var isOverdue = x.DueDate.HasValue && x.DueDate.Value < dayStart;
                        var meta = x.DueDate.HasValue
                            ? $"{x.ProgressPercentage:0}% · Due {Date(DateOnly.FromDateTime(x.DueDate.Value.Date))}"
                            : $"{x.ProgressPercentage:0}% complete";
                        return new WorkspaceItem(x.Title, meta, isOverdue ? "Overdue" : x.ProgressPercentage > 0 ? "In progress" : "Pending", "my-training", "layers", Section: "my-space");
                    })
                    .Concat(expiringCerts.Select(c => new WorkspaceItem(
                        c.Title,
                        $"Certificate expires {Date(DateOnly.FromDateTime(c.Expiry.Date))}",
                        "Expiring",
                        "my-training",
                        "shield-check",
                        Section: "my-space")))
                    .Take(5)
                    .ToArray();
                Panels.Add(new("My training", "my-training", trainingRows, Section: "my-space"));
            }

            if (await Access("my-assets") is not null)
            {
                var myAssets = await (from assignment in db.Set<AssetAssignment>().AsNoTracking()
                                      join asset in db.Set<CompanyAsset>().AsNoTracking() on assignment.AssetId equals asset.Id
                                      where assignment.EmployeeId == me.Id && assignment.ReturnDate == null &&
                                          asset.CompanyId == companyId && asset.DeletedAt == null
                                      orderby assignment.ExpectedReturnDate == null, assignment.ExpectedReturnDate, assignment.AssignedDate descending
                                      select new { asset.Code, asset.Name, assignment.AssignedDate, assignment.ExpectedReturnDate })
                    .ToListAsync(ct);
                Metric("My assigned assets", Number(myAssets.Count), myAssets.Count == 0 ? "No active custody items" : $"{myAssets.Count} items in custody", "my-assets", "layers", "", "my-space");
                Panels.Add(new("My assigned assets", "my-assets", myAssets.Take(5).Select(a =>
                {
                    var dueSoonOrLate = a.ExpectedReturnDate.HasValue && a.ExpectedReturnDate.Value < today;
                    var meta = a.ExpectedReturnDate is { } due
                        ? $"{a.Code} · Return due {Date(due)}"
                        : $"{a.Code} · Issued {Date(a.AssignedDate)}";
                    return new WorkspaceItem(a.Name, meta, dueSoonOrLate ? "Overdue" : "Assigned", "my-assets", "layers", Section: "my-space");
                }).ToArray(), Section: "my-space"));
            }

            var myScorecardAccess = await Access("my-scorecard") is not null;
            var myAppraisalAccess = await Access("my-appraisal") is not null;
            var selfAssessmentAccess = await Access("self-assessment") is not null;
            var myTasksAccess = await Access(AppraisalTaskService.PersonalSlug) is not null;
            var myPeerFeedbackAccess = await Access("assigned-peer-reviews") is not null;
            var my360FeedbackAccess = await Access("assigned-360-reviews") is not null;
            if (myScorecardAccess || myAppraisalAccess || selfAssessmentAccess || myTasksAccess || myPeerFeedbackAccess || my360FeedbackAccess)
            {
                var myAppraisals = await (from appraisal in db.Set<Appraisal>().AsNoTracking()
                                          join cycle in db.Set<AppraisalCycle>().AsNoTracking() on appraisal.AppraisalCycleId equals cycle.Id
                                          where cycle.CompanyId == companyId && cycle.DeletedAt == null && cycle.IsActive && cycle.WorkflowVersion == 2 &&
                                              appraisal.EmployeeId == me.Id && appraisal.DeletedAt == null && appraisal.WorkflowVersion != 1 &&
                                              appraisal.WorkflowState != "CANCELLED" && appraisal.WorkflowState != "HISTORICAL"
                                          orderby cycle.WorkflowState == "OPEN" descending, cycle.PeriodStart descending, appraisal.Id descending
                                          select new
                                          {
                                              appraisal.AppraisalCycleId,
                                              cycle.CycleName,
                                              appraisal.WorkflowState,
                                              appraisal.ReleasedAt,
                                              appraisal.AcknowledgedAt,
                                              cycle.GoalsDue,
                                              cycle.SelfDue,
                                              cycle.ManagerDue,
                                              cycle.FinalizationDue
                                          })
                    .Take(5).ToListAsync(ct);

                var hasActiveCompanyCycle = await CachedCompanyAsync("has-active-appraisal-cycle", () =>
                    db.Set<AppraisalCycle>().AsNoTracking()
                        .AnyAsync(c => c.CompanyId == companyId && c.DeletedAt == null && c.IsActive && c.WorkflowVersion == 2, ct));

                var latestAppraisal = myAppraisals.FirstOrDefault();
                decimal? myAvgKpi = null;
                int myKpiTotal = 0;
                int myKpiMeasured = 0;
                if (myScorecardAccess || latestAppraisal is not null)
                {
                    var goalQuery = from goal in db.Set<AppraisalGoal>().AsNoTracking()
                                    join version in db.Set<AppraisalGoalVersion>().AsNoTracking() on goal.PublishedVersionId equals version.Id
                                    where goal.CompanyId == companyId && goal.OwnerEmployeeId == me.Id && goal.Kind == "EMPLOYEE" &&
                                        goal.DeletedAt == null && goal.ArchivedAt == null && version.IsPublished && version.DeletedAt == null
                                    select new { goal.CycleId, goal.ProgressActual, version.Direction, version.Target };
                    if (latestAppraisal is not null)
                        goalQuery = goalQuery.Where(g => g.CycleId == latestAppraisal.AppraisalCycleId);
                    var myGoals = await goalQuery.ToListAsync(ct);
                    myKpiTotal = myGoals.Count;
                    var attainments = myGoals
                        .Select(g => AppraisalScoring.KpiAttainment(g.ProgressActual, g.Direction, g.Target))
                        .Where(a => a.HasValue)
                        .Select(a => a!.Value)
                        .ToList();
                    myKpiMeasured = attainments.Count;
                    if (myKpiMeasured > 0)
                        myAvgKpi = Math.Round(attainments.Average(), 0, MidpointRounding.AwayFromZero);
                }

                var myOpenTasks = myTasksAccess
                    ? await Appraisals(AppraisalTaskService.PersonalSlug, mine, "my-space")
                    : [];

                var myOpenFeedback = new List<WorkspaceItem>();
                if ((myPeerFeedbackAccess || my360FeedbackAccess) && feedbackService is not null && await feedbackService.Ready(ct))
                {
                    var fbKinds = new List<string>();
                    if (myPeerFeedbackAccess) fbKinds.Add("PEER");
                    if (my360FeedbackAccess) fbKinds.Add("360");
                    var fbItems = await (from assignment in db.Set<FeedbackAssignment>().AsNoTracking()
                                         join round in db.Set<FeedbackRound>().AsNoTracking() on assignment.RoundId equals round.Id
                                         join subject in employees on assignment.EmployeeId equals subject.Id
                                         where round.CompanyId == companyId && round.State == "OPEN" &&
                                             fbKinds.Contains(round.Kind) &&
                                             assignment.ReviewerId == me.Id && assignment.SubmittedAt == null
                                         orderby round.DueDate, assignment.Id
                                         select new { round.Name, round.Kind, round.DueDate, Subject = subject.FullName })
                        .Take(5).ToListAsync(ct);
                    myOpenFeedback.AddRange(fbItems.Select(f => new WorkspaceItem(
                        f.Subject ?? f.Name,
                        $"{f.Name} · Due {Date(f.DueDate)}",
                        f.DueDate < today ? "Overdue" : "Pending",
                        f.Kind == "PEER" ? "assigned-peer-reviews" : "assigned-360-reviews",
                        "check",
                        Section: "my-space")));
                }

                var selfDueAppraisal = myAppraisals.FirstOrDefault(a => a.WorkflowState == "SELF_ASSESSMENT");
                var primaryAppraisalModule = selfDueAppraisal is not null && selfAssessmentAccess
                    ? "self-assessment"
                    : myAppraisalAccess ? "my-appraisal"
                    : myScorecardAccess ? "my-scorecard"
                    : selfAssessmentAccess ? "self-assessment"
                    : myTasksAccess ? AppraisalTaskService.PersonalSlug
                    : my360FeedbackAccess ? "assigned-360-reviews"
                    : "assigned-peer-reviews";

                var myKpiRows = new List<WorkspaceItem>();
                bool hasOverdueKpiItem = false;
                bool needsPersonalAction = false;
                foreach (var a in myAppraisals.Take(3))
                {
                    DateOnly? stageDue = a.WorkflowState switch
                    {
                        "GOAL_DRAFT" or "GOALS_PENDING" => a.GoalsDue,
                        "SELF_ASSESSMENT" => a.SelfDue,
                        "MANAGER_REVIEW" => a.ManagerDue,
                        "HR_REVIEW" => a.FinalizationDue,
                        _ => null
                    };
                    var stageName = StageLabel(a.WorkflowState, a.ReleasedAt);
                    var myTurn = a.WorkflowState is "GOAL_DRAFT" or "SELF_ASSESSMENT" ||
                        ((a.WorkflowState == "RELEASED" || (a.WorkflowState == "FINALIZED" && a.ReleasedAt.HasValue)) && !a.AcknowledgedAt.HasValue);
                    var overdueStage = myTurn && stageDue.HasValue && stageDue.Value < today;
                    if (overdueStage) hasOverdueKpiItem = true;
                    if (myTurn) needsPersonalAction = true;
                    var rowMod = a.WorkflowState == "SELF_ASSESSMENT" && selfAssessmentAccess
                        ? "self-assessment"
                        : myAppraisalAccess ? "my-appraisal"
                        : myScorecardAccess ? "my-scorecard"
                        : primaryAppraisalModule;
                    var meta = stageDue.HasValue ? $"{stageName} · Due {Date(stageDue.Value)}" : stageName;
                    var status = overdueStage ? "Overdue" : myTurn ? "Pending" : a.WorkflowState == "ACKNOWLEDGED" ? "Acknowledged" : "Info";
                    myKpiRows.Add(new(a.CycleName, meta, status, rowMod, "check", Section: "my-space"));
                }
                if (myKpiTotal > 0 && myScorecardAccess)
                {
                    myKpiRows.Add(new("KPI scorecard progress",
                        myKpiMeasured > 0 ? $"{myKpiMeasured} of {myKpiTotal} measured · {myAvgKpi:0}% avg" : $"{myKpiTotal} active KPIs",
                        "Info", "my-scorecard", "layers", Section: "my-space"));
                }
                foreach (var fb in myOpenFeedback)
                {
                    if (fb.Status == "Overdue") hasOverdueKpiItem = true;
                    needsPersonalAction = true;
                    myKpiRows.Add(fb);
                }
                foreach (var t in myOpenTasks)
                {
                    if (t.Row.Status == "Overdue") hasOverdueKpiItem = true;
                    needsPersonalAction = true;
                    myKpiRows.Add(t.Row);
                }

                var myKpiValue = myAvgKpi.HasValue
                    ? $"{myAvgKpi.Value:0}%"
                    : latestAppraisal is not null
                        ? StageLabel(latestAppraisal.WorkflowState, latestAppraisal.ReleasedAt)
                        : myOpenTasks.Count + myOpenFeedback.Count > 0
                            ? Number(myOpenTasks.Count + myOpenFeedback.Count)
                            : "—";
                var myKpiMeta = selfDueAppraisal is not null
                    ? "Self-assessment due"
                    : latestAppraisal is not null && (latestAppraisal.WorkflowState == "RELEASED" || (latestAppraisal.WorkflowState == "FINALIZED" && latestAppraisal.ReleasedAt.HasValue)) && !latestAppraisal.AcknowledgedAt.HasValue
                        ? "Ready to acknowledge"
                        : myOpenFeedback.Count > 0
                            ? $"{myOpenFeedback.Count} feedback reviews due"
                            : myOpenTasks.Count > 0
                                ? $"{myOpenTasks.Count} open appraisal tasks"
                                : latestAppraisal?.CycleName ?? (hasActiveCompanyCycle ? "No appraisal assigned to you" : "No active appraisal cycle");
                var myKpiTone = hasOverdueKpiItem
                    ? "Overdue"
                    : needsPersonalAction
                        ? "Pending"
                        : latestAppraisal?.WorkflowState == "ACKNOWLEDGED" ? "Acknowledged" : "";

                var myPersonalActionCount = myOpenFeedback.Count + myOpenTasks.Count + (selfDueAppraisal is not null ? 1 : 0);
                myPendingAppraisalActions = myPersonalActionCount;
                myPrimaryAppraisalModule = primaryAppraisalModule;
                RecordAction("my-space", myPersonalActionCount, hasOverdueKpiItem);
                var myOverdueTotal = myOpenFeedback.Count(f => f.Status == "Overdue") + myOpenTasks.Count(t => t.Row.Status == "Overdue");
                RecordOverdue(myOverdueTotal, primaryAppraisalModule);

                Metric("My appraisal & KPI", myKpiValue, myKpiMeta, primaryAppraisalModule, "check", myKpiTone, "my-space",
                    progressPercent: myAvgKpi.HasValue ? (int)Math.Clamp(myAvgKpi.Value, 0, 100) : null,
                    priority: needsPersonalAction ? 29 : 44);
                Panels.Add(new("My KPI & appraisal", primaryAppraisalModule, myKpiRows.Take(5).ToArray(), Section: "my-space"));
            }
        }

        if (me is not null)
        {
            if (await Access("team-leave") is not null)
            {
                var coverage = await LeaveCoverage.ReadAsync(db, calendar, companyId, team, (date, leave) => new { date, leave.Id, leave.UserId, leave.EmployeeName, leave.FromDate, leave.ToDate }, ct);
                var away = coverage.Where(x => x.date.Date == day).Select(x => x.UserId).Distinct().Count();
                Metric("Team members on leave today", $"{away} of {await team.CountAsync(ct)}", "Direct reports", "team-leave", "users", "", "my-team", priority: 30);
                Panels.Add(new("Team availability", "team-leave", coverage.Where(x => x.date >= day).DistinctBy(x => x.Id)
                    .OrderBy(x => x.date).Take(5).Select(x => new WorkspaceItem(x.EmployeeName,
                        $"{x.FromDate:d MMM yyyy} – {x.ToDate:d MMM yyyy}", x.date == day ? "Away today" : "Approved", "team-leave", Section: "my-team")).ToArray(), Section: "my-team"));
            }
            var followups = new List<(DateOnly Due, WorkspaceItem Row)>();
            if (await Access("team-employee-list") is not null)
            {
                var due = team.Where(e => e.EmploymentStatus!.ValueCode == "PROBATION" &&
                    e.ProbationEndDate >= today && e.ProbationEndDate <= today.AddDays(30));
                var teamProbationCount = await due.CountAsync(ct);
                RecordAction("my-team", teamProbationCount);
                Metric("Team probation reviews", Number(teamProbationCount), "Due in the next 30 days", "team-employee-list", "calendar", "", "my-team", priority: teamProbationCount > 0 ? 35 : 54);
                followups.AddRange((await due.OrderBy(e => e.ProbationEndDate).Take(5).ToListAsync(ct)).Select(e =>
                    (e.ProbationEndDate!.Value, new WorkspaceItem(e.FullName ?? "", $"Probation · {Date(e.ProbationEndDate.Value)}", "Pending", "team-employee-list", Section: "my-team"))));
            }
            if (await Access(AppraisalTaskService.TeamSlug) is not null) followups.AddRange(await Appraisals(AppraisalTaskService.TeamSlug, team, "my-team"));
            if (followups.Count > 0 || await Access("team-employee-list") is not null)
                MorePanels.Add(new("Team follow-ups", followups.FirstOrDefault().Row?.Module ?? "team-employee-list", followups.OrderBy(x => x.Due).Take(5).Select(x => x.Row).ToArray(), Section: "my-team"));

            if (await Access("team-training") is not null)
            {
                var teamIds = team.Select(e => e.Id);
                var teamEnrollments = await (from enr in db.CourseEnrollments.AsNoTracking()
                                             join emp in team on enr.EmployeeId equals emp.Id
                                             join course in db.Courses.AsNoTracking() on enr.CourseId equals course.Id
                                             where enr.CompanyId == companyId && teamIds.Contains(enr.EmployeeId) &&
                                                 enr.DeletedAt == null && !enr.RemovedByHr && course.DeletedAt == null &&
                                                 enr.Status != "Completed"
                                             orderby enr.DueDate == null, enr.DueDate
                                             select new { Employee = emp.FullName, Course = course.Title, enr.DueDate, enr.ProgressPercentage })
                    .ToListAsync(ct);
                var teamOverdue = teamEnrollments.Count(x => x.DueDate.HasValue && x.DueDate.Value < dayStart);
                RecordAction("my-team", teamOverdue, teamOverdue > 0);
                RecordOverdue(teamOverdue, "team-training");
                Metric("Team overdue training", Number(teamOverdue),
                    teamEnrollments.Count > 0 ? $"{teamEnrollments.Count} incomplete enrollments" : "All team training on track",
                    "team-training", "layers", teamOverdue > 0 ? "Overdue" : "", "my-team", priority: teamOverdue > 0 ? 31 : 52);
                MorePanels.Add(new("Team training", "team-training", teamEnrollments.Take(5).Select(x =>
                {
                    var isOverdue = x.DueDate.HasValue && x.DueDate.Value < dayStart;
                    var meta = x.DueDate.HasValue
                        ? $"{x.Course} · Due {Date(DateOnly.FromDateTime(x.DueDate.Value.Date))}"
                        : $"{x.Course} · {x.ProgressPercentage:0}%";
                    var status = isOverdue ? "Overdue" : x.ProgressPercentage > 0 ? "In progress" : "Pending";
                    return new WorkspaceItem(x.Employee ?? "", meta, status, "team-training", "layers", Section: "my-team");
                }).ToArray(), Section: "my-team"));
            }

            var teamScorecardsAccess = await Access("team-scorecards") is not null;
            var teamAppraisalsAccess = await Access("team-appraisals") is not null;
            var reviewSubordinatesAccess = await Access("review-subordinates") is not null;
            if (teamScorecardsAccess || teamAppraisalsAccess || reviewSubordinatesAccess)
            {
                var teamAppraisalModule = reviewSubordinatesAccess ? "review-subordinates"
                    : teamAppraisalsAccess ? "team-appraisals"
                    : "team-scorecards";
                var teamIds = team.Select(e => e.Id);
                var teamAppraisals = await (from appraisal in db.Set<Appraisal>().AsNoTracking()
                                            join cycle in db.Set<AppraisalCycle>().AsNoTracking() on appraisal.AppraisalCycleId equals cycle.Id
                                            join emp in employees on appraisal.EmployeeId equals emp.Id
                                            where cycle.CompanyId == companyId && cycle.DeletedAt == null && cycle.IsActive && cycle.WorkflowVersion == 2 &&
                                                appraisal.DeletedAt == null && appraisal.WorkflowVersion != 1 &&
                                                appraisal.WorkflowState != "CANCELLED" && appraisal.WorkflowState != "HISTORICAL" &&
                                                (appraisal.SupervisorId == me.Id || teamIds.Contains(appraisal.EmployeeId))
                                            select new
                                            {
                                                Employee = emp.FullName,
                                                cycle.CycleName,
                                                appraisal.SupervisorId,
                                                appraisal.WorkflowState,
                                                appraisal.ReleasedAt,
                                                cycle.GoalsDue,
                                                cycle.SelfDue,
                                                cycle.ManagerDue
                                            })
                    .ToListAsync(ct);

                var pendingMineList = teamAppraisals
                    .Where(a => a.SupervisorId == me.Id && a.WorkflowState is "GOALS_PENDING" or "MANAGER_REVIEW")
                    .ToList();
                var teamGoalCount = teamAppraisals.Count(a => a.WorkflowState is "GOAL_DRAFT" or "GOALS_PENDING");
                var teamSelfCount = teamAppraisals.Count(a => a.WorkflowState == "SELF_ASSESSMENT");
                var teamMgrCount = teamAppraisals.Count(a => a.WorkflowState == "MANAGER_REVIEW");
                var teamDoneCount = teamAppraisals.Count(a => a.WorkflowState is "FINALIZED" or "RELEASED" or "ACKNOWLEDGED");
                var overdueMineCount = pendingMineList.Count(a =>
                {
                    var dueDate = a.WorkflowState == "GOALS_PENDING" ? a.GoalsDue : a.ManagerDue;
                    return dueDate.HasValue && dueDate.Value < today;
                });

                RecordAction("my-team", pendingMineList.Count, overdueMineCount > 0);
                RecordOverdue(overdueMineCount, teamAppraisalModule);
                Metric("Team appraisals pending", Number(pendingMineList.Count),
                    teamAppraisals.Count > 0 ? $"{teamDoneCount} of {teamAppraisals.Count} scorecards complete" : "No active team appraisals",
                    teamAppraisalModule, "check",
                    overdueMineCount > 0 ? "Overdue" : pendingMineList.Count > 0 ? "Pending" : "",
                    "my-team", priority: pendingMineList.Count > 0 ? 32 : 50);

                var teamAppraisalRows = teamAppraisals
                    .OrderBy(a => a.SupervisorId == me.Id && a.WorkflowState is "MANAGER_REVIEW" or "GOALS_PENDING" ? 0 : 1)
                    .ThenBy(a => a.WorkflowState is "FINALIZED" or "RELEASED" or "ACKNOWLEDGED" ? 1 : 0)
                    .ThenBy(a => (a.WorkflowState == "GOALS_PENDING" ? a.GoalsDue : a.WorkflowState == "SELF_ASSESSMENT" ? a.SelfDue : a.ManagerDue) ?? DateOnly.MaxValue)
                    .Take(5)
                    .Select(a =>
                    {
                        var dueDate = a.WorkflowState switch
                        {
                            "GOAL_DRAFT" or "GOALS_PENDING" => a.GoalsDue,
                            "SELF_ASSESSMENT" => a.SelfDue,
                            "MANAGER_REVIEW" => a.ManagerDue,
                            _ => null
                        };
                        var isMgrTurn = a.SupervisorId == me.Id && a.WorkflowState is "GOALS_PENDING" or "MANAGER_REVIEW";
                        var isOverdue = isMgrTurn && dueDate.HasValue && dueDate.Value < today;
                        var stage = StageLabel(a.WorkflowState, a.ReleasedAt);
                        var meta = dueDate.HasValue ? $"{a.CycleName} · {stage} · {Date(dueDate.Value)}" : $"{a.CycleName} · {stage}";
                        var status = isOverdue ? "Overdue" : isMgrTurn ? "Pending" : a.WorkflowState == "ACKNOWLEDGED" ? "Acknowledged" : a.WorkflowState is "FINALIZED" or "RELEASED" ? "Approved" : "Info";
                        return new WorkspaceItem(a.Employee ?? "", meta, status, teamAppraisalModule, "check", Section: "my-team");
                    }).ToArray();

                WorkspaceBar[]? teamBars = teamAppraisals.Count > 0
                    ? [
                        new("Completed", teamDoneCount),
                        new("Manager review", teamMgrCount),
                        new("Self-assessment", teamSelfCount),
                        new("Goal setting", teamGoalCount)
                    ]
                    : null;
                MorePanels.Add(new("Team KPI & appraisals", teamAppraisalModule, teamAppraisalRows, teamBars, Section: "my-team", ChartType: "donut"));
            }
        }

        var directory = Company(await Access("employee-list"));
        var exitsAccess = Company(await Access(RetiredModuleSlugs.EmployeeExitSlug));
        var exits = from exit in db.EmployeeExits.AsNoTracking()
                    join e in employees on exit.EmployeeId equals e.Id
                    where exit.DeletedAt == null
                    select new { Exit = exit, e.FullName };
        if (directory)
        {
            var canViewSensitiveDirectory = (await Access("employee-list"))?.CanViewSensitive == true;
            var hrStats = await CachedCompanyAsync($"workforce:{today:yyyyMMdd}:{(exitsAccess ? 1 : 0)}:{(canViewSensitiveDirectory ? 1 : 0)}", async () =>
            {
                var activeCount = await companyActive.CountAsync(ct);
                var joinersQuery = employees.Where(e => e.DateOfJoining >= month && e.DateOfJoining < nextMonth && e.DateOfJoining <= today);
                var joinerCount = await joinersQuery.CountAsync(ct);
                var probationQuery = companyActive.Where(e => e.EmploymentStatus!.ValueCode == "PROBATION" && e.ProbationEndDate <= today.AddDays(30));
                var probationCount = await probationQuery.CountAsync(ct);
                var hasOverdueProbation = await probationQuery.AnyAsync(e => e.ProbationEndDate < today, ct);

                var followItems = new List<(DateOnly Due, WorkspaceItem Row)>();
                foreach (var e in await probationQuery.OrderBy(e => e.ProbationEndDate).Take(5).ToListAsync(ct))
                    followItems.Add((e.ProbationEndDate!.Value, new(e.FullName ?? "", $"Probation review · {Date(e.ProbationEndDate.Value)}", e.ProbationEndDate < today ? "Overdue" : "Pending", "employee-list", Section: "hr")));
                foreach (var e in await joinersQuery.OrderBy(e => e.DateOfJoining).Take(5).ToListAsync(ct))
                    followItems.Add((e.DateOfJoining, new(e.FullName ?? "", $"New joiner · {Date(e.DateOfJoining)}", "Info", "employee-list", "user-plus", Section: "hr")));
                if (canViewSensitiveDirectory)
                {
                    var passes = await (from p in db.EmployeePersonalProfiles.AsNoTracking() join e in companyActive on p.EmployeeId equals e.Id
                        where p.WorkPassExpiryDate >= today && p.WorkPassExpiryDate <= today.AddDays(30)
                        orderby p.WorkPassExpiryDate select new { p.WorkPassExpiryDate, e.FullName }).Take(5).ToListAsync(ct);
                    foreach (var p in passes)
                        followItems.Add((p.WorkPassExpiryDate!.Value, new(p.FullName ?? "", $"Work pass expires · {Date(p.WorkPassExpiryDate.Value)}", "Pending", "employee-list", Section: "hr")));
                }
                if (exitsAccess)
                    foreach (var e in await exits.Where(x => x.Exit.CompletedAt == null && x.Exit.LastWorkingDate >= today)
                        .OrderBy(x => x.Exit.LastWorkingDate).Take(5).ToListAsync(ct))
                        followItems.Add((e.Exit.LastWorkingDate!.Value, new(e.FullName ?? "", $"Upcoming exit · {Date(e.Exit.LastWorkingDate.Value)}", "Info", RetiredModuleSlugs.EmployeeExitSlug, Section: "hr")));

                var byDepartment = await (from e in companyActive join d in db.Departments.AsNoTracking() on e.DepartmentId equals d.Id into dept
                    from d in dept.DefaultIfEmpty() group e by d == null ? "Unassigned" : d.DepartmentName into g
                    orderby g.Count() descending, g.Key select new WorkspaceBar(g.Key, g.Count(), 0)).ToListAsync(ct);
                var start = month.AddMonths(-5);
                var joins = await employees.Where(e => e.DateOfJoining >= start && e.DateOfJoining <= today).Select(e => e.DateOfJoining).ToListAsync(ct);
                List<DateOnly> departures = exitsAccess ? await exits.Where(x => x.Exit.CompletedAt != null &&
                    x.Exit.LastWorkingDate >= start && x.Exit.LastWorkingDate <= today).Select(x => x.Exit.LastWorkingDate!.Value).ToListAsync(ct) : [];
                var movement = Enumerable.Range(0, 6).Select(i => start.AddMonths(i)).Select(m => new WorkspaceBar(m.ToString("MMM yyyy"),
                    joins.Count(d => d >= m && d < m.AddMonths(1)), departures.Count(d => d >= m && d < m.AddMonths(1)))).ToArray();
                var hcCounts = new decimal[movement.Length];
                hcCounts[^1] = activeCount;
                for (var i = movement.Length - 2; i >= 0; i--)
                    hcCounts[i] = Math.Max(0, hcCounts[i + 1] - movement[i + 1].First + movement[i + 1].Second);
                var headcountTrend = movement.Select((m, idx) => new WorkspaceBar(m.Label, hcCounts[idx])).ToArray();
                return new
                {
                    activeCount,
                    joinerCount,
                    probationCount,
                    hasOverdueProbation,
                    followRows = followItems.OrderBy(x => x.Due).Take(5).Select(x => x.Row).ToArray(),
                    byDepartment,
                    movement,
                    headcountTrend,
                    exitsThisMonth = departures.Count(d => d >= month)
                };
            });

            var netHcDelta = exitsAccess ? hrStats.joinerCount - hrStats.exitsThisMonth : hrStats.joinerCount;
            var hcTrendText = netHcDelta > 0 ? $"+{netHcDelta} this month" : netHcDelta < 0 ? $"{netHcDelta} this month" : "No change this month";
            var hcTrendTone = netHcDelta > 0 ? "up" : netHcDelta < 0 ? "down" : "flat";
            hrFollowupCount = hrStats.followRows.Length;
            hrFollowupOverdue = hrStats.hasOverdueProbation;
            RecordAction("hr", hrStats.probationCount, hrStats.hasOverdueProbation);
            if (hrStats.hasOverdueProbation) RecordOverdue(1, "employee-list");

            Metric("Active headcount", Number(hrStats.activeCount), "Current company", "employee-list", "users", "", "hr",
                trend: hcTrendText, trendTone: hcTrendTone, sparkline: hrStats.headcountTrend.Select(b => b.First).ToArray(), priority: 12);
            Metric("New joiners this month", Number(hrStats.joinerCount), month.ToString("MMMM yyyy"), "employee-list", "user-plus", "", "hr", priority: 65);
            Metric("Company probation reviews due", Number(hrStats.probationCount), hrStats.hasOverdueProbation ? "Includes overdue reviews" : "Due within 30 days", "employee-list", "clock", hrStats.hasOverdueProbation ? "Overdue" : "", "hr", priority: hrStats.hasOverdueProbation ? 24 : 62);
            AttentionPanels.Add(new("HR follow-ups", "employee-list", hrStats.followRows, Section: "hr"));
            MorePanels.Add(new("Workforce movement", "employee-list", [], hrStats.byDepartment, exitsAccess, hrStats.movement,
                exitsAccess ? RetiredModuleSlugs.EmployeeExitSlug : "employee-list", Section: "hr", ChartType: "departments",
                TrendSeries: hrStats.headcountTrend, TrendTitle: "Headcount trend"));
            if (exitsAccess) Metric("Exits this month", Number(hrStats.exitsThisMonth), month.ToString("MMMM yyyy"), RetiredModuleSlugs.EmployeeExitSlug, "user-minus", "", "hr", priority: 66);
        }

        {
            var queues = await ApprovalRows(companyQueue: true);
            if (queues.Count > 0)
            {
                companyQueuePendingTotal = queues.Sum(q => int.TryParse(q.Meta.Split(' ')[0], out var n) ? n : 0);
                companyQueueModule = queues.FirstOrDefault(q => q.Status == "Pending")?.Module ?? queues[0].Module;
                RecordAction("hr", companyQueuePendingTotal);
                AttentionPanels.Add(new("Company approval queues", queues[0].Module, queues, Section: "hr"));
            }
            if (Company(await Access("fiscal-year-setup")))
            {
                var period = await years.GetPeriodAsync(companyId, day, ct);
                var leaveAdminData = await CachedCompanyAsync($"leave-admin:{period.Label}", async () =>
                {
                    if (!await db.Set<FiscalYearSetting>().AnyAsync(f => f.CompanyId == companyId && f.CarryElectionEnabled, ct))
                        return (Enabled: false, Missing: 0);
                    var choices = db.Set<LeaveCarryForwardElection>().Where(e => e.CompanyId == companyId && e.FromYear == period.Label);
                    var missingCount = await (from balance in db.LeaveBalances
                                              join type in db.LeaveTypes on balance.LeaveTypeID equals type.LeaveTypeID
                                              join employee in employees on balance.EmployeeID equals employee.Id
                                              where balance.Year == period.Label && employee.IsActive && type.IsActive && type.IsPaid &&
                                                  type.CarryForwardAllowed && balance.TotalDays > balance.UsedDays &&
                                                  !choices.Any(e => e.EmployeeId == employee.Id && e.LeaveTypeId == type.LeaveTypeID)
                                              select balance.BalanceID).CountAsync(ct);
                    return (Enabled: true, Missing: missingCount);
                });
                var rows = new List<WorkspaceItem>
                {
                    new("Current leave year", $"{period.Start:d MMM yyyy} – {period.End:d MMM yyyy}", "Info", "fiscal-year-setup", Section: "hr"),
                    new("Carryover cutoff", $"{period.End:d MMM yyyy}", "Info", "fiscal-year-setup", Section: "hr")
                };
                if (leaveAdminData.Enabled)
                    rows.Add(new("Pending carryover choices", Number(leaveAdminData.Missing), leaveAdminData.Missing > 0 ? "Pending" : "Info", "fiscal-year-setup", Section: "hr"));
                MorePanels.Add(new("Leave administration", "fiscal-year-setup", rows, Section: "hr"));
            }
        }
        if (await Access("payroll-records") is { CanViewSensitive: true } payrollAccess && Company(payrollAccess))
        {
            var payroll = await CachedCompanyAsync("payroll-trend", () =>
                db.PayrollRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == "Paid")
                    .OrderByDescending(r => r.PayPeriod).ThenByDescending(r => r.PayDate).Take(5).ToListAsync(ct));
            var payrollSeries = payroll
                .Select(r => new WorkspaceBar(DateTime.TryParseExact(r.PayPeriod, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var period) ? period.ToString("MMM yyyy") : r.PayPeriod, r.TotalNetPayout))
                .Reverse().ToArray();
            string? payTrendText = null;
            string? payTrendTone = null;
            if (payroll.Count > 1 && payroll[1].TotalNetPayout > 0)
            {
                var delta = (payroll[0].TotalNetPayout - payroll[1].TotalNetPayout) / payroll[1].TotalNetPayout;
                payTrendText = $"{(delta > 0 ? "+" : "")}{delta:P1} vs previous month";
                payTrendTone = delta > 0 ? "up" : delta < 0 ? "down" : "flat";
            }
            Metric("Latest finalized payroll total", payroll.Count == 0 ? "—" : Money(payroll[0].TotalNetPayout),
                payroll.Count == 0 ? "No paid payroll runs" : $"{payroll[0].PayPeriod} · Net payout", "payroll-records", "download", "", "payroll",
                trend: payTrendText, trendTone: payTrendTone,
                sparkline: payrollSeries.Length >= 2 ? payrollSeries.Select(b => b.First).ToArray() : null,
                priority: 22);
            MorePanels.Add(new("Payroll trend", "payroll-records", [], payrollSeries, Section: "payroll", ChartType: "payroll"));
        }

        if (await Access("compensation-reviews") is { CanViewSensitive: true } compGrant && Company(compGrant) &&
            compensationReviews is not null && await compensationReviews.ReadyAsync(ct))
        {
            var compStats = await CachedCompanyAsync("payroll-comp-reviews", async () =>
            {
                var compQuery = from review in db.Set<CompensationReview>().AsNoTracking()
                                join emp in employees on review.EmployeeId equals emp.Id
                                where review.CompanyId == companyId && (review.Status == "Submitted" || review.Status == "Approved" || review.Status == "Draft")
                                select new { Employee = emp.FullName, review.PayPeriod, review.EffectiveDate, review.Status, review.Id };
                var statusCounts = await compQuery
                    .GroupBy(r => r.Status)
                    .Select(g => new { Status = g.Key, Count = g.Count() })
                    .ToListAsync(ct);
                var items = await compQuery
                    .OrderBy(r => r.Status == "Submitted" ? 0 : r.Status == "Approved" ? 1 : 2)
                    .ThenBy(r => r.EffectiveDate)
                    .ThenBy(r => r.Id)
                    .Select(r => new { r.Employee, r.PayPeriod, r.EffectiveDate, r.Status })
                    .Take(5)
                    .ToListAsync(ct);
                return new
                {
                    submittedCount = statusCounts.FirstOrDefault(x => x.Status == "Submitted")?.Count ?? 0,
                    approvedCount = statusCounts.FirstOrDefault(x => x.Status == "Approved")?.Count ?? 0,
                    items
                };
            });
            RecordAction("payroll", compStats.submittedCount);
            Metric("Compensation reviews", Number(compStats.submittedCount),
                compStats.approvedCount > 0 ? $"{compStats.approvedCount} approved awaiting apply" : compStats.submittedCount > 0 ? "Pending approval" : "No pending reviews",
                "compensation-reviews", "briefcase", compStats.submittedCount > 0 ? "Pending" : "", "payroll", priority: compStats.submittedCount > 0 ? 26 : 60);
            var compRows = compStats.items.Select(r => new WorkspaceItem(
                r.Employee ?? "",
                $"{r.PayPeriod} · Effective {Date(r.EffectiveDate)}",
                r.Status == "Submitted" ? "Pending" : r.Status == "Approved" ? "Approved" : "Info",
                "compensation-reviews",
                "briefcase",
                Section: "payroll")).ToArray();
            MorePanels.Add(new("Compensation review queue", "compensation-reviews", compRows, Section: "payroll"));
        }

        if (Company(await Access(RecruitmentModuleSlugs.Vacancies)))
        {
            var includePipeline = Company(await Access(RecruitmentModuleSlugs.Candidates));
            var recruitmentData = await CachedCompanyAsync($"recruitment:{(includePipeline ? 1 : 0)}", async () =>
            {
                var vacancies = db.Set<JobVacancy>().AsNoTracking().Where(v => v.CompanyId == companyId && v.DeletedAt == null && v.IsActive);
                var open = await vacancies.CountAsync(ct);
                IReadOnlyList<WorkspaceBar>? stages = null;
                if (includePipeline)
                {
                    var counts = await (from application in db.Set<JobApplication>().AsNoTracking()
                                        join vacancy in vacancies on application.VacancyId equals vacancy.Id
                                        join status in db.ReferenceValues.AsNoTracking() on application.StatusId equals status.Id
                                        where application.AppliedCompanyId == companyId && application.DeletedAt == null
                                        group application by new { status.ValueCode, status.ValueName } into g
                                        select new { g.Key.ValueCode, g.Key.ValueName, Count = g.Count() }).ToListAsync(ct);
                    stages = RecruitmentRules.ApplicationStages.Select(code =>
                    {
                        var stage = counts.FirstOrDefault(x => x.ValueCode == code);
                        var label = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(code.Replace('_', ' ').ToLowerInvariant());
                        return new WorkspaceBar(stage?.ValueName ?? label, stage?.Count ?? 0);
                    }).Concat(counts.Where(stage => !RecruitmentRules.ApplicationStages.Contains(stage.ValueCode))
                        .Select(stage => new WorkspaceBar(stage.ValueName, stage.Count))).ToArray();
                }
                return (open, stages);
            });
            Metric("Open vacancies", Number(recruitmentData.open), "Active openings", RecruitmentModuleSlugs.Vacancies, "briefcase", "", "hr", priority: 20);
            MorePanels.Add(new("Recruitment pipeline",
                recruitmentData.stages is null ? RecruitmentModuleSlugs.Vacancies : RecruitmentModuleSlugs.Candidates,
                [new("Open vacancies", Number(recruitmentData.open), "Info", RecruitmentModuleSlugs.Vacancies, "briefcase", Section: "hr")],
                recruitmentData.stages, Section: "hr", ChartType: "funnel"));
        }

        var coursesAdmin = Company(await Access("courses-training"));
        var trainingRecordsAdmin = Company(await Access("training-records"));
        if (coursesAdmin || trainingRecordsAdmin)
        {
            var lmsModule = coursesAdmin ? "courses-training" : "training-records";
            var lmsStats = await CachedCompanyAsync($"hr-lms:{today:yyyyMMdd}", async () =>
            {
                var groupedEnrollments = await (from enr in db.CourseEnrollments.AsNoTracking()
                                                join course in db.Courses.AsNoTracking() on enr.CourseId equals course.Id
                                                where enr.CompanyId == companyId && enr.DeletedAt == null && !enr.RemovedByHr && course.DeletedAt == null
                                                group enr by new
                                                {
                                                    IsCompleted = enr.Status == "Completed",
                                                    IsOverdue = enr.Status != "Completed" && enr.DueDate != null && enr.DueDate < dayStart,
                                                    HasProgress = enr.ProgressPercentage > 0
                                                } into g
                                                select new { g.Key.IsCompleted, g.Key.IsOverdue, g.Key.HasProgress, Count = g.Count() })
                    .ToListAsync(ct);
                var total = groupedEnrollments.Sum(x => x.Count);
                var completed = groupedEnrollments.Where(x => x.IsCompleted).Sum(x => x.Count);
                var overdue = groupedEnrollments.Where(x => x.IsOverdue).Sum(x => x.Count);
                var inProgress = groupedEnrollments.Where(x => !x.IsCompleted && !x.IsOverdue && x.HasProgress).Sum(x => x.Count);
                var notStarted = groupedEnrollments.Where(x => !x.IsCompleted && !x.IsOverdue && !x.HasProgress).Sum(x => x.Count);
                var pendingApprovals = await (from version in db.CourseVersions.AsNoTracking()
                                              join course in db.Courses.AsNoTracking() on version.CourseId equals course.Id
                                              where course.CompanyId == companyId && course.DeletedAt == null && version.DeletedAt == null && version.Status == "PendingApproval"
                                              select version.Id).CountAsync(ct);
                var publishedCourses = await (from version in db.CourseVersions.AsNoTracking()
                                              join course in db.Courses.AsNoTracking() on version.CourseId equals course.Id
                                              where course.CompanyId == companyId && course.DeletedAt == null && version.DeletedAt == null && version.Status == "Published"
                                              select version.CourseId).Distinct().CountAsync(ct);
                return new { total, completed, overdue, inProgress, notStarted, pendingApprovals, publishedCourses };
            });
            var rate = lmsStats.total == 0 ? 0 : (int)Math.Round(lmsStats.completed * 100m / lmsStats.total);
            RecordAction("hr", lmsStats.overdue, lmsStats.overdue > 0);
            RecordOverdue(lmsStats.overdue, lmsModule);
            Metric("Training completion", $"{rate}%",
                lmsStats.overdue > 0 ? $"{lmsStats.overdue} overdue across company" : $"{lmsStats.completed} of {lmsStats.total} completed",
                lmsModule, "layers", lmsStats.overdue > 0 ? "Overdue" : "", "hr",
                progressPercent: lmsStats.total > 0 ? rate : null, priority: 15);
            var lmsRows = new List<WorkspaceItem>
            {
                new("Published courses", Number(lmsStats.publishedCourses), "Info", lmsModule, "layers", Section: "hr"),
                new("Overdue enrollments", Number(lmsStats.overdue), lmsStats.overdue > 0 ? "Overdue" : "Info", lmsModule, "clock", Section: "hr")
            };
            if (coursesAdmin)
                lmsRows.Add(new("Pending course approvals", Number(lmsStats.pendingApprovals), lmsStats.pendingApprovals > 0 ? "Pending" : "Info", "courses-training", "edit", Section: "hr"));
            WorkspaceBar[] lmsBars =
            [
                new("Completed", lmsStats.completed),
                new("In progress", lmsStats.inProgress),
                new("Not started", lmsStats.notStarted),
                new("Overdue", lmsStats.overdue)
            ];
            MorePanels.Add(new("Learning & compliance", lmsModule, lmsRows, lmsBars, Section: "hr", ChartType: "donut"));
        }

        var assetDashAccess = Company(await Access("asset-dashboard"));
        var assetsAdminAccess = Company(await Access("assets"));
        var assetClearanceAccess = Company(await Access(AssetExitClearanceService.Slug));
        if (assetDashAccess || assetsAdminAccess || assetClearanceAccess)
        {
            var assetModule = assetDashAccess ? "asset-dashboard" : assetsAdminAccess ? "assets" : AssetExitClearanceService.Slug;
            var includeAssetsInventory = assetDashAccess || assetsAdminAccess;
            var assetStats = await CachedCompanyAsync($"hr-assets:{(includeAssetsInventory ? 1 : 0)}:{(assetClearanceAccess ? 1 : 0)}", async () =>
            {
                List<(string Status, int Count)> statusCounts = [];
                if (includeAssetsInventory)
                {
                    var grouped = await db.Set<CompanyAsset>().AsNoTracking()
                        .Where(a => a.CompanyId == companyId && a.DeletedAt == null)
                        .GroupBy(a => a.Status)
                        .Select(g => new { Status = g.Key, Count = g.Count() })
                        .ToListAsync(ct);
                    statusCounts = grouped.Select(x => (x.Status, x.Count)).ToList();
                }
                List<(string Employee, DateOnly? LastWorkingDate)> openExitRows = [];
                int openClearanceCount = 0;
                if (assetClearanceAccess)
                {
                    openClearanceCount = await db.Set<AssetExitClearance>().AsNoTracking()
                        .CountAsync(c => c.CompanyId == companyId && c.Status == "OPEN", ct);
                    var items = await (from clearance in db.Set<AssetExitClearance>().AsNoTracking()
                                       join exit in db.EmployeeExits.AsNoTracking() on clearance.EmployeeExitId equals exit.Id
                                       join emp in employees on exit.EmployeeId equals emp.Id
                                       where clearance.CompanyId == companyId && clearance.Status == "OPEN" && exit.DeletedAt == null
                                       orderby exit.LastWorkingDate == null, exit.LastWorkingDate
                                       select new { emp.FullName, exit.LastWorkingDate })
                        .Take(5).ToListAsync(ct);
                    openExitRows = items.Select(x => (x.FullName ?? "", x.LastWorkingDate)).ToList();
                }
                return new { statusCounts, openClearanceCount, openExitRows };
            });

            if (assetClearanceAccess)
            {
                openClearanceTotal = assetStats.openClearanceCount;
                RecordAction("hr", assetStats.openClearanceCount);
                Metric("Open asset clearances", Number(assetStats.openClearanceCount),
                    assetStats.openClearanceCount > 0 ? "Pending exit sign-off" : "No open clearances",
                    AssetExitClearanceService.Slug, "shield-check", assetStats.openClearanceCount > 0 ? "Pending" : "", "hr",
                    priority: assetStats.openClearanceCount > 0 ? 27 : 68);
            }
            else
            {
                var totalAssets = assetStats.statusCounts.Sum(x => x.Count);
                var assignedAssets = assetStats.statusCounts.Where(x => x.Status == "ASSIGNED").Sum(x => x.Count);
                var availableAssets = assetStats.statusCounts.Where(x => x.Status == "AVAILABLE").Sum(x => x.Count);
                Metric("Company assets", Number(totalAssets), $"{assignedAssets} assigned · {availableAssets} available", assetModule, "layers", "", "hr", priority: 68);
            }

            var clearancePanelRows = assetStats.openExitRows
                .Select(x => new WorkspaceItem(
                    x.Employee,
                    x.LastWorkingDate is { } lwd ? $"Last day {Date(lwd)}" : "Exit clearance open",
                    "Pending",
                    AssetExitClearanceService.Slug,
                    "shield-check",
                    Section: "hr"))
                .ToArray();

            var assetBars = includeAssetsInventory
                ? new WorkspaceBar[]
                {
                    new("Assigned", assetStats.statusCounts.Where(x => x.Status == "ASSIGNED").Sum(x => x.Count)),
                    new("Available", assetStats.statusCounts.Where(x => x.Status == "AVAILABLE").Sum(x => x.Count)),
                    new("Maintenance", assetStats.statusCounts.Where(x => x.Status == "UNDER_MAINTENANCE").Sum(x => x.Count)),
                    new("Damaged / Lost", assetStats.statusCounts.Where(x => x.Status is "DAMAGED" or "LOST").Sum(x => x.Count))
                }
                : null;
            MorePanels.Add(new("Asset custody & exits", assetClearanceAccess ? AssetExitClearanceService.Slug : assetModule, clearancePanelRows, assetBars, Section: "hr", ChartType: "donut"));
        }

        var cyclesAdmin = Company(await Access("appraisal-cycles"));
        var staffScorecardAdmin = Company(await Access("staff-scorecard"));
        if (cyclesAdmin || staffScorecardAdmin)
        {
            var cycleModule = cyclesAdmin ? "appraisal-cycles" : "staff-scorecard";
            var cycleStats = await CachedCompanyAsync($"hr-appraisal-cycle:{today:yyyyMMdd}", async () =>
            {
                var cycle = await db.Set<AppraisalCycle>().AsNoTracking()
                    .Where(c => c.CompanyId == companyId && c.DeletedAt == null && c.IsActive && c.WorkflowVersion == 2)
                    .OrderByDescending(c => c.WorkflowState == "OPEN")
                    .ThenByDescending(c => c.PeriodStart)
                    .ThenByDescending(c => c.Id)
                    .Select(c => new { c.Id, c.CycleName, c.PeriodStart, c.PeriodEnd })
                    .FirstOrDefaultAsync(ct);
                if (cycle is null)
                    return new { HasCycle = false, CycleName = "", Period = "", Total = 0, Goal = 0, Self = 0, Manager = 0, Hr = 0, Completed = 0, AwaitingAck = 0 };

                var stageGroups = await db.Set<Appraisal>().AsNoTracking()
                    .Where(a => a.AppraisalCycleId == cycle.Id && a.DeletedAt == null && a.WorkflowVersion != 1 &&
                        a.WorkflowState != "CANCELLED" && a.WorkflowState != "HISTORICAL")
                    .GroupBy(a => new { a.WorkflowState, HasReleased = a.ReleasedAt != null, HasAck = a.AcknowledgedAt != null })
                    .Select(g => new { g.Key.WorkflowState, g.Key.HasReleased, g.Key.HasAck, Count = g.Count() })
                    .ToListAsync(ct);
                return new
                {
                    HasCycle = true,
                    cycle.CycleName,
                    Period = $"{Date(cycle.PeriodStart)} – {Date(cycle.PeriodEnd)}",
                    Total = stageGroups.Sum(x => x.Count),
                    Goal = stageGroups.Where(a => a.WorkflowState is "GOAL_DRAFT" or "GOALS_PENDING").Sum(x => x.Count),
                    Self = stageGroups.Where(a => a.WorkflowState == "SELF_ASSESSMENT").Sum(x => x.Count),
                    Manager = stageGroups.Where(a => a.WorkflowState == "MANAGER_REVIEW").Sum(x => x.Count),
                    Hr = stageGroups.Where(a => a.WorkflowState == "HR_REVIEW").Sum(x => x.Count),
                    Completed = stageGroups.Where(a => a.WorkflowState is "FINALIZED" or "RELEASED" or "ACKNOWLEDGED").Sum(x => x.Count),
                    AwaitingAck = stageGroups.Where(a => (a.WorkflowState == "RELEASED" || (a.WorkflowState == "FINALIZED" && a.HasReleased)) && !a.HasAck).Sum(x => x.Count)
                };
            });

            var rate = cycleStats.Total == 0 ? 0 : (int)Math.Round(cycleStats.Completed * 100m / cycleStats.Total);
            Metric("Appraisal cycle completion",
                cycleStats.HasCycle ? $"{rate}%" : "—",
                cycleStats.HasCycle ? $"{cycleStats.CycleName} · {cycleStats.Completed} of {cycleStats.Total} completed" : "No active appraisal cycle",
                cycleModule, "check", cycleStats.Hr > 0 ? "Pending" : "", "hr",
                progressPercent: cycleStats.HasCycle && cycleStats.Total > 0 ? rate : null,
                priority: cycleStats.HasCycle ? 18 : 70);

            var cycleRows = new List<WorkspaceItem>();
            if (cycleStats.HasCycle)
            {
                cycleRows.Add(new(cycleStats.CycleName, cycleStats.Period, "Info", cycleModule, "calendar", Section: "hr"));
                cycleRows.Add(new("HR review", $"{Number(cycleStats.Hr)} pending", cycleStats.Hr > 0 ? "Pending" : "Info",
                    staffScorecardAdmin ? "staff-scorecard" : cycleModule, "check", Section: "hr"));
                cycleRows.Add(new("Ready to acknowledge", $"{Number(cycleStats.AwaitingAck)} employees", cycleStats.AwaitingAck > 0 ? "Pending" : "Info",
                    cycleModule, "users", Section: "hr"));
            }
            WorkspaceBar[]? cycleBars = cycleStats.Total > 0
                ? [
                    new("Goal setting", cycleStats.Goal),
                    new("Self-assessment", cycleStats.Self),
                    new("Manager review", cycleStats.Manager),
                    new("HR review", cycleStats.Hr),
                    new("Completed", cycleStats.Completed)
                ]
                : null;
            MorePanels.Add(new("Appraisal cycle progress", cycleModule, cycleRows, cycleBars, Section: "hr", ChartType: "donut"));
        }

        var corpKpiAdmin = Company(await Access("corporate-kpi"));
        var siteKpiAdmin = Company(await Access("site-operational-kpi"));
        if (corpKpiAdmin || siteKpiAdmin)
        {
            var kpiModule = corpKpiAdmin ? "corporate-kpi" : "site-operational-kpi";
            var kpiStats = await CachedCompanyAsync($"hr-kpi:{today:yyyyMMdd}:{(corpKpiAdmin ? 1 : 0)}:{(siteKpiAdmin ? 1 : 0)}", async () =>
            {
                var activeCycleId = await db.Set<AppraisalCycle>().AsNoTracking()
                    .Where(c => c.CompanyId == companyId && c.DeletedAt == null && c.IsActive && c.WorkflowVersion == 2)
                    .OrderByDescending(c => c.WorkflowState == "OPEN")
                    .ThenByDescending(c => c.PeriodStart)
                    .Select(c => (long?)c.Id)
                    .FirstOrDefaultAsync(ct);

                var kinds = new List<string>();
                if (corpKpiAdmin) kinds.Add("CORPORATE");
                if (siteKpiAdmin) kinds.Add("SITE");

                var goalQuery = from goal in db.Set<AppraisalGoal>().AsNoTracking()
                                join version in db.Set<AppraisalGoalVersion>().AsNoTracking() on goal.PublishedVersionId equals version.Id
                                where goal.CompanyId == companyId && kinds.Contains(goal.Kind) &&
                                    goal.DeletedAt == null && goal.ArchivedAt == null && version.IsPublished && version.DeletedAt == null
                                select new { goal.CycleId, goal.Kind, goal.ProgressActual, version.Title, version.Direction, version.Target, version.DueDate };
                if (activeCycleId.HasValue)
                    goalQuery = goalQuery.Where(g => g.CycleId == activeCycleId.Value);

                var rows = (await goalQuery.ToListAsync(ct)).Select(g =>
                {
                    var attainment = AppraisalScoring.KpiAttainment(g.ProgressActual, g.Direction, g.Target);
                    return new
                    {
                        g.Kind,
                        g.Title,
                        g.DueDate,
                        Attainment = attainment,
                        Overdue = g.DueDate <= today && attainment is not 100
                    };
                }).ToList();

                var measured = rows.Where(r => r.Attainment.HasValue).Select(r => r.Attainment!.Value).ToList();
                return new
                {
                    Total = rows.Count,
                    CorpCount = rows.Count(r => r.Kind == "CORPORATE"),
                    SiteCount = rows.Count(r => r.Kind == "SITE"),
                    MeasuredCount = measured.Count,
                    AvgAttainment = measured.Count > 0 ? Math.Round(measured.Average(), 0, MidpointRounding.AwayFromZero) : 0m,
                    OnTrack = rows.Count(r => r.Attainment.HasValue && r.Attainment.Value >= 80m),
                    InProgress = rows.Count(r => r.Attainment.HasValue && r.Attainment.Value >= 50m && r.Attainment.Value < 80m),
                    AtRisk = rows.Count(r => r.Attainment.HasValue && r.Attainment.Value < 50m),
                    Unmeasured = rows.Count(r => !r.Attainment.HasValue),
                    OverdueCount = rows.Count(r => r.Overdue),
                    TopItems = rows.OrderByDescending(r => r.Overdue).ThenBy(r => r.Attainment ?? -1m).ThenBy(r => r.DueDate).Take(5).ToList()
                };
            });

            RecordAction("hr", kpiStats.OverdueCount, kpiStats.OverdueCount > 0);
            RecordOverdue(kpiStats.OverdueCount, kpiModule);
            Metric("Corporate & site KPIs",
                kpiStats.MeasuredCount > 0 ? $"{kpiStats.AvgAttainment:0}%" : kpiStats.Total > 0 ? Number(kpiStats.Total) : "—",
                kpiStats.Total > 0 ? $"{kpiStats.CorpCount} corporate · {kpiStats.SiteCount} site KPIs" : "No published KPIs",
                kpiModule, "layers", kpiStats.OverdueCount > 0 ? "Overdue" : "", "hr",
                progressPercent: kpiStats.MeasuredCount > 0 ? (int)Math.Clamp(kpiStats.AvgAttainment, 0, 100) : null,
                priority: kpiStats.Total > 0 ? 23 : 75);

            var kpiRows = kpiStats.TopItems.Select(k => new WorkspaceItem(
                k.Title,
                $"{(k.Kind == "CORPORATE" ? "Corporate" : "Site")} · {(k.Attainment.HasValue ? $"{k.Attainment.Value:0}%" : "Not measured")} · Due {Date(k.DueDate)}",
                k.Overdue ? "Overdue" : "Info",
                k.Kind == "CORPORATE" ? "corporate-kpi" : "site-operational-kpi",
                "layers",
                Section: "hr")).ToArray();

            WorkspaceBar[]? kpiBars = kpiStats.Total > 0
                ? [
                    new("On track", kpiStats.OnTrack),
                    new("In progress", kpiStats.InProgress),
                    new("At risk", kpiStats.AtRisk),
                    new("Not measured", kpiStats.Unmeasured)
                ]
                : null;
            MorePanels.Add(new("Corporate & site KPI attainment", kpiModule, kpiRows, kpiBars, Section: "hr", ChartType: "donut"));
        }

        if (await Access("appraisal-360") is { CanViewSensitive: true } fbHrGrant && Company(fbHrGrant) &&
            feedbackService is not null && await feedbackService.Ready(ct))
        {
            var feedbackStats = await CachedCompanyAsync($"hr-feedback-360:{today:yyyyMMdd}", async () =>
            {
                var rounds = await db.Set<FeedbackRound>().AsNoTracking()
                    .Where(r => r.CompanyId == companyId && r.State == "OPEN")
                    .OrderBy(r => r.DueDate).ThenBy(r => r.Id)
                    .Select(r => new { r.Id, r.Name, r.Kind, r.DueDate })
                    .ToListAsync(ct);
                var roundIds = rounds.Select(r => r.Id).ToArray();
                var counts = roundIds.Length == 0
                    ? []
                    : await db.Set<FeedbackAssignment>().AsNoTracking()
                        .Where(a => roundIds.Contains(a.RoundId))
                        .GroupBy(a => a.RoundId)
                        .Select(g => new { RoundId = g.Key, Total = g.Count(), Submitted = g.Count(x => x.SubmittedAt != null) })
                        .ToDictionaryAsync(x => x.RoundId, x => (x.Total, x.Submitted), ct);
                return rounds.Select(r =>
                {
                    var stat = counts.GetValueOrDefault(r.Id);
                    return new { r.Name, r.Kind, r.DueDate, stat.Total, stat.Submitted };
                }).ToList();
            });

            var totalAssignments = feedbackStats.Sum(r => r.Total);
            var totalSubmitted = feedbackStats.Sum(r => r.Submitted);
            var overdueRounds = feedbackStats.Count(r => r.DueDate < today);
            RecordAction("hr", overdueRounds, overdueRounds > 0);
            RecordOverdue(overdueRounds, "appraisal-360");
            Metric("Open 360° rounds", Number(feedbackStats.Count),
                feedbackStats.Count > 0 ? $"{totalSubmitted} of {totalAssignments} responses submitted" : "No open feedback rounds",
                "appraisal-360", "users", overdueRounds > 0 ? "Overdue" : feedbackStats.Count > 0 ? "Pending" : "", "hr",
                priority: feedbackStats.Count > 0 ? 25 : 55);
            var roundRows = feedbackStats.Take(5).Select(r => new WorkspaceItem(
                r.Name,
                $"{r.Kind} · {r.Submitted}/{r.Total} submitted · Due {Date(r.DueDate)}",
                r.DueDate < today ? "Overdue" : "Pending",
                "appraisal-360",
                "users",
                Section: "hr")).ToArray();
            MorePanels.Add(new("360° & peer feedback rounds", "appraisal-360", roundRows, Section: "hr"));
        }

        if (await Access("company-calendar") is not null)
        {
            long? myBranchId = me?.BranchId;
            WorkingCalendarService.WorkPattern? pattern = me is not null
                ? await calendar.ResolveEmployeeShiftPatternAsync(companyId, me.Id, me.DepartmentId, ct)
                : null;

            string sourceLabel;
            IReadOnlyList<WorkspaceCalendarDayPattern> weekPattern;
            bool observePublicHolidays;
            if (pattern is not null)
            {
                sourceLabel = pattern.Source;
                observePublicHolidays = pattern.ObservePublicHolidays;
                weekPattern = Enum.GetValues<DayOfWeek>()
                    .Select(d => new WorkspaceCalendarDayPattern(
                        (int)d,
                        pattern.IsWorkingWeekday(d),
                        pattern.WorkingHours.TryGetValue(d, out var hrs) ? hrs : 0m,
                        pattern.WorkingTimes.TryGetValue(d, out var t) ? t : null))
                    .ToArray();
            }
            else
            {
                var schedule = await calendar.GetBranchScheduleAsync(companyId, myBranchId, ct);
                var rawShifts = await db.CompanyShifts.AsNoTracking()
                    .Where(s => s.CompanyId == companyId && (s.BranchId == null || (myBranchId.HasValue && s.BranchId == myBranchId.Value)))
                    .OrderBy(s => s.DayOfWeek).ThenBy(s => s.SortOrder).ThenBy(s => s.Id)
                    .ToListAsync(ct);
                var hasBranchOverride = myBranchId.HasValue && (
                    schedule.Values.Any(w => w.BranchId == myBranchId.Value) ||
                    rawShifts.Any(s => s.BranchId == myBranchId.Value));
                sourceLabel = hasBranchOverride ? "Branch working calendar" : "Company working calendar";
                observePublicHolidays = true;
                weekPattern = Enum.GetValues<DayOfWeek>()
                    .Select(d =>
                    {
                        var rule = schedule.TryGetValue(d, out var wd) ? wd : null;
                        var isWork = rule?.IsWorkingDay ?? (d != DayOfWeek.Saturday && d != DayOfWeek.Sunday);
                        var hours = rule?.WorkingHours ?? (isWork ? 8m : 0m);
                        string? shiftTime = null;
                        if (isWork)
                        {
                            var dayShifts = myBranchId.HasValue && rawShifts.Any(s => s.DayOfWeek == d && s.BranchId == myBranchId.Value)
                                ? rawShifts.Where(s => s.DayOfWeek == d && s.BranchId == myBranchId.Value).ToList()
                                : rawShifts.Where(s => s.DayOfWeek == d && s.BranchId == null).ToList();
                            if (dayShifts.Count > 0)
                            {
                                shiftTime = string.Join(", ", dayShifts.OrderBy(s => s.StartTime)
                                    .Select(s => $"{s.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture)}–{s.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture)}"));
                            }
                            else if (hours > 0)
                            {
                                var startT = new TimeOnly(9, 0);
                                var endT = startT.AddMinutes((double)(Math.Min(hours, 23.5m) * 60m));
                                shiftTime = $"{startT.ToString("HH:mm", CultureInfo.InvariantCulture)}–{endT.ToString("HH:mm", CultureInfo.InvariantCulture)}";
                            }
                        }
                        return new WorkspaceCalendarDayPattern((int)d, isWork, hours, shiftTime);
                    })
                    .ToArray();
            }

            var branchName = myBranchId.HasValue
                ? await db.BranchSites.AsNoTracking()
                    .Where(b => b.Id == myBranchId.Value && b.CompanyId == companyId)
                    .Select(b => b.SiteName)
                    .FirstOrDefaultAsync(ct)
                : null;

            var companyState = await CachedCompanyAsync("company-state", async () =>
                (await db.Companies.AsNoTracking()
                    .Where(c => c.Id == companyId)
                    .Select(c => c.State)
                    .FirstOrDefaultAsync(ct))?.Trim() ?? "");

            var allCalHolidays = await CachedCompanyAsync("public-holidays", async () =>
                await db.PublicHolidays.AsNoTracking()
                    .Where(h => h.CompanyId == companyId)
                    .OrderBy(h => h.Date)
                    .Select(h => new CachedHolidayRow(h.Date, h.Name, h.IsRecurringYearly, h.BranchId, h.Branch != null ? h.Branch.SiteName : null, h.ApplicableState))
                    .ToListAsync(ct));

            var calHolidays = allCalHolidays
                .Where(h =>
                    (h.BranchId == null || (myBranchId.HasValue && h.BranchId == myBranchId.Value)) &&
                    (string.Equals(h.ApplicableState, "ALL", StringComparison.OrdinalIgnoreCase) ||
                     (!string.IsNullOrWhiteSpace(companyState) &&
                      string.Equals(h.ApplicableState, companyState, StringComparison.OrdinalIgnoreCase))))
                .Select(h => new WorkspaceCalendarHoliday(
                    h.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    h.Name.Length > 0 ? char.ToUpper(h.Name[0]) + h.Name[1..] : h.Name,
                    h.IsRecurringYearly,
                    h.BranchName))
                .ToArray();

            WorkspaceCalendarLeave[] calLeaves = [];
            if (me is not null && await Access("my-leave") is not null)
            {
                var leaveWindowStart = day.AddMonths(-2);
                var leaveWindowEnd = day.AddMonths(13);
                var approvedLeaves = await db.LeaveApplications.AsNoTracking()
                    .Where(x => x.UserId == UserId.ToString() &&
                        (x.CompanyId == companyId || x.CompanyId == null) &&
                        x.Status == "Approved" &&
                        x.ToDate >= leaveWindowStart && x.FromDate <= leaveWindowEnd)
                    .OrderBy(x => x.FromDate)
                    .Select(x => new { x.FromDate, x.ToDate, x.LeaveType })
                    .ToListAsync(ct);
                calLeaves = approvedLeaves
                    .Select(x => new WorkspaceCalendarLeave(
                        x.FromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        x.ToDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        x.LeaveType))
                    .ToArray();
            }

            WorkspaceCalendarInterview[] calInterviews = [];
            string? interviewsUrl = null;
            if (me is not null)
            {
                var hasMyInterviews = await Access(RecruitmentModuleSlugs.MyInterviews) is not null;
                var hasRecruitmentInterviews = !hasMyInterviews && await Access(RecruitmentModuleSlugs.Interviews) is not null;
                if (hasMyInterviews || hasRecruitmentInterviews)
                {
                    interviewsUrl = Url?.Page("/Dashboard/Interviews", new { roleDashboard = Definition.Slug, Mine = true });
                    try
                    {
                        var zone = await companyTime.GetTimeZoneAsync(ct);
                        var intWindowStartLocal = day.AddMonths(-2);
                        var intWindowEndLocal = day.AddMonths(13).AddDays(1);
                        var intRangeStartUtc = new DateTimeOffset(intWindowStartLocal, zone.GetUtcOffset(intWindowStartLocal)).ToUniversalTime();
                        var intRangeEndUtc = new DateTimeOffset(intWindowEndLocal, zone.GetUtcOffset(intWindowEndLocal)).ToUniversalTime();

                        var bookedRows = await (
                            from i in db.Set<ApplicationInterview>().AsNoTracking()
                            join a in db.Set<JobApplication>().AsNoTracking() on i.ApplicationId equals a.Id
                            join v in db.Set<JobVacancy>().AsNoTracking() on a.VacancyId equals v.Id
                            join pos in db.Positions.AsNoTracking() on a.AppliedPositionId equals pos.Id into poss
                            from pos in poss.DefaultIfEmpty()
                            where i.DeletedAt == null && i.ArchivedAt == null && i.CancelledAt == null
                                && a.DeletedAt == null && a.ArchivedAt == null && a.AppliedCompanyId == companyId
                                && v.DeletedAt == null
                                && i.ScheduledStart < intRangeEndUtc && i.ScheduledEnd > intRangeStartUtc
                                && !db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == i.Id && p.InterviewerEmployeeId == me.Id && p.DeletedAt != null)
                                && (db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == i.Id && p.InterviewerEmployeeId == me.Id && p.DeletedAt == null)
                                    || (!db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == i.Id && p.DeletedAt == null) && i.InterviewerEmployeeId == me.Id))
                                && !db.ReferenceValues.Any(r => r.Id == i.StatusId && (r.ValueCode == "CANCELLED" || r.ValueCode == "NO_SHOW" || r.ValueCode == "PENDING_SLOT_SELECTION"))
                            orderby i.ScheduledStart, i.Id
                            select new
                            {
                                i.ScheduledStart,
                                i.ScheduledEnd,
                                i.RoundNo,
                                i.InterviewMode,
                                VacancyTitle = v.Title,
                                PositionTitle = pos != null ? pos.PositionTitle : null
                            }
                        ).ToListAsync(ct);

                        calInterviews = bookedRows
                            .Select(r =>
                            {
                                var localStart = TimeZoneInfo.ConvertTime(r.ScheduledStart, zone);
                                var localEnd = TimeZoneInfo.ConvertTime(r.ScheduledEnd, zone);
                                var title = !string.IsNullOrWhiteSpace(r.PositionTitle)
                                    ? r.PositionTitle
                                    : !string.IsNullOrWhiteSpace(r.VacancyTitle)
                                        ? r.VacancyTitle
                                        : "Interview";
                                var modeLabel = r.InterviewMode?.Trim().ToUpperInvariant() switch
                                {
                                    "VIRTUAL" => "Online",
                                    "ONSITE" => "In-person",
                                    { Length: > 0 } other => other,
                                    _ => null
                                };
                                return new WorkspaceCalendarInterview(
                                    localStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                                    localStart.ToString("HH:mm", CultureInfo.InvariantCulture),
                                    localEnd.ToString("HH:mm", CultureInfo.InvariantCulture),
                                    title,
                                    r.RoundNo,
                                    modeLabel);
                            })
                            .ToArray();
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        HttpContext?.RequestServices.GetService<ILogger<RoleModel>>()
                            ?.LogWarning("Booked interview lookup failed on dashboard calendar ({ErrorType})", ex.GetType().Name);
                    }
                }
            }

            var calendarData = new WorkspaceCalendarData(
                today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                sourceLabel,
                branchName,
                observePublicHolidays,
                weekPattern,
                calHolidays,
                calLeaves,
                calInterviews,
                interviewsUrl);

            CalendarPanel = new WorkspacePanel(
                "Company calendar",
                "company-calendar",
                [],
                Section: me is not null ? "my-space" : "hr",
                ChartType: "calendar",
                DefaultOverview: true,
                Calendar: calendarData);
        }

        // Build unified Needs Attention strip for Overview (only from permitted items)
        if (personalQueueModule is not null)
        {
            AttentionStats.Add(new(
                "Approvals waiting for me",
                personalQueueCount,
                personalQueueCount > 0 ? "Action required" : "All caught up",
                personalQueueModule,
                "clock",
                personalQueueHasOverdue ? "overdue" : personalQueueCount > 0 ? "pending" : "ok",
                "my-team"));
        }
        if (companyQueueModule is not null)
        {
            AttentionStats.Add(new(
                "Company approval queues",
                companyQueuePendingTotal,
                companyQueuePendingTotal > 0 ? "Pending across modules" : "All caught up",
                companyQueueModule,
                "briefcase",
                companyQueuePendingTotal > 0 ? "pending" : "ok",
                "hr"));
        }
        if (totalOverdueItems > 0 && primaryOverdueModule is not null)
        {
            AttentionStats.Add(new(
                "Overdue items",
                totalOverdueItems,
                "Requires immediate attention",
                primaryOverdueModule,
                "warning",
                "overdue",
                "overview"));
        }
        if (directory && AttentionStats.Count < 4)
        {
            AttentionStats.Add(new(
                "HR follow-ups",
                hrFollowupCount,
                hrFollowupOverdue ? "Includes overdue reviews" : hrFollowupCount > 0 ? "Upcoming people milestones" : "All caught up",
                "employee-list",
                "users",
                hrFollowupOverdue ? "overdue" : hrFollowupCount > 0 ? "pending" : "ok",
                "hr"));
        }
        if (openClearanceTotal >= 0 && AttentionStats.Count < 4)
        {
            AttentionStats.Add(new(
                "Open asset clearances",
                openClearanceTotal,
                openClearanceTotal > 0 ? "Pending exit sign-off" : "All caught up",
                AssetExitClearanceService.Slug,
                "shield-check",
                openClearanceTotal > 0 ? "pending" : "ok",
                "hr"));
        }
        if (AttentionStats.Count == 0)
        {
            if (myPendingRequestCount >= 0 && myPendingRequestModule is not null)
                AttentionStats.Add(new("My pending requests", myPendingRequestCount, myPendingRequestCount > 0 ? "Waiting for approval" : "All caught up", myPendingRequestModule, "clock", myPendingRequestCount > 0 ? "pending" : "ok", "my-space"));
            if (myActiveCourseCount >= 0)
                AttentionStats.Add(new("Active courses", myActiveCourseCount, myOverdueCourseCount > 0 ? $"{myOverdueCourseCount} overdue" : myActiveCourseCount > 0 ? "Assigned to you" : "All caught up", "my-training", "layers", myOverdueCourseCount > 0 ? "overdue" : myActiveCourseCount > 0 ? "pending" : "ok", "my-space"));
            if (myPrimaryAppraisalModule is not null)
                AttentionStats.Add(new("My KPI & appraisal", myPendingAppraisalActions, myPendingAppraisalActions > 0 ? "Action required" : "All caught up", myPrimaryAppraisalModule, "check", myPendingAppraisalActions > 0 ? "pending" : "ok", "my-space"));
        }

        // Auto-select up to 6 headline KPI cards for Overview by permission-aware priority (users can swap any card via Customize)
        var nonEmptyMetricIndexes = Metrics
            .Select((m, idx) => (m, idx))
            .Where(x => x.m.Value != "—")
            .OrderBy(x => x.m.OverviewPriority)
            .ThenBy(x => x.idx)
            .Select(x => x.idx)
            .ToList();
        var overviewMetricIndexes = (nonEmptyMetricIndexes.Count >= 4
            ? nonEmptyMetricIndexes
            : Metrics.Select((m, idx) => (m, idx)).OrderBy(x => x.m.OverviewPriority).ThenBy(x => x.idx).Select(x => x.idx).ToList())
            .Take(6)
            .ToHashSet();
        for (var i = 0; i < Metrics.Count; i++)
        {
            if (overviewMetricIndexes.Contains(i))
                Metrics[i] = Metrics[i] with { DefaultOverview = true };
        }

        // Auto-select up to 4 spotlight panels for Overview (favoring visual charts, forming a balanced 2x2 grid)
        int PanelOverviewRank(WorkspacePanel p)
        {
            var isEmpty = p.Rows.Count == 0 && p.Bars is not { Count: > 0 } && p.Movement is not { Count: > 0 } && p.TrendSeries is not { Count: > 0 } && p.Calendar is null;
            if (isEmpty) return 999;
            return p.Title switch
            {
                "Workforce movement" => 10,
                "Learning & compliance" => 14,
                "Appraisal cycle progress" => 16,
                "Payroll trend" => 18,
                "Recruitment pipeline" => 22,
                "Team KPI & appraisals" => 26,
                "Asset custody & exits" => 30,
                "Corporate & site KPI attainment" => 32,
                "360° & peer feedback rounds" => 35,
                "My requests" => 40,
                "My training" => 42,
                "My KPI & appraisal" => 44,
                "Coming up" => 46,
                "Team availability" => 48,
                "Team training" => 50,
                "Compensation review queue" => 52,
                _ => 80
            };
        }
        var combinedPanels = Panels.Select((p, i) => (List: Panels, Index: i, Panel: p))
            .Concat(MorePanels.Select((p, i) => (List: MorePanels, Index: i, Panel: p)))
            .Where(x => PanelOverviewRank(x.Panel) < 999)
            .OrderBy(x => PanelOverviewRank(x.Panel))
            .Take(4)
            .ToList();
        foreach (var pick in combinedPanels)
            pick.List[pick.Index] = pick.Panel with { DefaultOverview = true };

        var sectionDefs = new (string Key, string Label)[]
        {
            ("my-space", "My Space"),
            ("my-team", "My Team"),
            ("hr", "HR & Operations"),
            ("payroll", "Payroll & Finance")
        };
        int CountSectionWidgets(string key) =>
            (CalendarPanel?.Section == key ? 1 : 0)
            + Actions.Count(a => a.Section == key)
            + Metrics.Count(m => m.Section == key)
            + AttentionPanels.Count(p => p.Section == key)
            + Panels.Count(p => p.Section == key)
            + MorePanels.Count(p => p.Section == key);
        var activeSections = sectionDefs
            .Where(s => CountSectionWidgets(s.Key) > 0)
            .Select(s => new WorkspaceTab(s.Key, s.Label, sectionActions.GetValueOrDefault(s.Key), sectionOverdue.GetValueOrDefault(s.Key)))
            .ToList();
        if (activeSections.Count > 1)
        {
            Tabs.Add(new("overview", "Overview", activeSections.Sum(s => s.ActionCount), activeSections.Any(s => s.HasOverdue)));
            Tabs.AddRange(activeSections);
        }
    }

    public static string WidgetKey(string kind, string title) =>
        $"{kind}:{System.Text.RegularExpressions.Regex.Replace(title.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-')}";

    public static string SectionLabel(string section) => section switch
    {
        "my-space" => "My Space",
        "my-team" => "My Team",
        "hr" => "HR & Operations",
        "payroll" => "Payroll & Finance",
        _ => "Overview"
    };

    private sealed class RequestRow
    {
        public int Id { get; init; }
        public required string Title { get; init; }
        public DateTime Submitted { get; init; }
        public string? Status { get; init; }
    }
}
