using HrmsLogin.Services.Localization;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize, ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true), RequestFormLimits(ValueCountLimit = 4096), RequestSizeLimit(300000)]
public sealed class FeedbackModel(FeedbackService service, INavigationPermissionService navigation, ICompanyTimeService time) : PageModel
{
    public string Section => RouteData.Values["section"]?.ToString() ?? "";
    public bool IsHr => Section == "appraisal-360";
    public string Title => IsHr ? Loc.T("360° Appraisal") : Loc.T("Assigned to Me");
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public AppraisalActor Actor { get; private set; } = null!;
    public bool Ready { get; private set; }
    public DateOnly Today { get; private set; }
    public TimeZoneInfo Zone { get; private set; } = TimeZoneInfo.Utc;
    public bool Can(string operation) => operation switch { "create" => Actor.Access.CanCreate, "edit" => Actor.Access.CanEdit, "approve" => Actor.Access.CanApprove, _ => false };
    public string Local(DateTimeOffset date) => TimeZoneInfo.ConvertTime(date, Zone).ToString("dd MMM yyyy, HH:mm");
    [BindProperty(SupportsGet = true)] public long? CycleFilter { get; set; }
    [BindProperty(SupportsGet = true)] public bool Create { get; set; }
    public Dictionary<long,long[]> ParticipantCycles { get; private set; } = [];
    public bool CanViewCycle { get; private set; }
    [BindProperty(SupportsGet = true)] public long? Id { get; set; }
    [BindProperty(SupportsGet = true)] public long? Review { get; set; }
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }
    [BindProperty(SupportsGet = true)] public string? Kind { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public bool DueSoon { get; set; }
    public string AssignedLink(string? tab, string? kind, string? search, long? cycle, bool dueSoon = false) =>
        Url.Page("/Dashboard/Feedback", new { roleDashboard = Definition.Slug, section = Section, Tab = tab, Kind = kind, Search = search, CycleFilter = cycle, DueSoon = dueSoon ? true : (bool?)null })!;
    [BindProperty] public FeedbackEdit Input { get; set; } = new();
    [TempData] public string? Message { get; set; }
    public List<FeedbackRound> Rounds { get; private set; } = [];
    public Dictionary<long, FeedbackRoundCount> Counts { get; private set; } = [];
    public ILookup<long, FeedbackRoundParticipant> Participants { get; private set; } = Enumerable.Empty<FeedbackRoundParticipant>().ToLookup(p => p.RoundId);
    public List<AppraisalCycle> AllCycles { get; private set; } = [];
    public HashSet<string> EditableKinds { get; private set; } = [];
    public List<FeedbackTask> Tasks { get; private set; } = [];
    public List<FeedbackPerson> People { get; private set; } = [];
    public HashSet<long> FeedbackReviewerIds { get; private set; } = [];
    public List<AppraisalCycle> Cycles { get; private set; } = [];
    public List<FeedbackSummary> Summaries { get; private set; } = [];
    public FeedbackRound? Round { get; private set; }
    public FeedbackTask? Current { get; private set; }
    public string Person(long id) => People.FirstOrDefault(p => p.Id == id)?.Name ?? Loc.T("Former / unavailable employee");
    public string Link(long? id = null, string? tab = null, long? review = null, string? kind = null) => Url.Page("/Dashboard/Feedback", new { roleDashboard = Definition.Slug, section = Section, Id = id, Tab = tab, Review = review, Kind = kind, CycleFilter })!;
    public static IReadOnlyList<string> RatingLabels { get; } = Array.AsReadOnly(new[] { "Rarely", "Sometimes", "Usually", "Consistently", "Exceptionally" });
    public static string Label(string code) => AppraisalsModel.Label(code);
    public static string State(FeedbackTask task, DateOnly today) => task.Assignment.SubmittedAt != null ? "Submitted" : task.Round.State == "CANCELLED" ? "Cancelled" : task.Round.DueDate < today ? "Overdue" : task.Assignment.SavedAt != null ? "In progress" : "Not started";
    public static string Initials(string name) => string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(s => s[0])).ToUpperInvariant();
    private async Task Initialize(CancellationToken ct)
    {
        if (Section is not ("appraisal-360" or "assigned-peer-reviews" or "assigned-360-reviews")) throw new KeyNotFoundException();
        Actor = IsHr ? await service.Hr("view", ct) : await service.Access(Section, ct);
        Definition = await navigation.GetDefinitionAsync(User, ct) ?? throw new UnauthorizedAccessException();
        Ready = await service.Ready(ct); Today = await time.GetTodayAsync(ct); Zone = await time.GetTimeZoneAsync(ct);
    }
    private bool CycleCreatePopup => Request.Query["CycleCreatePopup"] == "1";

    private async Task<IActionResult> LoadCycleCreatePopup(CancellationToken ct)
    {
        if (!IsHr || !Ready || !Can("create") || CycleFilter is not long cycleId)
            return Forbid();
        Cycles = await service.Cycles(ct);
        if (!Cycles.Any(cycle => cycle.Id == cycleId)) return NotFound();
        Input.Cycle = cycleId;
        People = await service.People(Actor.CompanyId, ct);
        FeedbackReviewerIds = await service.Feedback360ReviewerIdsAsync(Actor.CompanyId, ct);
        ParticipantCycles = await service.ParticipantCycles(ct);
        return Partial("_FeedbackCreate", this);
    }

    private async Task Load(bool editor, CancellationToken ct)
    {
        if (!Ready) return;
        if (IsHr)
        {
            People = await service.People(Actor.CompanyId, ct); Cycles = await service.Cycles(ct); ParticipantCycles = await service.ParticipantCycles(ct);
            if (!Id.HasValue && Can("create"))
                FeedbackReviewerIds = await service.Feedback360ReviewerIdsAsync(Actor.CompanyId, ct);
            if (CycleFilter.HasValue) {
                if (editor && !Id.HasValue) Input.Cycle = CycleFilter.Value;
            }
            try { await service.Access("appraisal-cycles",ct); CanViewCycle = true; } catch (UnauthorizedAccessException) { }

            if (Id.HasValue)
            {
                Round = await service.Round(Id.Value, ct); Tasks = await service.Assignments(Id.Value, ct); Summaries = await service.Summaries(Id.Value, ct);
                if (editor) Input = new() { Version = Convert.ToBase64String(Round.RowVersion), Due = Round.DueDate };
            }
            else
            {
                Rounds = await service.ListRounds(ct);
                Counts = await service.Counts(ct);
                AllCycles = await service.Cycles(ct, true);
                if (CycleFilter.HasValue) Rounds = Rounds.Where(r => r.CycleId == CycleFilter.Value).ToList();
                Participants = (await service.RoundParticipants(CycleFilter, ct)).ToLookup(p => p.RoundId);
            }
        }
        else if (Review.HasValue)
        {
            Current = await service.Task(Review.Value, ct);
            // Use the actual assignment's source grant, never the merged menu's grant.
            Actor = await service.Access(Current.Round.Kind == "PEER" ? "assigned-peer-reviews" : "assigned-360-reviews", ct);
            if (editor)
            {
                var saved = FeedbackService.Read<List<FeedbackAnswer>>(Current.Assignment.AnswersJson);
                var questions = FeedbackService.Read<string[]>(Current.Round.QuestionsJson);
                Input = new() { Version = Convert.ToBase64String(Current.Assignment.RowVersion), Answers = saved.Count == questions.Length ? saved : questions.Select(_ => new FeedbackAnswer(null, null)).ToList() };
            }
        }
        else
        {
            Tasks = await service.Inbox(Section, ct);
            foreach (var (slug, kind) in new[] { ("assigned-peer-reviews", "PEER"), ("assigned-360-reviews", "360") })
            {
                try { if ((await service.Access(slug, ct)).Access.CanEdit) EditableKinds.Add(kind); } catch (UnauthorizedAccessException) { }
            }
        }
    }
    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken ct)
    {
        try
        {
            await Initialize(ct);
            if (IsHr && Tab == "calculation-guide")
                return RedirectToPage("/Dashboard/CalculationGuide", new { roleDashboard = Definition.Slug });
            if (roleDashboard != Definition.Slug) return RedirectToPage(new { roleDashboard = Definition.Slug, section = Section, Id, Review, Tab, Kind, Search, DueSoon, CycleFilter, Create });
            if (CycleCreatePopup) return await LoadCycleCreatePopup(ct);
            await Load(true, ct); return Page();
        }
        catch (UnauthorizedAccessException) { await service.Denied(Id ?? Review ?? 0, "Access", ct); return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
    }
    public async Task<IActionResult> OnGetCycleRoundsAsync(string roleDashboard, CancellationToken ct)
    {
        if (!IsHr || CycleFilter is not long cycleId) return NotFound();
        try
        {
            await Initialize(ct);
            if (!Ready || roleDashboard != Definition.Slug) return NotFound();
            AllCycles = await service.Cycles(ct, includeClosed: true);
            if (!AllCycles.Any(cycle => cycle.Id == cycleId)) return NotFound();
            Rounds = await service.ListRounds(ct, cycleId);
            Counts = await service.Counts(ct, cycleId);
            return Partial("_FeedbackCycleRounds", this);
        }
        catch (UnauthorizedAccessException) { await service.Denied(cycleId, "Access", ct); return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
    }

    public async Task<IActionResult> OnGetRoundPreviewAsync(long roundId, CancellationToken ct)
    {
        if (!IsHr) return NotFound();
        try
        {
            await Initialize(ct);
            if (!Ready) return NotFound();
            Round = await service.Round(roundId, ct);
            Tasks = await service.Assignments(roundId, ct);
            Summaries = await service.Summaries(roundId, ct);
            return Partial("_FeedbackRoundsPreview", this);
        }
        catch (UnauthorizedAccessException) { await service.Denied(roundId, "Access", ct); return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
    }

    public async Task<IActionResult> OnGetRoundResponseAsync(long roundId, long assignmentId, CancellationToken ct)
    {
        if (!IsHr) return NotFound();
        try
        {
            await Initialize(ct);
            if (!Ready) return NotFound();
            var response = await service.SubmittedResponse(roundId, assignmentId, ct);
            return response == null ? NotFound() : Partial("_FeedbackRoundResponse", (this, response));
        }
        catch (UnauthorizedAccessException) { await service.Denied(roundId, "Read response", ct); return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
    }

    public async Task<IActionResult> OnPostAsync(string operation, CancellationToken ct)
    {
        try
        {
            await Initialize(ct);
            if (!Ready) return BadRequest(Loc.T("Feedback setup is required."));
            if (CycleCreatePopup && (!IsHr || !Can("create") || operation != "create" || CycleFilter is null || Input.Cycle != CycleFilter))
                return Forbid();
            if (!ModelState.IsValid)
            {
                if (CycleCreatePopup) return await LoadCycleCreatePopup(ct);
                await Load(false, ct);
                return Page();
            }
            if (IsHr)
            {
                if (operation == "create") Id = await service.Create(Input.Name ?? "", Input.Cycle, Input.Due, "360", Input.Questions ?? "", Input.Employees, Input.Reviewers, FeedbackService.ReportingRelationships, ct);
                else if (Id.HasValue && operation == "remind")
                {
                    var queued = await service.Remind(Id.Value, Input.AssignmentIds, Input.AllPending, ct);
                    Message = queued == 1 ? Loc.T("One reminder queued.") : Loc.T("{0} reminders queued.", queued);
                    return Redirect(Link(Id, Tab));
                }
                else if (Id.HasValue) await service.Manage(Id.Value, Input.Version ?? "", operation, Input.Reason ?? "", Input.Employee, Input.Reviewer, Input.Perspective ?? "", Input.Due, operation == "basics" ? Input.Name ?? "" : Input.Strengths ?? "", operation == "basics" ? Input.Questions ?? "" : Input.Development ?? "", ct, Input.PreviousReviewer);
                else return BadRequest();
            }
            else if (Review.HasValue && operation is "save" or "submit") await service.Save(Review.Value, Input.Version ?? "", Input.Answers, operation == "submit", ct);
            else return BadRequest();
            Message = operation switch { "create" => Loc.T("Draft round created. Check assignments, then open it when ready."), "open" => Loc.T("Round opened. Reviewers can now start their tasks."), "save" => Loc.T("Draft saved. You can return later."), "submit" => Loc.T("Review submitted. Your answers are now locked."), "release" => Loc.T("Summary released. It is now visible in the employee’s My Appraisal."), "assign" => Loc.T("Reviewer added."), "reassign" => Loc.T("Reviewer reassigned."), "remove" => Loc.T("Draft assignment removed."), "cancel" => Loc.T("Round cancelled. Existing responses are retained."), _ => Loc.T("Changes saved.") };
            if (CycleCreatePopup)
            {
                var message = Message;
                Message = null;
                return new JsonResult(new { message, url = Link(Id) });
            }
            return Redirect(Link(Id, Tab, Review, Kind));
        }
        catch (UnauthorizedAccessException) { await service.Denied(Id ?? Review ?? 0, "Access", ct); return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (AppraisalRuleException e)
        {
            await service.Denied(Id ?? Review ?? 0, "Validation", ct);
            ModelState.AddModelError("", e.Message);
            if (CycleCreatePopup) return await LoadCycleCreatePopup(ct);
            await Load(false, ct);
            return Page();
        }
    }
}
public sealed class FeedbackEdit
{
    public string? Version { get; set; }
    public string? Name { get; set; }
    public long Cycle { get; set; }
    public DateOnly Due { get; set; } = DateOnly.FromDateTime(DateTime.Today).AddDays(14);
    public string? Questions { get; set; } = Loc.T("Communicates clearly and respectfully\nWorks effectively with others\nFollows through on commitments");
    public long[] Employees { get; set; } = [];
    public long[] Reviewers { get; set; } = [];
    public long Employee { get; set; }
    public long Reviewer { get; set; }
    public long PreviousReviewer { get; set; }
    public long[] AssignmentIds { get; set; } = [];
    public bool AllPending { get; set; }
    public string? Perspective { get; set; } = "PEER";
    public string? Reason { get; set; }
    public string? Strengths { get; set; }
    public string? Development { get; set; }
    public List<FeedbackAnswer> Answers { get; set; } = [];
}
