using System.Globalization;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

public sealed record WorkspaceItem(string Title, string Meta, string Status, string Module, string Icon = "calendar", string? Value = null);
public sealed record WorkspaceBar(string Label, decimal First, decimal Second = 0);
public sealed record WorkspacePanel(string Title, string Module, IReadOnlyList<WorkspaceItem> Rows, IReadOnlyList<WorkspaceBar>? Bars = null, bool Paired = false, IReadOnlyList<WorkspaceBar>? Movement = null, string? MovementModule = null);

public sealed partial class RoleModel
{
    public string GreetingName { get; private set; } = "";
    public DateOnly? DashboardDate { get; private set; }
    public List<WorkspacePanel> AttentionPanels { get; } = [];
    public List<WorkspaceItem> Metrics { get; } = [];
    public List<WorkspaceItem> Actions { get; } = [];
    public List<WorkspacePanel> Panels { get; } = [];
    public List<WorkspacePanel> MorePanels { get; } = [];

    private async Task LoadWorkspaceAsync(CancellationToken ct)
    {
        var company = companyContext.CompanyId;
        if (company is not long companyId) return;
        var today = await companyTime.GetTodayAsync(ct);
        DashboardDate = today;
        var day = today.ToDateTime(TimeOnly.MinValue);
        var horizon = day.AddDays(60);
        var month = new DateOnly(today.Year, today.Month, 1);
        var nextMonth = month.AddMonths(1);
        var employees = db.Employees.AsNoTracking().Where(e => e.CompanyId == companyId && e.DeletedAt == null);
        var me = await employees.FirstOrDefaultAsync(e => e.Id == EmployeeId, ct);
        GreetingName = me?.PreferredName ?? me?.FullName ?? "";
        var grants = new Dictionary<string, ModuleAccess?>(StringComparer.OrdinalIgnoreCase);
        async Task<ModuleAccess?> Access(string slug)
        {
            if (!grants.TryGetValue(slug, out var grant))
                grants[slug] = grant = await navigation.GetModuleAccessAsync(User, slug, ct);
            return grant;
        }

        static bool Company(ModuleAccess? grant) => grant?.DataScope is "COMPANY" or "ORGANIZATION";
        void Metric(string title, string value, string meta, string module, string icon, string status = "") =>
            Metrics.Add(new(title, meta, status, module, icon, value));
        static string Number(int value) => value.ToString("N0");
        static string Date(DateOnly value) => value.ToString("d MMM yyyy");
        static string Money(decimal value) => "MYR " + value.ToString("N2");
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
            if (allowed.Count == 0) return [];
            var requests = db.ApprovalFlowRequests.AsNoTracking().Where(r => r.CompanyId == companyId &&
                r.Status == ApprovalStatuses.Pending && allowed.Contains(r.ProcessCode));
            if (companyQueue)
            {
                var counts = await requests.GroupBy(r => r.ProcessCode)
                    .Select(g => new { Process = g.Key, Count = g.Count() }).ToDictionaryAsync(r => r.Process, r => r.Count, ct);
                return allowed.Select(p => new WorkspaceItem(approvalModules[p].Name,
                    $"{counts.GetValueOrDefault(p)} pending", counts.GetValueOrDefault(p) > 0 ? "Pending" : "", approvalModules[p].Slug, "clock")).ToList();
            }
            var account = await approvals.GetContextAsync(UserId, ct, companyId);
            var inbox = await approvals.GetInboxAsync(companyId, account, ct,
                approvalModules.Keys.Append(ApprovalProcess.Bonus).Except(allowed).ToArray());
            return inbox.Where(item => allowed.Contains(item.Request.ProcessCode))
                .OrderBy(item => item.Request.SubmittedAt).ThenBy(item => item.Request.Id)
                .Select(item =>
                {
                    var days = Math.Max(0, (day - item.Request.SubmittedAt.Date).Days);
                    var status = days switch { 0 => "Submitted today", 1 => "1 day waiting", _ => $"{days} days waiting" };
                    var detail = System.Text.RegularExpressions.Regex.Replace(item.Request.Summary, @"\b\d{1,2}/\d{1,2}/\d{4}\b",
                        match => DateOnly.TryParseExact(match.Value, ["d/M/yyyy", "dd/MM/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                            ? Date(date) : match.Value);
                    return new WorkspaceItem(item.ApplicantName, detail, status, approvalModules[item.Request.ProcessCode].Slug, "clock");
                }).ToList();
        }

        async Task<List<(DateOnly Due, WorkspaceItem Row)>> Appraisals(string module, IQueryable<Employee> scope)
        {
            var ids = scope.Select(e => e.Id);
            var tasks = await db.Set<AppraisalTask>().AsNoTracking()
                .Where(t => t.CompanyId == companyId && ids.Contains(t.EmployeeId) &&
                    t.Status != "CANCELLED" && t.Status != "COMPLETED" && t.FirstSubmittedAt == null)
                .OrderBy(t => t.DueDate).Take(5).Select(t => new { t.Title, t.DueDate }).ToListAsync(ct);
            return tasks.Select(t => (t.DueDate, new WorkspaceItem(t.Title, Date(t.DueDate),
                t.DueDate < today ? "Overdue" : "Pending", module, "check"))).ToList();
        }

        {
            var queue = await ApprovalRows();
            string? queueModule = queue.FirstOrDefault()?.Module;
            if (queueModule is null)
                foreach (var target in approvalModules.Values)
                    if ((await Access(target.Slug))?.CanApprove == true) { queueModule = target.Slug; break; }
            if (queueModule is not null)
            {
                Metric("Approvals waiting for me", Number(queue.Count), queue.FirstOrDefault()?.Status ?? "No approvals waiting", queueModule, "clock", queue.Count > 0 ? "Pending" : "");
                AttentionPanels.Add(new("My approval queue", queueModule, queue.Take(5).ToArray()));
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
                if (grant.CanCreate) Actions.Add(new(label, "", "", module, icon));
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
                    recent.Add((request.Submitted, request.Id, new(request.Title, metadata, request.Status ?? "", module, icon)));
                }
            }
            if (await Access("my-leave") is not null)
            {
                var period = await years.GetPeriodAsync(companyId, day, ct);
                var annual = await (from balance in db.LeaveBalances.AsNoTracking()
                                    join type in db.LeaveTypes.AsNoTracking() on balance.LeaveTypeID equals type.LeaveTypeID
                                    where balance.EmployeeID == me.Id && balance.Year == period.Label &&
                                        type.CompanyId == companyId && type.IsActive && type.Name == "Annual Leave"
                                    select (decimal?)(balance.TotalDays - balance.UsedDays)).FirstOrDefaultAsync(ct);
                Metric("Annual leave available", annual is decimal amount ? Math.Max(0, amount).ToString("0.##") : "—", $"Leave year {period.Label}", "my-leave", "calendar");
                var approved = await db.LeaveApplications.AsNoTracking().Where(x => x.UserId == UserId.ToString() &&
                    (x.CompanyId == companyId || x.CompanyId == null) && x.Status == "Approved" && x.ToDate >= day && x.FromDate <= horizon)
                    .OrderBy(x => x.FromDate).Take(5).ToListAsync(ct);
                upcoming.AddRange(approved.Select(x => (x.FromDate < day ? day : x.FromDate, new WorkspaceItem(x.LeaveType,
                    x.FromDate < day ? $"Through {x.ToDate:d MMM yyyy}" : $"Starts {x.FromDate:d MMM yyyy}",
                    "Approved", "my-leave"))));
            }
            if (pendingModule is not null)
            {
                Metric("My pending requests", Number(pending), $"{recent.Select(x => x.Row.Module).Distinct().Count()} request types with recent activity", pendingModule, "clock", pending > 0 ? "Pending" : "");
                Panels.Add(new("My requests", pendingModule, recent.OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).Take(5).Select(x => x.Row).ToArray()));
            }
            if (await Access("my-payslip") is not null)
            {
                Actions.Add(new("View payslip", "", "", "my-payslip", "download"));
                var pay = await (from p in db.Payslips.AsNoTracking()
                                 join r in db.PayrollRuns.AsNoTracking() on p.PayrollRunID equals r.PayrollRunID
                                 where p.EmployeeID == me.Id && r.CompanyId == companyId &&
                                     (r.Status == "Approved" || r.Status == "Paid" || r.Status == "Bank File Sent" || r.Status == "Bank File Generated")
                                 orderby r.PayDate descending, r.PayrollRunID descending
                                 select new { p.NetPay, r.PayPeriod }).FirstOrDefaultAsync(ct);
                Metric("Latest payslip", pay is null ? "—" : Money(pay.NetPay), pay?.PayPeriod ?? "No payslip available", "my-payslip", "download");
            }
            if (await Access("company-calendar") is not null)
            {
                var holidays = await db.PublicHolidays.AsNoTracking().Where(h => h.CompanyId == companyId &&
                    (h.BranchId == null || h.BranchId == me.BranchId) && (h.IsRecurringYearly || h.Date >= day)).ToListAsync(ct);
                foreach (var holiday in holidays)
                {
                    var date = holiday.Date;
                    if (holiday.IsRecurringYearly)
                    {
                        date = new DateTime(day.Year, date.Month, 1).AddDays(Math.Min(date.Day, DateTime.DaysInMonth(day.Year, date.Month)) - 1);
                        if (date < day) date = date.AddYears(1);
                    }
                    upcoming.Add((date, new(holiday.Name.Length > 0 ? char.ToUpper(holiday.Name[0]) + holiday.Name[1..] : holiday.Name, date.ToString("d MMM yyyy"), "Holiday", "company-calendar")));
                }
            }
            if (await Access(AppraisalTaskService.PersonalSlug) is not null)
                upcoming.AddRange((await Appraisals(AppraisalTaskService.PersonalSlug, mine)).Select(x =>
                    (x.Due.ToDateTime(TimeOnly.MinValue), x.Row)));
            var comingUp = upcoming.Where(x => x.Date >= day && x.Date <= horizon &&
                    !System.Text.RegularExpressions.Regex.IsMatch(x.Row.Title.Trim(), @"^(test|placeholder|dummy)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                .OrderBy(x => x.Date).Take(5).Select(x => x.Row).ToArray();
            var upcomingModule = comingUp.FirstOrDefault()?.Module;
            if (upcomingModule is null)
                foreach (var module in new[] { "my-leave", "company-calendar", AppraisalTaskService.PersonalSlug })
                    if (await Access(module) is not null) { upcomingModule = module; break; }
            if (upcomingModule is not null)
                Panels.Add(new("Coming up", upcomingModule, comingUp));
        }

        if (me is not null)
        {
            if (await Access("team-leave") is not null)
            {
                var branchTeam = team.Where(e => e.BranchId == me.BranchId);
                var coverage = await LeaveCoverage.ReadAsync(db, calendar, companyId, branchTeam, (date, leave) => new { date, leave.Id, leave.UserId, leave.EmployeeName, leave.FromDate, leave.ToDate }, ct);
                var away = coverage.Where(x => x.date.Date == day).Select(x => x.UserId).Distinct().Count();
                Metric("Team members on leave today", $"{away} of {await branchTeam.CountAsync(ct)}", "Direct reports at your site", "team-leave", "users");
                Panels.Add(new("Team availability", "team-leave", coverage.Where(x => x.date >= day).DistinctBy(x => x.Id)
                    .OrderBy(x => x.date).Take(5).Select(x => new WorkspaceItem(x.EmployeeName,
                        $"{x.FromDate:d MMM yyyy} – {x.ToDate:d MMM yyyy}", x.date == day ? "Away today" : "Approved", "team-leave")).ToArray()));
            }
            var followups = new List<(DateOnly Due, WorkspaceItem Row)>();
            if (await Access("team-employee-list") is not null)
            {
                var due = team.Where(e => e.EmploymentStatus!.ValueCode == "PROBATION" &&
                    e.ProbationEndDate >= today && e.ProbationEndDate <= today.AddDays(30));
                Metric("Team probation reviews", Number(await due.CountAsync(ct)), "Due in the next 30 days", "team-employee-list", "calendar");
                followups.AddRange((await due.OrderBy(e => e.ProbationEndDate).Take(5).ToListAsync(ct)).Select(e =>
                    (e.ProbationEndDate!.Value, new WorkspaceItem(e.FullName ?? "", $"Probation · {Date(e.ProbationEndDate.Value)}", "Pending", "team-employee-list"))));
            }
            if (await Access(AppraisalTaskService.TeamSlug) is not null) followups.AddRange(await Appraisals(AppraisalTaskService.TeamSlug, team));
            if (followups.Count > 0 || await Access("team-employee-list") is not null)
                MorePanels.Add(new("Team follow-ups", followups.FirstOrDefault().Row?.Module ?? "team-employee-list", followups.OrderBy(x => x.Due).Take(5).Select(x => x.Row).ToArray()));
        }

        var directory = Company(await Access("employee-list"));
        var exitsAccess = Company(await Access(RetiredModuleSlugs.EmployeeExitSlug));
        var exits = from exit in db.EmployeeExits.AsNoTracking()
                    join e in employees on exit.EmployeeId equals e.Id
                    where exit.DeletedAt == null
                    select new { Exit = exit, e.FullName };
        if (directory)
        {
            Metric("Active headcount", Number(await companyActive.CountAsync(ct)), "Current company", "employee-list", "users");
            var joiners = employees.Where(e => e.DateOfJoining >= month && e.DateOfJoining < nextMonth && e.DateOfJoining <= today);
            Metric("New joiners this month", Number(await joiners.CountAsync(ct)), month.ToString("MMMM yyyy"), "employee-list", "user-plus");
            {
                var probation = companyActive.Where(e => e.EmploymentStatus!.ValueCode == "PROBATION" && e.ProbationEndDate <= today.AddDays(30));
                var overdue = await probation.AnyAsync(e => e.ProbationEndDate < today, ct);
                Metric("Company probation reviews due", Number(await probation.CountAsync(ct)), overdue ? "Includes overdue reviews" : "Due within 30 days", "employee-list", "clock", overdue ? "Overdue" : "");
                var items = new List<(DateOnly Due, WorkspaceItem Row)>();
                foreach (var e in await probation.OrderBy(e => e.ProbationEndDate).Take(5).ToListAsync(ct))
                    items.Add((e.ProbationEndDate!.Value, new(e.FullName ?? "", $"Probation review · {Date(e.ProbationEndDate.Value)}", e.ProbationEndDate < today ? "Overdue" : "Pending", "employee-list")));
                foreach (var e in await joiners.OrderBy(e => e.DateOfJoining).Take(5).ToListAsync(ct))
                    items.Add((e.DateOfJoining, new(e.FullName ?? "", $"New joiner · {Date(e.DateOfJoining)}", "Info", "employee-list", "user-plus")));
                if ((await Access("employee-list"))?.CanViewSensitive == true)
                {
                    var passes = await (from p in db.EmployeePersonalProfiles.AsNoTracking() join e in companyActive on p.EmployeeId equals e.Id
                        where p.WorkPassExpiryDate >= today && p.WorkPassExpiryDate <= today.AddDays(30)
                        orderby p.WorkPassExpiryDate select new { p.WorkPassExpiryDate, e.FullName }).Take(5).ToListAsync(ct);
                    foreach (var p in passes)
                        items.Add((p.WorkPassExpiryDate!.Value, new(p.FullName ?? "", $"Work pass expires · {Date(p.WorkPassExpiryDate.Value)}", "Pending", "employee-list")));
                }
                if (exitsAccess)
                    foreach (var e in await exits.Where(x => x.Exit.CompletedAt == null && x.Exit.LastWorkingDate >= today)
                        .OrderBy(x => x.Exit.LastWorkingDate).Take(5).ToListAsync(ct))
                        items.Add((e.Exit.LastWorkingDate!.Value, new(e.FullName ?? "", $"Upcoming exit · {Date(e.Exit.LastWorkingDate.Value)}", "Info", RetiredModuleSlugs.EmployeeExitSlug)));
                AttentionPanels.Add(new("HR follow-ups", "employee-list", items.OrderBy(x => x.Due).Take(5).Select(x => x.Row).ToArray()));
            }
            {
                var byDepartment = await (from e in companyActive join d in db.Departments.AsNoTracking() on e.DepartmentId equals d.Id into dept
                    from d in dept.DefaultIfEmpty() group e by d == null ? "Unassigned" : d.DepartmentName into g
                    orderby g.Count() descending, g.Key select new WorkspaceBar(g.Key, g.Count(), 0)).ToListAsync(ct);
                var start = month.AddMonths(-5);
                var joins = await employees.Where(e => e.DateOfJoining >= start && e.DateOfJoining <= today).Select(e => e.DateOfJoining).ToListAsync(ct);
                List<DateOnly> departures = exitsAccess ? await exits.Where(x => x.Exit.CompletedAt != null &&
                    x.Exit.LastWorkingDate >= start && x.Exit.LastWorkingDate <= today).Select(x => x.Exit.LastWorkingDate!.Value).ToListAsync(ct) : [];
                var movement = Enumerable.Range(0, 6).Select(i => start.AddMonths(i)).Select(m => new WorkspaceBar(m.ToString("MMM yyyy"),
                    joins.Count(d => d >= m && d < m.AddMonths(1)), departures.Count(d => d >= m && d < m.AddMonths(1)))).ToArray();
                MorePanels.Add(new("Workforce movement", "employee-list", [], byDepartment, exitsAccess, movement,
                    exitsAccess ? RetiredModuleSlugs.EmployeeExitSlug : "employee-list"));
                if (exitsAccess) Metric("Exits this month", Number(departures.Count(d => d >= month)), month.ToString("MMMM yyyy"), RetiredModuleSlugs.EmployeeExitSlug, "user-minus");
            }
        }

        {
            var queues = await ApprovalRows(companyQueue: true);
            if (queues.Count > 0) AttentionPanels.Add(new("Company approval queues", queues[0].Module, queues));
            if (Company(await Access("fiscal-year-setup")))
            {
                var period = await years.GetPeriodAsync(companyId, day, ct);
                var rows = new List<WorkspaceItem>
                {
                    new("Current leave year", $"{period.Start:d MMM yyyy} – {period.End:d MMM yyyy}", "Info", "fiscal-year-setup"),
                    new("Carryover cutoff", $"{period.End:d MMM yyyy}", "Info", "fiscal-year-setup")
                };
                if (await db.Set<FiscalYearSetting>().AnyAsync(f => f.CompanyId == companyId && f.CarryElectionEnabled, ct))
                {
                    var choices = db.Set<LeaveCarryForwardElection>().Where(e => e.CompanyId == companyId && e.FromYear == period.Label);
                    var missing = await (from balance in db.LeaveBalances
                                         join type in db.LeaveTypes on balance.LeaveTypeID equals type.LeaveTypeID
                                         join employee in employees on balance.EmployeeID equals employee.Id
                                         where balance.Year == period.Label && employee.IsActive && type.IsActive && type.IsPaid &&
                                             type.CarryForwardAllowed && balance.TotalDays > balance.UsedDays &&
                                             !choices.Any(e => e.EmployeeId == employee.Id && e.LeaveTypeId == type.LeaveTypeID)
                                         select balance.BalanceID).CountAsync(ct);
                    rows.Add(new("Pending carryover choices", Number(missing), missing > 0 ? "Pending" : "Info", "fiscal-year-setup"));
                }
                MorePanels.Add(new("Leave administration", "fiscal-year-setup", rows));
            }
        }
        if (await Access("payroll-records") is { CanViewSensitive: true } payrollAccess && Company(payrollAccess))
        {
            var payroll = await db.PayrollRuns.AsNoTracking().Where(r => r.CompanyId == companyId && r.Status == "Paid")
                .OrderByDescending(r => r.PayPeriod).ThenByDescending(r => r.PayDate).Take(5).ToListAsync(ct);
            Metric("Latest finalized payroll total", payroll.Count == 0 ? "—" : Money(payroll[0].TotalNetPayout),
                payroll.Count == 0 ? "No paid payroll runs" : $"{payroll[0].PayPeriod} · Net payout", "payroll-records", "download");
            MorePanels.Add(new("Payroll trend", "payroll-records", [], payroll
                .Select(r => new WorkspaceBar(DateTime.TryParseExact(r.PayPeriod, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var period) ? period.ToString("MMM yyyy") : r.PayPeriod, r.TotalNetPayout)).Reverse().ToArray()));
        }

        if (Company(await Access(RecruitmentModuleSlugs.Vacancies)))
        {
            var vacancies = db.Set<JobVacancy>().AsNoTracking().Where(v => v.CompanyId == companyId && v.DeletedAt == null && v.IsActive);
            var open = await vacancies.CountAsync(ct);
            Metric("Open vacancies", Number(open), "Active openings", RecruitmentModuleSlugs.Vacancies, "briefcase");
            IReadOnlyList<WorkspaceBar>? stages = null;
            if (Company(await Access(RecruitmentModuleSlugs.Candidates)))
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
            MorePanels.Add(new("Recruitment pipeline",
                stages is null ? RecruitmentModuleSlugs.Vacancies : RecruitmentModuleSlugs.Candidates,
                [new("Open vacancies", Number(open), "Info", RecruitmentModuleSlugs.Vacancies, "briefcase")], stages));
        }
    }

    private sealed class RequestRow
    {
        public int Id { get; init; }
        public required string Title { get; init; }
        public DateTime Submitted { get; init; }
        public string? Status { get; init; }
    }
}
