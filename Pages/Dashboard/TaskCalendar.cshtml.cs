using HrmsLogin.Services.Localization;
using System.Globalization;
using System.Security.Cryptography;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

public sealed record CalendarCard(long? Id, string Title, DateOnly Due, string Status, string Priority,
    long EmployeeId, long? AssignerId, string? Version, AppraisalMilestone? Milestone = null)
{
    public bool Personal => Id.HasValue && AssignerId == null;
}

[Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(30_000_000), RequestFormLimits(MultipartBodyLengthLimit = 30_000_000)]
public sealed class TaskCalendarModel(HrmsDbContext db, AppraisalAuthorization authorization,
    INavigationPermissionService navigation, ICompanyTimeService time, AppraisalTaskService tasks,
    IDataProtectionProvider protection, IRecruitmentFileScanner scanner, IConfiguration config,
    IWebHostEnvironment environment) : PageModel
{
    private ITimeLimitedDataProtector Downloads => protection.CreateProtector("AppraisalTaskDownload/v1").ToTimeLimitedDataProtector();
    public AppraisalActor Actor { get; private set; } = null!;
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool Team => Section == AppraisalTaskService.TeamSlug;
    public string Section => RouteData.Values["section"]?.ToString() ?? "";
    public bool Ready { get; private set; }
    public bool Enabled => Ready && config.GetValue<bool>("KpiAppraisal:Enabled");
    public bool CanCreate => Enabled && Actor.Access.CanCreate && (!Team || Scope.Count > 0);
    public bool CanEdit => Enabled && Actor.Access.CanEdit;
    public bool CanApprove => Enabled && Actor.Access.CanApprove;
    public DateOnly Today { get; private set; }
    public DateOnly Anchor { get; private set; }
    public DateOnly GridStart { get; private set; }
    public DateOnly GridEnd { get; private set; }
    public DateOnly RangeStart { get; private set; }
    public DateOnly RangeEnd { get; private set; }
    public DateOnly Previous { get; private set; }
    public DateOnly Next { get; private set; }
    public DateOnly DefaultTaskDate => Draft is { Year: >= 1900 and <= 9997 } day ? day : Anchor;
    public List<CalendarCard> Cards { get; private set; } = [];
    public List<TaskPerson> People { get; private set; } = [];
    public HashSet<long> EmployeesWithActiveLogins { get; private set; } = [];
    public List<AppraisalCycle> Cycles { get; private set; } = [];
    public List<(long Id, long CycleId, long? EmployeeId, string Title)> Goals { get; private set; } = [];
    public List<AppraisalTaskFile> Files { get; private set; } = [];
    public List<AppraisalTaskComment> Comments { get; private set; } = [];
    public Dictionary<long, string> CommentAuthors { get; private set; } = [];
    public AppraisalTask? Selected { get; private set; }
    public AppraisalMilestone? SelectedMilestone { get; private set; }
    public string? MilestoneReviewSection { get; private set; }
    public string? LinkedGoal { get; private set; }
    public TaskScoreBreakdown? Score { get; private set; }
    public HashSet<long> Scope { get; private set; } = [];
    [BindProperty(SupportsGet = true)] public DateOnly? Date { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? Draft { get; set; }
    [BindProperty(SupportsGet = true)] public string? View { get; set; } = "Month";
    [BindProperty(SupportsGet = true)] public long? Person { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public long? Cycle { get; set; }
    [BindProperty(SupportsGet = true)] public long? Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Milestone { get; set; }
    [BindProperty(SupportsGet = true)] public long? Review { get; set; }
    [BindProperty] public TaskCalendarInput Input { get; set; } = new();
    [TempData] public string? Message { get; set; }

    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string Label(string status) => status switch
    {
        "TODO" => "To do", "IN_PROGRESS" => "In progress", "SUBMITTED" => "Submitted", "APPROVED" => "Approved",
        "RETURNED" => "Returned for rework", "CANCELLED" => "Cancelled", "OVERDUE" => "Overdue", _ => status
    };
    public bool Overdue(CalendarCard card) => card.Due < Today && AppraisalTaskService.IsOpen(card.Status);
    public string Link(DateOnly? date = null, string? view = null, long? id = null, AppraisalMilestone? milestone = null, DateOnly? draft = null) =>
        Url.Page("/Dashboard/TaskCalendar", new { roleDashboard = Definition.Slug, section = Section,
            Date = Iso(date ?? Anchor), View = view ?? View, Person, Status, Cycle, Id = id,
            Review = milestone?.AppraisalId, Milestone = milestone?.Section, Draft = draft is { } day ? Iso(day) : null })!;
    public string FileLink(long file) => Url.Page("/Dashboard/TaskCalendar", "Download",
        new { roleDashboard = Definition.Slug, section = Section, token = Downloads.Protect(
            FormattableString.Invariant($"{Actor.UserId}:{Actor.CompanyId}:{file}"), TimeSpan.FromMinutes(10)) })!;

    private async Task AuthorizeAsync(CancellationToken ct)
    {
        if (!AppraisalTaskService.IsCalendar(Section)) throw new UnauthorizedAccessException();
        Actor = await authorization.DemandAsync(Section, ct);
        Scope = await tasks.ScopeAsync(Actor, ct);
        Ready = await AppraisalTaskService.ReadyAsync(db, ct);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Definition = await navigation.GetDefinitionAsync(User, ct) ?? throw new UnauthorizedAccessException();
        Today = await time.GetTodayAsync(ct);
        Anchor = Date is { Year: >= 1901 and <= 9997 } date ? date : Today;
        View = View is "Week" or "Agenda" ? View : "Month";
        RangeStart = View switch
        {
            "Week" => Anchor.AddDays(-((int)Anchor.DayOfWeek + 6) % 7),
            "Agenda" => Anchor,
            _ => new DateOnly(Anchor.Year, Anchor.Month, 1)
        };
        RangeEnd = View switch { "Week" => RangeStart.AddDays(6), "Agenda" => Anchor.AddDays(29), _ => RangeStart.AddMonths(1).AddDays(-1) };
        GridStart = View == "Month" ? RangeStart.AddDays(-((int)RangeStart.DayOfWeek + 6) % 7) : RangeStart;
        GridEnd = View == "Month" ? RangeEnd.AddDays((7 - (int)RangeEnd.DayOfWeek) % 7) : RangeEnd;
        Previous = View switch { "Week" => Anchor.AddDays(-7), "Agenda" => Anchor.AddDays(-30), _ => Anchor.AddMonths(-1) };
        Next = View switch { "Week" => Anchor.AddDays(7), "Agenda" => Anchor.AddDays(30), _ => Anchor.AddMonths(1) };
        if (!Ready) return;
        var people = await AppraisalTaskService.PeopleAsync(db, Actor.CompanyId, ct);
        People = people.Where(x => Scope.Contains(x.Id)).ToList();
        if (Team) EmployeesWithActiveLogins = await tasks.EmployeesWithActiveLoginsAsync(Actor.CompanyId, Scope, ct);
        var employees = Person.HasValue && Team ? Scope.Where(x => x == Person).ToHashSet() : Scope;
        var visible = tasks.Visible(Actor, Scope).AsNoTracking();
        var rows = await visible.Where(x => employees.Contains(x.EmployeeId) && (Cycle == null || x.CycleId == Cycle)
            && (x.DueDate >= GridStart && x.DueDate <= GridEnd
                || x.DueDate <= Today.AddDays(7) && (x.Status == "TODO" || x.Status == "IN_PROGRESS" || x.Status == "RETURNED")
                || Team && x.Status == "SUBMITTED"))
            .OrderBy(x => x.DueDate).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.Title, x.DueDate, x.Status, x.Priority, x.EmployeeId, x.AssignerId, x.Version }).ToListAsync(ct);
        Cards = rows.Select(x => new CalendarCard(x.Id, x.Title, x.DueDate, x.Status, x.Priority, x.EmployeeId,
            x.AssignerId, Convert.ToBase64String(x.Version))).ToList();
        var milestones = await AppraisalTaskService.MilestonesAsync(db, Actor.CompanyId, employees.ToArray(), ct, Cycle);
        Cards.AddRange(milestones.Select(x => new CalendarCard(null, x.Title, x.Due,
            x.CompletedAt != null ? "APPROVED" : "TODO", "NORMAL", x.EmployeeId, null, null, x)));
        if (Status == "OVERDUE") Cards = Cards.Where(Overdue).ToList();
        else if (!string.IsNullOrWhiteSpace(Status)) Cards = Cards.Where(x => x.Status == Status).ToList();
        foreach (var person in people) CommentAuthors[person.Id] = person.Name;
        Cycles = await db.Set<AppraisalCycle>().AsNoTracking().Where(x => x.CompanyId == Actor.CompanyId && x.DeletedAt == null
            && x.WorkflowVersion == 2 && (x.WorkflowState == "OPEN" || x.WorkflowState == "CLOSED"))
            .OrderByDescending(x => x.WorkflowState == "OPEN").ThenByDescending(x => x.PeriodStart).ToListAsync(ct);
        if (Team && CanCreate)
        {
            var goals = await (from g in db.Set<AppraisalGoal>().AsNoTracking()
                               join v in db.Set<AppraisalGoalVersion>().AsNoTracking() on g.PublishedVersionId equals v.Id
                               where g.CompanyId == Actor.CompanyId && g.DeletedAt == null && g.ArchivedAt == null
                                   && (g.Kind == "CORPORATE" || Scope.Contains(g.OwnerEmployeeId))
                               orderby v.Title
                               select new { g.Id, g.CycleId, EmployeeId = g.Kind == "CORPORATE" ? (long?)null : g.OwnerEmployeeId, v.Title }).ToListAsync(ct);
            Goals = goals.Select(x => (x.Id, x.CycleId, x.EmployeeId, x.Title)).ToList();
        }
        if (!Team && (Cycle ?? Cycles.FirstOrDefault(x => x.WorkflowState == "OPEN" && x.PeriodStart <= Today)?.Id) is long selectedCycle
            && Cycles.Any(x => x.Id == selectedCycle))
        {
            var now = await time.GetNowAsync(ct);
            Score = await AppraisalTaskService.ScoreAsync(db, Actor.CompanyId, selectedCycle, Actor.EmployeeId!.Value,
                now, await time.GetTimeZoneAsync(ct), ct);
        }
        if (Review.HasValue)
        {
            SelectedMilestone = milestones.FirstOrDefault(x => x.AppraisalId == Review && x.Section == Milestone);
            if (!Team && SelectedMilestone is { } selected)
            {
                var source = await navigation.GetModuleAccessAsync(User, selected.Section, ct);
                var workspace = AppraisalAuthorization.ReviewWorkspace(selected.Section);
                var main = workspace == null ? null : await navigation.GetModuleAccessAsync(User, workspace, ct);
                MilestoneReviewSection = main != null && (source == null || AppraisalAuthorization.CoversReviewAccess(main, source))
                    ? workspace : source != null ? selected.Section : null;
            }
        }
        if (Id is not long id) return;
        Selected = await visible.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new UnauthorizedAccessException();
        Files = await db.Set<AppraisalTaskFile>().AsNoTracking().Where(x => x.AppraisalTaskId == id).OrderBy(x => x.Id)
            .Select(x => new AppraisalTaskFile { Id = x.Id, Name = x.Name, Submission = x.Submission }).ToListAsync(ct);
        Comments = await db.Set<AppraisalTaskComment>().AsNoTracking().Where(x => x.AppraisalTaskId == id).OrderByDescending(x => x.Id).Take(100).ToListAsync(ct);
        if (Selected.GoalId is long goalId)
            LinkedGoal = await (from g in db.Set<AppraisalGoal>()
                                join v in db.Set<AppraisalGoalVersion>() on g.PublishedVersionId equals v.Id
                                where g.Id == goalId && g.CompanyId == Actor.CompanyId
                                select v.Title).SingleOrDefaultAsync(ct);
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        try { await AuthorizeAsync(ct); await LoadAsync(ct); return Page(); }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            await AuthorizeAsync(ct);
            if (!Enabled) return Forbid();
            if (!ModelState.IsValid) throw new AppraisalRuleException(Loc.T("Check the task fields and try again."));
            AppraisalAuthorization.Operation(Actor, Input.Operation == "create" ? "create"
                : Input.Operation is "approve" or "return" or "reopen" ? "approve" : "edit");
            var acceptsFiles = Team && Input.Operation == "create" || !Team && Input.Operation == "submit";
            if (Input.Files.Count > 0 && !acceptsFiles) throw new AppraisalRuleException(Loc.T("Files are unavailable for this action."));
            if (Input.Operation == "create" && Team && Input.Assignees.Any(x => !Scope.Contains(x))) return Forbid();
            if (Input.Operation != "create" && !await tasks.Visible(Actor, Scope).AnyAsync(x => x.Id == Input.Id, ct)) return Forbid();
            var files = await ReadUploadsAsync(ct);
            var result = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
                var actor = await authorization.DemandAsync(Section, ct);
                var id = await tasks.SaveAsync(actor, Input, files, ct);
                await tx.CommitAsync(ct);
                return id;
            });
            Message = "Task updated.";
            return RedirectToPage(new { Date, View, Person, Status, Cycle, Id = result });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (DbUpdateConcurrencyException) { ModelState.AddModelError("", Loc.T("This task changed. Reload it before continuing.")); }
        catch (AppraisalRuleException ex) { ModelState.AddModelError("", ex.Message); }
        await LoadAsync(ct);
        Response.StatusCode = 400;
        return Page();
    }

    private async Task<List<TaskFileInput>> ReadUploadsAsync(CancellationToken ct)
    {
        var max = Math.Clamp(config.GetValue<long>("KpiAppraisal:Tasks:MaxFileBytes", 10_000_000), 1, 25_000_000);
        if (Input.Files.Count > 10 || Input.Files.Any(x => x.Length <= 0 || x.Length > max)
            || Input.Files.Sum(x => x.Length) > 25_000_000)
            throw new AppraisalRuleException(Loc.T("Check attachment sizes. The limit is {0} bytes per file, 25 MB total and 10 files.", max));
        var files = new List<TaskFileInput>();
        if (Input.Files.Count == 0) return files;
        var scannerConfigured = !string.IsNullOrWhiteSpace(config["Recruitment:Files:ScannerPath"]);
        var localOverride = environment.IsDevelopment() && config.GetValue<bool>("KpiAppraisal:Tasks:AllowUnscannedDevelopmentUploads");
        if (!scannerConfigured && !localOverride)
            throw new AppraisalRuleException(Loc.T("The attachment scanner is not configured. Contact your HRMS administrator."));
        foreach (var file in Input.Files)
        {
            var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
            name = new string(name.Where(x => !char.IsControl(x) && !char.IsSurrogate(x)
                && CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.Format && !"<>:\"|?*".Contains(x)).Take(150).ToArray()).Trim(' ', '.');
            var temp = Path.Combine(Path.GetTempPath(), "hrms-task-" + Guid.NewGuid().ToString("N"));
            try
            {
                await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (!OperatingSystem.IsWindows()) System.IO.File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    await file.CopyToAsync(stream, ct);
                }
                if (scannerConfigured && !await scanner.IsCleanAsync(temp, ct))
                    throw new AppraisalRuleException(Loc.T("The attachment did not pass the virus scan."));
                files.Add(new(string.IsNullOrEmpty(name) ? "attachment" : name, await System.IO.File.ReadAllBytesAsync(temp, ct)));
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception
                || ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                throw new AppraisalRuleException(Loc.T("Attachments could not be scanned or stored. Try again later."));
            }
            finally { System.IO.File.Delete(temp); }
        }
        return files;
    }

    public async Task<IActionResult> OnGetDownloadAsync(string token, CancellationToken ct)
    {
        try
        {
            await AuthorizeAsync(ct);
            if (!Ready || string.IsNullOrWhiteSpace(token)) return NotFound();
            var fields = Downloads.Unprotect(token).Split(':');
            if (fields.Length != 3 || !long.TryParse(fields[0], out var user) || user != Actor.UserId
                || !long.TryParse(fields[1], out var company) || company != Actor.CompanyId
                || !long.TryParse(fields[2], out var id)) return Forbid();
            var scope = tasks.Visible(Actor, Scope).Select(x => x.Id);
            var file = await db.Set<AppraisalTaskFile>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && scope.Contains(x.AppraisalTaskId), ct);
            if (file == null) return NotFound();
            Response.Headers.XContentTypeOptions = "nosniff";
            return File(file.Data, "application/octet-stream", file.Name);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (CryptographicException) { return NotFound(); }
    }
}
