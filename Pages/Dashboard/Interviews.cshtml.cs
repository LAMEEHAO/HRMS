using System.Security.Cryptography;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class InterviewsModel(HrmsDbContext db, RecruitmentService service, RecruitmentSecurity security,
    INavigationPermissionService navigation, ICompanyTimeService clock, IDataProtectionProvider protection,
    PersonalDataProtector personal, IRecruitmentFileStorage? files = null, RecruitmentSettings? settings = null) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    [BindProperty(SupportsGet = true)] public long? Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Mode { get; set; }
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }
    public string ActiveTab { get; private set; } = "dossier";
    [BindProperty(SupportsGet = true)] public bool Mine { get; set; } = true;
    [BindProperty(SupportsGet = true)] public bool IncludeArchived { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public long? VacancyId { get; set; }
    [BindProperty(SupportsGet = true)] public long? ApplicationId { get; set; }
    [BindProperty(SupportsGet = true)] public int PageNumber { get; set; } = 1;
    // Explicit prefixes prevent another form from binding its non-nullable IDs
    // from the page's optional, unprefixed filter fields.
    [BindProperty(Name="Schedule"), ValidateNever] public RecruitmentInput Schedule { get; set; } = new();
    [BindProperty(Name="Scorecard"), ValidateNever] public InterviewScorecardInput Scorecard { get; set; } = new();
    [BindProperty(Name="Decision"), ValidateNever] public ApplicationDecisionInput Decision { get; set; } = new();
    [BindProperty(Name="AvailabilityInput"), ValidateNever] public InterviewerAvailabilityInput AvailabilityInput { get; set; } = new();
    [BindProperty(SupportsGet = true)] public int? CalYear { get; set; }
    [BindProperty(SupportsGet = true)] public int? CalMonth { get; set; }
    [BindProperty(SupportsGet = true)] public string? SelectedCalDate { get; set; }
    public MonthlyCalendarView? MonthlyCalendar { get; private set; }
    public (int UpcomingCount, int OpenSlotsCount, int PendingEvaluationsCount) InterviewerStats { get; private set; }
    public List<InterviewerSlotView> TimetableSlots { get; private set; } = [];
    public List<InterviewerAvailability> Availabilities { get; private set; } = [];
    public long? LinkedEmployeeId { get; private set; }
    public DateOnly TodayLocal { get; private set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    [BindProperty] public DateTime? LocalStart { get; set; }
    [BindProperty] public DateTime? LocalEnd { get; set; }
    [TempData] public string? Message { get; set; }
    public TimeZoneInfo Zone { get; private set; } = TimeZoneInfo.Utc;
    public bool Coordinator { get; private set; }
    public bool Scheduler => Access.DataScope is "COMPANY" or "ORGANIZATION"
        && (Access.CanCreate || Access.CanEdit)
        && string.Equals(Access.RouteSlug, RecruitmentModuleSlugs.Interviews, StringComparison.OrdinalIgnoreCase);
    public bool CanManageTemplates { get; private set; }
    public bool OwnAssignment { get; private set; }
    public bool CanScore { get; private set; }
    public bool CanReview { get; private set; }
    public bool CanCoordinate { get; private set; }
    public InterviewApprovalRouteInfo? ApprovalRoute { get; private set; }
    public bool AllResolved { get; private set; }
    public bool Archived => Interview?.ArchivedAt != null || Application?.ArchivedAt != null;
    public IEnumerable<InterviewFeedback> ActiveReviews => Reviews.Where(f=>Panel.Any(p=>p.EmployeeId==f.InterviewerEmployeeId&&!p.Waived));
    public bool Legacy => Interview?.CriteriaJson == null && OwnFeedback?.OverallScore != null;
    public bool LegacyRound { get; private set; }
    public int Total { get; private set; }
    public int Upcoming { get; private set; }
    public int Pending { get; private set; }
    public int Ready { get; private set; }
    public ApplicationInterview? Interview { get; private set; }
    public JobApplication? Application { get; private set; }
    public InterviewFeedback? OwnFeedback { get; private set; }
    public string CandidateName { get; private set; } = "";
    public string VacancyTitle { get; private set; } = "";
    public string? ContactEmail { get; private set; }
    public string? ContactPhone { get; private set; }
    public string? QuestionnaireIssue { get; private set; }
    public PreInterviewInput? Questionnaire { get; private set; }
    public RecruitmentInput? FillUpData { get; private set; }
    public List<ApplicantEmergencyContact> EmergencyContacts { get; private set; } = [];
    public List<ApplicantDocument> AllDocuments { get; private set; } = [];
    public long? CurrentCvDocumentId { get; private set; }
    public bool CanViewSensitiveDossier { get; private set; }
    public bool CanOpenAllDocuments { get; private set; }
    public bool HasSubmittedFillUp { get; private set; }
    public List<InterviewCriterion> Criteria { get; private set; } = [];
    public List<InterviewFeedback> Reviews { get; private set; } = [];
    public List<InterviewFeedback> OriginalSubmissions { get; private set; } = [];
    public List<InterviewEvent> Events { get; private set; } = [];
    public List<ApplicationDecision> Decisions { get; private set; } = [];
    public List<ApplicationInterview> RoundHistory { get; private set; } = [];
    public List<ApplicantEducation> Education { get; private set; } = [];
    public List<EmploymentFact> Employment { get; private set; } = [];
    public List<ApplicantDocument> Documents { get; private set; } = [];
    public List<PanelMember> Panel { get; private set; } = [];
    public List<InterviewRow> Rows { get; private set; } = [];
    public List<RecruitmentModel.CandidateApplicationItem> Applicants { get; private set; } = [];
    public List<string> CandidatePositions { get; private set; } = [];
    public Dictionary<long,int> NextRounds { get; private set; } = [];
    public List<RecruitmentModel.Choice> Vacancies { get; private set; } = [];
    public List<RecruitmentModel.Choice> Employees { get; private set; } = [];
    public List<RecruitmentModel.Choice> InterviewerPositions { get; private set; } = [];
    public List<RecruitmentModel.InterviewerEmployeeItem> InterviewerEmployees { get; private set; } = [];
    public List<InterviewScorecardTemplate> Templates { get; private set; } = [];
    public List<ReferenceValue> References { get; private set; } = [];
    public string Code(long? id) => References.FirstOrDefault(r => r.Id == id)?.ValueCode ?? "";
    public string Label(long? id) => References.FirstOrDefault(r => r.Id == id)?.ValueName ?? "—";
    public string? ResolveRefName(long? id) => id.HasValue && id.Value > 0 ? References.FirstOrDefault(r => r.Id == id.Value)?.ValueName : null;
    public RecruitmentModel.DocumentDisplay GetDocument(ApplicantDocument d) => RecruitmentModel.GetDocumentDisplay(d, files);
    public IEnumerable<ReferenceValue> Ref(string type) => References.Where(r => r.ReferenceType.TypeCode == type && r.IsActive);
    public string Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, Zone).ToString("dd MMM yyyy, HH:mm");
    public static string Version(byte[] version) => Convert.ToBase64String(version);
    public sealed record EmploymentFact(string Company, string Position, DateOnly? Start, DateOnly? End);
    public sealed record PanelMember(long EmployeeId, string Name, bool Lead, bool Waived, bool Submitted);
    public sealed class InterviewRow
    {
        public long Id { get; set; } public string Candidate { get; set; } = ""; public string Vacancy { get; set; } = "";
        public int Round { get; set; } public DateTimeOffset Start { get; set; } public DateTimeOffset End { get; set; }
        public string? Mode { get; set; } public string? Meeting { get; set; } public long? TypeId { get; set; } public long? StatusId { get; set; }
        public int Required { get; set; } public int Submitted { get; set; } public bool Resolved { get; set; }
        public bool Released { get; set; } public bool Locked { get; set; } public bool Held { get; set; }
        public string Panel { get; set; } = "";
    }
    private async Task AuthorizeAsync(CancellationToken ct)
    {
        Access = await security.InterviewAccessAsync(ct);
        Definition = (await navigation.GetDefinitionAsync(User, ct)) ?? throw new EmployeeRuleException(Loc.T("Dashboard unavailable."));
        Coordinator = await security.IsInterviewCoordinatorAsync(ct);
        var tools = await navigation.GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.InterviewTemplatesSetup, ct);
        CanManageTemplates = tools?.CanApprove == true && (tools.CanCreate || tools.CanEdit) && tools.DataScope is "COMPANY" or "ORGANIZATION";
        Zone = await clock.GetTimeZoneAsync(ct);
        Response.Headers.CacheControl = "no-store";

        if (!Coordinator && !Scheduler)
        {
            Mine = true;
            if (Mode is "add" or "edit") throw new EmployeeRuleException(Loc.T("Scheduling permission is required."));
        }
    }
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        try
        {
            await AuthorizeAsync(ct); await LoadAsync(ct, true);
            return Page();
        }
        catch (EmployeeRuleException) { return Forbid(); }
    }
    public Task<IActionResult> OnPostScheduleAsync([FromForm] string? scheduleAction, CancellationToken ct) => SaveAsync(async () =>
    {
        if (!Scheduler || (Schedule.Id.HasValue ? !Access.CanEdit : !Access.CanCreate)) throw new EmployeeRuleException(Loc.T("Scheduling permission is required."));
        if (!Schedule.LeadInterviewerId.HasValue || Schedule.LeadInterviewerId == 0)
            throw new InterviewValidationException([("LeadInterviewerId", Loc.T("Select an assigned interviewer."))]);

        if (Schedule.Id.HasValue)
        {
            var activePanel = await db.Set<ApplicationInterviewer>().AsNoTracking()
                .Where(p => p.InterviewId == Schedule.Id && p.DeletedAt == null)
                .OrderByDescending(p => p.IsLeadInterviewer)
                .ToListAsync(ct);
            var oldLead = activePanel.FirstOrDefault(p => p.IsLeadInterviewer)?.InterviewerEmployeeId
                ?? activePanel.FirstOrDefault()?.InterviewerEmployeeId;
            var otherMembers = activePanel
                .Where(p => p.InterviewerEmployeeId.HasValue && p.InterviewerEmployeeId != oldLead && p.InterviewerEmployeeId != Schedule.LeadInterviewerId.Value)
                .Select(p => p.InterviewerEmployeeId!.Value)
                .ToList();
            Schedule.InterviewerIds = [Schedule.LeadInterviewerId.Value, .. otherMembers];
        }
        else if (Schedule.InterviewerIds == null || Schedule.InterviewerIds.Count == 0)
        {
            Schedule.InterviewerIds = [Schedule.LeadInterviewerId.Value];
        }
        else if (!Schedule.InterviewerIds.Contains(Schedule.LeadInterviewerId.Value))
        {
            Schedule.InterviewerIds.Insert(0, Schedule.LeadInterviewerId.Value);
        }

        if (!Schedule.Id.HasValue && string.Equals(scheduleAction, "invite", StringComparison.OrdinalIgnoreCase))
        {
            _ = settings?.PublicUrl("/Recruitment/InterviewSchedule");
            Schedule.Status = "PENDING_SLOT_SELECTION";
            if (Schedule.RoundNo < 1) Schedule.RoundNo = 1;
            var localNow = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zone);
            Schedule.ScheduledStart = localNow.AddDays(7);
            Schedule.ScheduledEnd = Schedule.ScheduledStart.AddMinutes(30);
            Id = await service.SaveAsync("interviews", Schedule, ct);
            var token = await service.CreateInterviewBookingTokenAsync(Id.Value, protection, ct);
            var relativePath = $"/Recruitment/InterviewSchedule?token={Uri.EscapeDataString(token)}";
            var bookingUrl = settings != null ? settings.PublicUrl(relativePath) : relativePath;
            await service.ResendInterviewBookingInvitationAsync(Id.Value, bookingUrl, ct);
            Mode = "view";
            Message = Loc.T("Interview self-scheduling invitation sent to candidate.");
            return;
        }

        var errors = new List<(string Field, string Message)>();
        if (!LocalStart.HasValue) errors.Add(("LocalStart", Loc.T("Choose the start date and time.")));
        if (!LocalEnd.HasValue) errors.Add(("LocalEnd", Loc.T("Choose the end date and time.")));
        if (errors.Count > 0) throw new InterviewValidationException(errors);
        Schedule.ScheduledStart = LocalTime(LocalStart!.Value); Schedule.ScheduledEnd = LocalTime(LocalEnd!.Value);
        if(Schedule.Id.HasValue)
        {
            var existing=await db.Set<ApplicationInterview>().AsNoTracking().SingleOrDefaultAsync(i=>i.Id==Schedule.Id&&i.ApplicationId==Schedule.ApplicationId
                &&db.Set<JobApplication>().Any(a=>a.Id==i.ApplicationId&&a.AppliedCompanyId==security.Company),ct);
            if(existing!=null)
            {
                var oldCode = await db.ReferenceValues.Where(r => r.Id == existing.StatusId).Select(r => r.ValueCode).FirstOrDefaultAsync(ct) ?? "";
                // Minute-resolution controls must not silently reschedule historical seconds.
                if(existing.ScheduledStart.UtcTicks/TimeSpan.TicksPerMinute==Schedule.ScheduledStart.UtcTicks/TimeSpan.TicksPerMinute)Schedule.ScheduledStart=existing.ScheduledStart;
                if(existing.ScheduledEnd.UtcTicks/TimeSpan.TicksPerMinute==Schedule.ScheduledEnd.UtcTicks/TimeSpan.TicksPerMinute)Schedule.ScheduledEnd=existing.ScheduledEnd;

                if (oldCode == "PENDING_SLOT_SELECTION" && (Schedule.Status == "PENDING_SLOT_SELECTION" || string.IsNullOrWhiteSpace(Schedule.Status)))
                {
                    Schedule.Status = "SCHEDULED";
                }
                else if (oldCode is "SCHEDULED" or "RESCHEDULED" && (existing.ScheduledStart != Schedule.ScheduledStart || existing.ScheduledEnd != Schedule.ScheduledEnd))
                {
                    Schedule.Status = "RESCHEDULED";
                }
            }
        }
        if (Schedule.Status == "RESCHEDULED" && string.IsNullOrWhiteSpace(Schedule.Reason))
        {
            Schedule.Reason = "Interview rescheduled by coordinator.";
        }
        Id = await service.SaveAsync("interviews", Schedule, ct); Mode = "view";
        Message = Loc.T("Interview saved. Appointment messages are queued for delivery.");
    }, "Schedule", ct);
    private DateTimeOffset LocalTime(DateTime value)
    {
        value = DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
        if (Zone.IsInvalidTime(value) || Zone.IsAmbiguousTime(value)) throw new EmployeeRuleException(Loc.T("This local time falls in a clock change. Choose an unambiguous time."));
        return new DateTimeOffset(value, Zone.GetUtcOffset(value)).ToUniversalTime();
    }
    public Task<IActionResult> OnPostScorecardAsync(CancellationToken ct) => SaveAsync(async () =>
    {
        Id = Scorecard.InterviewId;
        Tab = "scorecard";
        await service.SaveInterviewScorecardAsync(Scorecard, ct);
        Message = Scorecard.Submit ? Loc.T("Final evaluation submitted and locked.") : Loc.T("Your private draft has been saved.");
    }, "Scorecard", ct);
    public Task<IActionResult> OnPostLegacyAsync(int? score, long? recommendationId, string? comments, string? version, CancellationToken ct) => SaveAsync(async () =>
    {
        Tab = "scorecard";
        if (!Id.HasValue || !score.HasValue || !recommendationId.HasValue) throw new EmployeeRuleException(Loc.T("Choose an overall rating and recommendation."));
        await service.FeedbackAsync(new() { Id = Id, RowVersion = version, Score = score.Value, RecommendationId = recommendationId.Value, Notes = comments }, ct);
        Message = Loc.T("Historical overall evaluation submitted and locked.");
    }, "", ct);
    public Task<IActionResult> OnPostManageAsync(string? version, string action, long? employeeId, string? reason, CancellationToken ct) => SaveAsync(async () =>
    {
        Tab = "decision";
        if (!Id.HasValue) throw new EmployeeRuleException(Loc.T("Choose an interview."));
        await service.ManageInterviewEvaluationAsync(Id.Value, version, action, employeeId, reason, ct);
        Message = Loc.T("Evaluation review updated.");
    }, "", ct);
    public async Task<IActionResult> OnPostDecisionAsync(CancellationToken ct)
    {
        Tab = "decision";
        var result = await SaveAsync(async () => { await service.DecisionAsync(Decision.ToWorkflowInput(), ct); Message = Loc.T("Hiring decision recorded."); }, "Decision", ct);
        if (result is RedirectToPageResult && Decision.Action is "OFFER" or "NEXT_ROUND")
            return Decision.Action == "OFFER" ? RedirectToPage("/Dashboard/Recruitment", new { roleDashboard = Definition.Slug, section = "job-offers", mode = "add", applicationId = Decision.ApplicationId })
                : RedirectToPage(new { roleDashboard = Definition.Slug, mode = "add", applicationId = Decision.ApplicationId });
        return result;
    }
    public async Task<IActionResult> OnPostSaveAvailabilityAsync(CancellationToken ct)
    {
        try
        {
            await AuthorizeAsync(ct);
            var employee = await security.EmployeeIdAsync(ct);
            if (!employee.HasValue) throw new EmployeeRuleException(Loc.T("You must be an employee in this company to declare availability."));
            if (AvailabilityInput.StartTime >= AvailabilityInput.EndTime)
                throw new EmployeeRuleException(Loc.T("Start time must be before end time."));
            if (!InterviewerAvailability.AllowedSlotDurations.Contains(AvailabilityInput.SlotDurationMinutes))
                throw new EmployeeRuleException(Loc.T("Choose a valid slot duration (15, 30, 45, 60, 90, or 120 minutes)."));
            if ((AvailabilityInput.EndTime - AvailabilityInput.StartTime).TotalMinutes < AvailabilityInput.SlotDurationMinutes)
                throw new EmployeeRuleException(Loc.T("The availability window must be at least {0} minutes long.", AvailabilityInput.SlotDurationMinutes));

            await service.SaveInterviewerAvailabilityAsync(AvailabilityInput, ct);
            Message = Loc.T("Availability saved successfully.");
            return RedirectToPage(new { roleDashboard = Definition.Slug, Mine = true, CalYear = AvailabilityInput.Date.Year, CalMonth = AvailabilityInput.Date.Month, SelectedCalDate = AvailabilityInput.Date.ToString("yyyy-MM-dd") });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex.Message);
            try { await LoadAsync(ct, false); } catch (EmployeeRuleException) { return Forbid(); }
            return Page();
        }
    }
    public async Task<IActionResult> OnPostDeleteAvailabilityAsync(long availabilityId, int? calYear, int? calMonth, string? selectedCalDate, CancellationToken ct)
    {
        try
        {
            await AuthorizeAsync(ct);
            var employee = await security.EmployeeIdAsync(ct);
            if (!employee.HasValue) throw new EmployeeRuleException(Loc.T("You must be an employee in this company to modify availability."));

            await service.DeleteInterviewerAvailabilityAsync(availabilityId, ct);
            Message = Loc.T("Availability block removed.");
            return RedirectToPage(new { roleDashboard = Definition.Slug, Mine = true, CalYear = calYear ?? CalYear, CalMonth = calMonth ?? CalMonth, SelectedCalDate = selectedCalDate ?? SelectedCalDate });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex.Message);
            try { await LoadAsync(ct, false); } catch (EmployeeRuleException) { return Forbid(); }
            return Page();
        }
    }
    private async Task<IActionResult> SaveAsync(Func<Task> operation, string prefix, CancellationToken ct)
    {
        try { await AuthorizeAsync(ct); } catch (EmployeeRuleException) { return Forbid(); }
        try
        {
            // Razor Pages binds every page property even when only one of these forms
            // was submitted. Do not let an unrelated decision's required notes block a draft.
            var sharedKeys=new[]{"Id","Tab","Mine","IncludeArchived","PageNumber","ApplicationId","VacancyId","CalYear","CalMonth","SelectedCalDate"};
            foreach(var key in ModelState.Keys.ToArray())
            {
                var relevant=sharedKeys.Contains(key,StringComparer.OrdinalIgnoreCase)
                    ||!string.IsNullOrEmpty(prefix)&&key.StartsWith(prefix+".",StringComparison.OrdinalIgnoreCase)
                    ||prefix=="Schedule"&&key is "LocalStart" or "LocalEnd"
                    ||prefix==""&&key is "version" or "action" or "employeeId" or "reason" or "score" or "recommendationId" or "comments";
                if(!relevant)ModelState.Remove(key);
            }
            if (!ModelState.IsValid) throw new EmployeeRuleException(Loc.T("Review the highlighted fields."));
            await operation();
            return RedirectToPage(new { roleDashboard = Definition.Slug, Id, Tab, Mine, Search, Status, VacancyId, PageNumber, CalYear, CalMonth, SelectedCalDate });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (ex is InterviewValidationException validation)
                foreach (var error in validation.Errors) ModelState.AddModelError(error.Field is "LocalStart" or "LocalEnd" ? error.Field : string.IsNullOrEmpty(error.Field) ? "" : prefix + "." + error.Field, error.Message);
            else ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("This record changed. Reload before saving again."));
            try { await LoadAsync(ct, false); } catch (EmployeeRuleException) { return Forbid(); }
            return Page();
        }
    }
    private IQueryable<ApplicationInterview> Visible(long? employee)
    {
        var query = db.Set<ApplicationInterview>().AsNoTracking().Where(i => i.DeletedAt == null && i.ArchivedAt == null
            && db.Set<JobApplication>().Any(a => a.Id == i.ApplicationId && a.AppliedCompanyId == security.Company && a.DeletedAt == null && a.ArchivedAt == null));
        if (Mine || (!Scheduler && !Coordinator))
        {
            query = query.Where(i => employee != null
                && !db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == i.Id && p.InterviewerEmployeeId == employee && p.DeletedAt != null)
                && (db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == i.Id && p.InterviewerEmployeeId == employee && p.DeletedAt == null)
                    || (!db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == i.Id && p.DeletedAt == null) && i.InterviewerEmployeeId == employee)));
        }
        return query;
    }
    private async Task LoadAsync(CancellationToken ct, bool populate)
    {
        var company = security.Company; var employee = await security.EmployeeIdAsync(ct);
        LinkedEmployeeId = employee;
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Zone).Date);
        TodayLocal = today;
        CalYear ??= today.Year;
        CalMonth ??= today.Month;
        if (employee.HasValue)
        {
            InterviewerStats = await service.GetInterviewerStatsAsync(employee.Value, ct);
            Availabilities = await service.GetInterviewerAvailabilitiesAsync(employee.Value, today, today.AddDays(28), ct);
            MonthlyCalendar = await service.GetInterviewerMonthlyCalendarAsync(employee.Value, CalYear.Value, CalMonth.Value, ct);
            TimetableSlots = MonthlyCalendar.Days.SelectMany(d => d.Slots).ToList();
            if (string.IsNullOrWhiteSpace(SelectedCalDate) || !DateOnly.TryParse(SelectedCalDate, out _))
            {
                SelectedCalDate = today.ToString("yyyy-MM-dd");
            }
        }
        if (populate && AvailabilityInput.Date == default)
        {
            AvailabilityInput.Date = today.AddDays(1);
            AvailabilityInput.StartTime = new TimeOnly(9, 0);
            AvailabilityInput.EndTime = new TimeOnly(12, 0);
            AvailabilityInput.SlotDurationMinutes = 30;
        }
        References = await db.ReferenceValues.Include(r => r.ReferenceType).AsNoTracking().Where(r => r.DeletedAt == null && (r.CompanyId == null || r.CompanyId == company)).OrderBy(r => r.SortOrder).ToListAsync(ct);
        PageNumber = Math.Clamp(PageNumber, 1, 100000);
        var query = from i in Visible(employee)
                    join a in db.Set<JobApplication>() on i.ApplicationId equals a.Id
                    join p in db.Set<ApplicantPersonalDetail>() on a.Id equals p.ApplicationId
                    join v in db.Set<JobVacancy>() on a.VacancyId equals v.Id
                    join pos in db.Positions on a.AppliedPositionId equals pos.Id into poss from pos in poss.DefaultIfEmpty()
                    where p.DeletedAt == null && v.DeletedAt == null
                        && (VacancyId == null || v.Id == VacancyId)
                        && (string.IsNullOrEmpty(Status) || db.ReferenceValues.Any(r => r.Id == i.StatusId && r.ValueCode == Status))
                        && (string.IsNullOrEmpty(Search) || p.FullName.Contains(Search) || v.Title.Contains(Search) || a.ApplicationNo.Contains(Search) || (pos != null && pos.PositionTitle.Contains(Search)))
                    select new InterviewRow { Id = i.Id, Candidate = p.FullName, Vacancy = pos != null && !string.IsNullOrWhiteSpace(pos.PositionTitle) ? $"{v.Title} · {pos.PositionTitle}" : v.Title, Round = i.RoundNo, Start = i.ScheduledStart, End = i.ScheduledEnd,
                        Mode = i.InterviewMode, Meeting = i.MeetingUrl, TypeId = i.InterviewTypeId, StatusId = i.StatusId,
                        Required = db.Set<ApplicationInterviewer>().Count(p => p.InterviewId == i.Id && p.DeletedAt == null && p.WaivedAt == null),
                        Submitted = db.Set<ApplicationInterviewer>().Count(p => p.InterviewId == i.Id && p.DeletedAt == null && p.WaivedAt == null
                            && db.Set<InterviewFeedback>().Any(f => f.InterviewId == i.Id && f.InterviewerEmployeeId == p.InterviewerEmployeeId && f.SubmittedAt != null && f.DeletedAt == null)),
                        Resolved = db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == i.Id && p.DeletedAt == null)
                            && !db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == i.Id && p.DeletedAt == null && p.WaivedAt == null
                                && !db.Set<InterviewFeedback>().Any(f => f.InterviewId == i.Id && f.InterviewerEmployeeId == p.InterviewerEmployeeId && f.SubmittedAt != null && f.DeletedAt == null)),
                        Released = i.EvaluationsReleasedAt != null, Held = i.OnHoldAt != null, Locked = i.FeedbackLockedAt != null };
        Total = await query.CountAsync(ct);
        var scheduled = Ref("INTERVIEW_STATUS").Where(r => r.ValueCode is "SCHEDULED" or "RESCHEDULED").Select(r => r.Id).ToArray();
        var completed = Ref("INTERVIEW_STATUS").Where(r => r.ValueCode == "COMPLETED").Select(r => r.Id).ToArray();
        Upcoming = await query.CountAsync(r => r.Start >= now && scheduled.Contains(r.StatusId ?? 0), ct);
        Pending = await query.CountAsync(r => !r.Locked && !r.Resolved && (scheduled.Contains(r.StatusId ?? 0) && r.Start <= now || completed.Contains(r.StatusId ?? 0)), ct);
        Ready = await query.CountAsync(r => !r.Locked && !r.Held && r.Resolved && r.Released && completed.Contains(r.StatusId ?? 0), ct);
        Rows = await query.OrderByDescending(r => r.Start).ThenByDescending(r => r.Id).Skip((PageNumber - 1) * 25).Take(25).ToListAsync(ct);
        var ids = Rows.Select(r => r.Id).ToArray();
        var members = await (from p in db.Set<ApplicationInterviewer>() join e in db.Employees on p.InterviewerEmployeeId equals e.Id
                             where ids.Contains(p.InterviewId) && p.DeletedAt == null select new { p.InterviewId, e.FullName, p.IsLeadInterviewer }).ToListAsync(ct);
        foreach (var row in Rows) row.Panel = string.Join(", ", members.Where(p => p.InterviewId == row.Id).Select(p => p.FullName + (p.IsLeadInterviewer ? " (lead)" : "")));
        var visibleVacancies = Visible(employee).Select(i => i.ApplicationId);
        Vacancies = await db.Set<JobVacancy>().Where(v => v.CompanyId == company && v.DeletedAt == null
            && (Scheduler || Coordinator || db.Set<JobApplication>().Any(a => a.VacancyId == v.Id && visibleVacancies.Contains(a.Id))))
            .OrderBy(v => v.Title).Select(v => new RecruitmentModel.Choice(v.Id, v.Title)).ToListAsync(ct);
        if (Mode is "add" or "edit")
        {
            if (!Scheduler || (Mode == "add" ? !Access.CanCreate : !Access.CanEdit)) throw new EmployeeRuleException(Loc.T("Scheduling permission is required."));
            var appList = await (from a in db.Set<JobApplication>()
                                 join p in db.Set<ApplicantPersonalDetail>() on a.Id equals p.ApplicationId
                                 join v in db.Set<JobVacancy>() on a.VacancyId equals v.Id
                                 join st in db.ReferenceValues on a.StatusId equals st.Id into sts from st in sts.DefaultIfEmpty()
                                 join pos in db.Positions on a.AppliedPositionId equals pos.Id into poss from pos in poss.DefaultIfEmpty()
                                 where a.AppliedCompanyId == company && a.DeletedAt == null && a.ArchivedAt == null && p.DeletedAt == null
                                 && (ApplicationId == null || a.Id == ApplicationId) && (VacancyId == null || v.Id == VacancyId)
                                 && (a.Id == ApplicationId || (st != null && (st.ValueCode == "READY_FOR_INTERVIEW" || st.ValueCode == "INTERVIEW" || st.ValueCode == "SHORTLISTED")))
                                 orderby st != null && st.ValueCode == "READY_FOR_INTERVIEW" ? 0 : (st != null && st.ValueCode == "SHORTLISTED" ? 1 : 2), pos != null ? pos.PositionTitle : v.Title, p.FullName
                                 select new {
                                     a.Id,
                                     a.ApplicationNo,
                                     p.FullName,
                                     StatusCode = st != null ? st.ValueCode : "",
                                     StatusLabel = st != null && st.ValueCode == "READY_FOR_INTERVIEW" ? "Ready for Interview" : (st != null && st.ValueCode == "INTERVIEW" ? "Interview (In Progress)" : (st != null && st.ValueCode == "SHORTLISTED" ? "Shortlisted" : (st != null ? st.ValueName : ""))),
                                     PositionTitle = pos != null && !string.IsNullOrWhiteSpace(pos.PositionTitle) ? pos.PositionTitle : (v != null && !string.IsNullOrWhiteSpace(v.Title) ? v.Title : "Unspecified Position")
                                 }).ToListAsync(ct);
            Applicants = appList.Select(x => new RecruitmentModel.CandidateApplicationItem(
                x.Id,
                $"{x.ApplicationNo} · {x.FullName} · {x.PositionTitle}",
                x.PositionTitle,
                x.StatusCode,
                Loc.T(x.StatusLabel),
                !string.IsNullOrWhiteSpace(x.StatusLabel) ? $"{Loc.T(x.StatusLabel)} — {x.PositionTitle}" : x.PositionTitle
            )).ToList();
            CandidatePositions = Applicants
                .Select(a => a.PositionTitle)
                .Where(p => !string.IsNullOrWhiteSpace(p) && p != "Unspecified Position")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p)
                .ToList();
            var candidateIds=Applicants.Select(a=>a.Id).ToArray();
            // Rule 2: Cancelled appointments without a NEXT_ROUND decision do not increment the next valid round number.
            NextRounds = new Dictionary<long, int>();
            foreach (var candId in candidateIds)
                NextRounds[candId] = await service.GetNextValidRoundAsync(candId, ct);
            var empList = await (from e in db.Employees.AsNoTracking()
                                 join p in db.Positions.AsNoTracking() on e.PositionId equals p.Id into poss from p in poss.DefaultIfEmpty()
                                 where e.CompanyId == company && e.IsActive && e.DeletedAt == null
                                 orderby p != null ? p.PositionTitle : "", e.FullName
                                 select new {
                                     e.Id,
                                     e.EmployeeNo,
                                     FullName = e.FullName ?? e.EmployeeNo ?? "Panel member",
                                     PositionId = p != null ? p.Id : 0L,
                                     PositionTitle = p != null && !string.IsNullOrWhiteSpace(p.PositionTitle) ? p.PositionTitle : "Unassigned Position"
                                 }).ToListAsync(ct);
            Employees = empList.Select(e => new RecruitmentModel.Choice(e.Id, $"{e.EmployeeNo} · {e.FullName}")).ToList();
            InterviewerEmployees = empList.Select(e => new RecruitmentModel.InterviewerEmployeeItem(e.Id, $"{e.EmployeeNo} · {e.FullName}", e.PositionId, e.PositionTitle)).ToList();
            InterviewerPositions = InterviewerEmployees
                .GroupBy(e => new { e.PositionId, e.PositionTitle })
                .OrderBy(g => g.Key.PositionId == 0 ? 1 : 0)
                .ThenBy(g => g.Key.PositionTitle)
                .Select(g => new RecruitmentModel.Choice(g.Key.PositionId, g.Key.PositionTitle))
                .ToList();
            Templates = await db.Set<InterviewScorecardTemplate>().AsNoTracking().Where(t => t.CompanyId == company && t.DeletedAt == null && t.IsActive).OrderBy(t => t.Name).ToListAsync(ct);
            if (populate && Mode == "add")
            {
                Schedule.ApplicationId = ApplicationId ?? 0; Schedule.Status = "SCHEDULED"; Schedule.InterviewMode = "VIRTUAL";
                Schedule.RoundNo = ApplicationId.HasValue ? await service.GetNextValidRoundAsync(ApplicationId.Value, ct) : 1;
                LocalStart = TimeZoneInfo.ConvertTime(now.AddDays(1), Zone).DateTime; LocalEnd = LocalStart.Value.AddHours(1);
            }
        }
        if (!Id.HasValue) return;
        var detailQuery = (Coordinator || Scheduler)
            ? db.Set<ApplicationInterview>().AsNoTracking().Where(i => (IncludeArchived || i.ArchivedAt == null) && i.DeletedAt == null && db.Set<JobApplication>().Any(a => a.Id == i.ApplicationId && a.AppliedCompanyId == company && a.DeletedAt == null && (IncludeArchived || a.ArchivedAt == null)))
            : Visible(employee);
        Interview = await detailQuery.SingleOrDefaultAsync(i => i.Id == Id, ct) ?? throw new EmployeeRuleException(Loc.T("Interview unavailable."));
        Application = await db.Set<JobApplication>().AsNoTracking().SingleAsync(a => a.Id == Interview.ApplicationId && a.AppliedCompanyId == company, ct);
        CandidateName = await db.Set<ApplicantPersonalDetail>().Where(p => p.ApplicationId == Application.Id && p.DeletedAt == null).Select(p => p.FullName).SingleAsync(ct);
        VacancyTitle = await db.Set<JobVacancy>().Where(v => v.Id == Application.VacancyId).Select(v => v.Title).SingleAsync(ct);
        Panel = await (from p in db.Set<ApplicationInterviewer>() join e in db.Employees on p.InterviewerEmployeeId equals e.Id
                       where p.InterviewId == Id && p.DeletedAt == null select new PanelMember(e.Id, e.FullName ?? e.EmployeeNo ?? "Panel member", p.IsLeadInterviewer, p.WaivedAt != null,
                           db.Set<InterviewFeedback>().Any(f => f.InterviewId == Id && f.InterviewerEmployeeId == e.Id && f.DeletedAt == null && f.SubmittedAt != null))).ToListAsync(ct);
        OwnAssignment = Panel.Any(p => p.EmployeeId == employee && !p.Waived);
        if (Panel.Any(p => p.EmployeeId == employee)) OwnFeedback = await db.Set<InterviewFeedback>().AsNoTracking().SingleOrDefaultAsync(f => f.InterviewId == Id && f.InterviewerEmployeeId == employee && f.DeletedAt == null, ct);
        LegacyRound = Interview.CriteriaJson == null && await db.Set<InterviewFeedback>().AnyAsync(f => f.InterviewId == Id && f.DeletedAt == null && f.OverallScore != null, ct);
        Criteria = Interview.CriteriaJson == null ? InterviewScorecards.DefaultCriteria() : InterviewScorecards.Read<InterviewCriterion>(Interview.CriteriaJson);
        if(Archived&&Mode=="edit")throw new EmployeeRuleException(Loc.T("Restore this archived record before editing."));
        CanScore = !Archived && OwnAssignment && OwnFeedback?.SubmittedAt == null && Interview.FeedbackLockedAt == null && Interview.OnHoldAt == null && Interview.ScheduledStart <= now && Code(Interview.StatusId) is not ("CANCELLED" or "NO_SHOW" or "PENDING_SLOT_SELECTION");
        AllResolved = await service.AllInterviewEvaluationsResolvedAsync(Id.Value, ct);
        CanReview = await service.CanReviewInterviewAsync(Interview, ct);
        ApprovalRoute = await service.GetInterviewApprovalRouteInfoAsync(Application.Id, ct);
        CanCoordinate = !Archived && await service.CanUserApproveInterviewDecisionAsync(Application.Id, Interview.Id, ct);
        CanReview = CanCoordinate || await service.CanReviewInterviewAsync(Interview, ct);
        Reviews = await service.VisibleInterviewFeedbackAsync(Interview, ct);
        var handlerName = Request.Query["handler"].ToString();
        if (string.Equals(handlerName, "Scorecard", StringComparison.OrdinalIgnoreCase) || string.Equals(handlerName, "Legacy", StringComparison.OrdinalIgnoreCase))
            ActiveTab = "scorecard";
        else if (string.Equals(handlerName, "Manage", StringComparison.OrdinalIgnoreCase) || string.Equals(handlerName, "Decision", StringComparison.OrdinalIgnoreCase))
            ActiveTab = "decision";
        else if (Tab?.ToLowerInvariant() is "dossier" or "scorecard" or "decision")
            ActiveTab = Tab.ToLowerInvariant();
        else
            ActiveTab = "dossier";
        if (CanReview)
        {
            Events = await db.Set<InterviewEvent>().AsNoTracking().Where(e => e.InterviewId == Id).OrderByDescending(e => e.CreatedAt).ToListAsync(ct);
            Decisions = await db.Set<ApplicationDecision>().AsNoTracking().Where(d => d.ApplicationId == Application.Id && d.DeletedAt == null).OrderByDescending(d => d.DecidedAt).ToListAsync(ct);
            var feedbackIds = await db.Set<InterviewFeedback>().Where(f=>f.InterviewId==Id&&f.DeletedAt==null).Select(f=>f.Id).ToArrayAsync(ct);
            foreach (var revision in await db.Set<InterviewFeedbackRevision>().AsNoTracking().Where(r => feedbackIds.Contains(r.FeedbackId)).OrderBy(r => r.CreatedAt).ToListAsync(ct))
            {
                try { var original = JsonSerializer.Deserialize<InterviewFeedback>(personal.DecryptForAuthorizedView(revision.SubmissionCiphertext)); if (original != null) OriginalSubmissions.Add(original); }
                catch (Exception ex) when (ex is CryptographicException or JsonException) { QuestionnaireIssue = "A protected historical submission could not be opened. Ask your administrator to review the encryption keys."; }
            }
        }
        // Application facts and candidate-authored answers remain available during independent evaluation.
        if(Panel.Any(p=>p.EmployeeId==employee)||Coordinator)
        {
        CanViewSensitiveDossier = Access.CanViewSensitive && Access.DataScope is ("COMPANY" or "ORGANIZATION");
        CanOpenAllDocuments = CanViewSensitiveDossier && await service.BlindInterviewAsync(Application.Id, ct) == null;
        var review = await service.LoadCandidateReviewAsync(Application, References, CanViewSensitiveDossier, protection, ct);
        FillUpData = review.Input;
        Questionnaire = review.Input.PreInterview;
        EmergencyContacts = review.EmergencyContacts;
        AllDocuments = review.Documents;
        Documents = review.Documents.Where(d => RecruitmentModel.GetDocumentDisplay(d).Kind == "CV").ToList();
        CurrentCvDocumentId = review.CurrentCvDocumentId;
        HasSubmittedFillUp = review.Submissions.Count > 0 || review.FillUpForm?.SubmittedAt != null;
        if (review.DecryptionError != null) QuestionnaireIssue = review.DecryptionError;
        Education = await db.Set<ApplicantEducation>().AsNoTracking().Where(e => e.ApplicationId == Application.Id && e.DeletedAt == null).ToListAsync(ct);
        Employment = await db.Set<ApplicantEmploymentHistory>().Where(e => e.ApplicationId == Application.Id && e.DeletedAt == null).Select(e => new EmploymentFact(e.CompanyName, e.Position, e.StartDate, e.EndDate)).ToListAsync(ct);
        RoundHistory = await db.Set<ApplicationInterview>().AsNoTracking().Where(i => i.ApplicationId == Application.Id && i.DeletedAt == null).OrderBy(i => i.RoundNo).ToListAsync(ct);
        if (CanViewSensitiveDossier)
        {
            ContactEmail = review.Input.PersonalEmail;
            ContactPhone = review.Input.MobileNo;
        }
        }
        if (populate || !string.Equals(Request.Query["handler"],"Scorecard",StringComparison.OrdinalIgnoreCase))
        Scorecard = new() { InterviewId = Id.Value, InterviewVersion = Version(Interview.RowVersion), RowVersion = OwnFeedback == null ? null : Version(OwnFeedback.RowVersion),
            Ratings = OwnFeedback?.ScoresJson == null ? Criteria.Select(c => new InterviewRating { Key = c.Key }).ToList() : InterviewScorecards.Read<InterviewRating>(OwnFeedback.ScoresJson),
            RecommendationId = OwnFeedback?.RecommendationId, Strengths = OwnFeedback?.Strengths, Concerns = OwnFeedback?.Concerns, Comments = OwnFeedback?.Comments };
        // A malformed POST must show validation errors, never crash while rendering missing rows.
        while(Scorecard.Ratings.Count<Criteria.Count)Scorecard.Ratings.Add(new(){Key=Criteria[Scorecard.Ratings.Count].Key});
        if(populate || !string.Equals(Request.Query["handler"],"Decision",StringComparison.OrdinalIgnoreCase))Decision = new() { ApplicationId = Application.Id, RowVersion = Version(Application.RowVersion) };
        if(!populate)return;
        if (Mode == "edit")
        {
            Schedule = new() { Id = Interview.Id, RowVersion = Version(Interview.RowVersion), ApplicationId = Application.Id, RoundNo = Interview.RoundNo,
                Status = Code(Interview.StatusId), InterviewTypeId = Interview.InterviewTypeId, OutcomeId = Interview.OutcomeId, InterviewMode = Interview.InterviewMode,
                Location = Interview.Location, MeetingUrl = Interview.MeetingUrl, SchedulingNotes = CanCoordinate?Interview.SchedulingNotes:null, ScorecardTemplateId = Interview.ScorecardTemplateId,
                InterviewerIds = Panel.Select(p => p.EmployeeId).ToList(), LeadInterviewerId = Panel.FirstOrDefault(p => p.Lead)?.EmployeeId };
            LocalStart = TimeZoneInfo.ConvertTime(Interview.ScheduledStart, Zone).DateTime; LocalEnd = TimeZoneInfo.ConvertTime(Interview.ScheduledEnd, Zone).DateTime;
        }
    }
}
