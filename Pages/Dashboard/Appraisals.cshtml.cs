using HrmsLogin.Services.Localization;
using System.Text;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize, ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true), RequestFormLimits(ValueCountLimit = 4096)]
public sealed class AppraisalsModel(AppraisalService service, INavigationPermissionService navigation, HrmsDbContext db, ICompanyTimeService time) : PageModel
{
    public string Section => RouteData.Values["section"]?.ToString() ?? "";
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public AppraisalActor Actor { get; private set; } = null!;
    public string Title => Section switch
    {
        "self-assessment" => Loc.T("My Appraisal"),
        "team-appraisals" or "review-subordinates" or "team-scorecards" => Loc.T("Assigned to Me"),
        "staff-scorecard" => Loc.T("Individual Appraisals"),
        _ => Loc.T(Actor.Access.ModuleName)
    };
    public IReadOnlyList<(string Slug, string Label)> WorkspaceTabs { get; private set; } = [];
    public bool Ready { get; private set; }
    public bool Enabled => service.Enabled;
    public bool IsOwn => AppraisalAuthorization.IsOwn(Section);
    public bool IsTeam => AppraisalAuthorization.IsTeam(Section);
    public bool IsReview => AppraisalAuthorization.IsReview(Section);
    public IReadOnlyDictionary<string, int> CycleCounts { get; private set; } = new Dictionary<string, int>();
    public IReadOnlyDictionary<string, int> TemplateCounts { get; private set; } = new Dictionary<string, int>();
    public IReadOnlyDictionary<long, (int Sections, decimal Weight, int Cycles)> TemplateMetadata { get; private set; }
        = new Dictionary<long, (int Sections, decimal Weight, int Cycles)>();
    public ILookup<long, AppraisalFormSection> CycleTemplateSections { get; private set; }
        = Array.Empty<AppraisalFormSection>().ToLookup(section => section.FormVersionId);
    public IReadOnlyDictionary<long, string> CycleTemplateCodes { get; private set; } = new Dictionary<long, string>();
    public bool IsSetup => Section == "appraisal-cycles";
    public bool IsObjective => Section is "corporate-kpi" or "site-operational-kpi";
    public bool Can(string right, string? action = null) => Enabled && (right switch { "create" => Actor.Access.CanCreate, "edit" => Actor.Access.CanEdit, "approve" => Actor.Access.CanApprove, "export" => Actor.Access.CanExport, _ => true }) && (action == null || Actor.Access.AllowedActions.Contains("appraisal." + action));
    private static List<AppraisalSectionDraft> ReadTemplateSections(
        IReadOnlyList<AppraisalFormSection> sections, IReadOnlyList<AppraisalCriterion> criteria)
        => sections.Select(section => new AppraisalSectionDraft
        {
            Name = section.Name,
            Kind = section.Kind,
            Weight = section.Weight,
            Criteria = criteria.Where(c => c.SectionId == section.Id && c.CriterionKind == "RATING")
                .Select(c => new AppraisalCriterionDraft
                {
                    Name = c.CriterionName, Description = c.Description, Guidance = c.RatingGuidance,
                    Weight = c.WeightPercentage, Minimum = c.MinScore, Maximum = c.MaxScore, IsRequired = c.IsRequired
                }).ToList()
        }).ToList();

    public string CopySetupLink(string mode, long source) => Url.Page("/Dashboard/Appraisals",
        new { roleDashboard = Definition.Slug, section = Section, Mode = mode, CopyFrom = source })!;

    [BindProperty(SupportsGet = true)] public long? CopyFrom { get; set; }
    [BindProperty(SupportsGet = true)] public string? Mode { get; set; }
    [BindProperty(SupportsGet = true)] public long? Id { get; set; }
    [BindProperty(SupportsGet = true)] public bool AssignmentWizard { get; set; }
    [BindProperty(SupportsGet = true)] public bool ObjectiveDialog { get; set; }
    [BindProperty(SupportsGet = true)] public long? FocusKpiId { get; set; }
    [BindProperty(SupportsGet = true, Name = "kpi")] public long? Kpi { get; set; }
    [BindProperty(SupportsGet = true, Name = "edit")] public int? KpiEdit { get; set; }
    [BindProperty(SupportsGet = true)] public string? KpiTab { get; set; }
    public IReadOnlyDictionary<long, IReadOnlyList<AppraisalGoalVersion>> KpiVersions { get; private set; } = new Dictionary<long, IReadOnlyList<AppraisalGoalVersion>>();
    public IReadOnlyDictionary<long, decimal> KpiCycleWeights { get; private set; } = new Dictionary<long, decimal>();
    public AppraisalObjectiveRow? FocusedCorporateKpi { get; private set; }
    [BindProperty(SupportsGet = true)] public bool Archived { get; set; }
    [BindProperty(SupportsGet = true)] public string? Attention { get; set; }
    [BindProperty(SupportsGet = true)] public long? CycleFilter { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? State { get; set; }
    [BindProperty(SupportsGet = true)] public string? TemplateStatus { get; set; }
    [BindProperty(SupportsGet = true)] public int PageNumber { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public long? DepartmentFilter { get; set; }
    [BindProperty(SupportsGet = true)] public long? SiteFilter { get; set; }
    public IReadOnlyList<AppraisalOrganisation> RegisterOrganisation { get; private set; } = [];
    [BindProperty(SupportsGet = true)] public string? ReviewFilter { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReviewSort { get; set; }
    [BindProperty(SupportsGet = true)] public bool ReviewDescending { get; set; }
    [BindProperty(SupportsGet = true)] public int ReviewPageSize { get; set; } = 25;
    [BindProperty(SupportsGet = true)] public string? ReviewView { get; set; }
    public bool IsAssignmentWorkspace => Section == "staff-scorecard" && Mode == "assign";
    public IReadOnlyList<AppraisalCycleRow> WizardCycles { get; private set; } = [];
    public bool ShowAssignmentDialog => Ready && IsAssignmentWorkspace && AssignmentWizard && CanManageAssignment("assign");
    public bool ShowObjectiveDialog => Ready && IsObjective && Can("create") &&
        (Mode != "objective" && HttpMethods.IsGet(Request.Method) ||
            Mode == "objective" && ObjectiveDialog && !Id.HasValue);
    public string CorporatePopupLink(long? id, bool edit = false, string? tab = null) =>
        Url.Page("/Dashboard/Appraisals", new { roleDashboard = Definition.Slug, section = Section, Mode = Mode == "table" ? "table" : null,
            CycleFilter, Search, Archived = Archived ? true : (bool?)null, Attention, PageNumber,
            kpi = id, edit = edit ? 1 : (int?)null, KpiTab = tab })!;
    public Dictionary<long, long[]> WizardParticipantCycles { get; private set; } = [];
    public bool IsCycleProgress => IsSetup && Mode == "progress";
    private ModuleAccess? AssignmentAccess { get; set; }
    public IReadOnlyDictionary<long, string> CycleManagerChoices { get; private set; } = new Dictionary<long, string>();
    public bool CanManageAssignment(string action) => Enabled && AssignmentAccess is { CanEdit: true } access &&
        access.AllowedActions.Contains("appraisal." + action);
    public bool CanOpenAssignments => CanManageAssignment("assign") || CanManageAssignment("reassign") || CanManageAssignment("cancel");
    public string? AssignedReviewerRoute { get; private set; }
    public bool IsStaffRegister => Section == "staff-scorecard" && Mode == null && !Id.HasValue;
    public bool IsMyScorecardRegister => Section == "my-scorecard" && !Id.HasValue;
    public bool IsSelfAssessmentRegister => Section == "self-assessment" && !Id.HasValue;
    public bool IsMyAppraisalHub => Section is ("my-appraisal" or "self-assessment") && !Id.HasValue;
    public MyScorecardOverview? ScorecardOverview { get; private set; }
    public IReadOnlyDictionary<long, string> ScorecardFeedback { get; private set; } = new Dictionary<long, string>();
    public AppraisalListRow? CurrentAppraisal { get; private set; }
    public long? UrgentAppraisalId { get; private set; }
    public int MyReviewTabCount { get; private set; }
    public int StaffPageSize => ReviewPageSize is 10 or 25 or 50 or 100 ? ReviewPageSize : 25;
    public IReadOnlyList<StaffScorecardFacet> StaffFacets { get; private set; } = [];
    private StaffScorecardOptions StaffOptions(int pageSize) => new(Today, ReviewFilter, ReviewSort, ReviewDescending, pageSize, DepartmentFilter, SiteFilter);
    private StaffScorecardOptions SelfAssessmentOptions(int pageSize) => new(Today, ReviewFilter, "assessment", false, pageSize);
    private StaffScorecardOptions MyScorecardOptions() => new(Today, ReviewFilter, "deadline", false, 25);

    public string MyScorecardLink(string? filter, string? stage, int page = 1, string? view = null, bool clear = false, bool export = false, int? pageSize = null)
        => Url.Page("/Dashboard/Appraisals", export ? "Export" : null, new
        {
            roleDashboard = Definition.Slug, section = Section, CycleFilter = clear ? null : CycleFilter,
            Search = clear ? null : Search, State = stage, ReviewFilter = filter, PageNumber = page,
            ReviewView = (view ?? ReviewView) == "list" ? "list" : null,
            ReviewPageSize = Section == "self-assessment" ? (int?)(pageSize ?? StaffPageSize) : null
        })!;

    public string StaffLink(string? reviewFilter, string? state, string? sort, bool descending, int page = 1, string? view = null, bool export = false, bool clear = false)
        => Url.Page("/Dashboard/Appraisals", export ? "Export" : null, new
        {
            roleDashboard = Definition.Slug, section = Section,
            CycleFilter = clear ? null : CycleFilter, Search = clear ? null : Search, State = state, ReviewFilter = reviewFilter,
            ReviewSort = sort, ReviewDescending = descending ? true : (bool?)null,
            DepartmentFilter = clear ? null : DepartmentFilter, SiteFilter = clear ? null : SiteFilter,
            ReviewPageSize = StaffPageSize, ReviewView = view ?? ReviewView, PageNumber = page
        })!;

    [BindProperty] public AppraisalEdit Input { get; set; } = new();
    [TempData] public string? Message { get; set; }
    public DateOnly Today { get; private set; }
    public TimeZoneInfo CompanyZone { get; private set; } = TimeZoneInfo.Utc;
    public string Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, CompanyZone).ToString("dd MMM yyyy HH:mm zzz");
    public IReadOnlyList<AppraisalCycleRow> Cycles { get; private set; } = [];
    public IReadOnlyList<AppraisalCycleRow> CycleRegister { get; private set; } = [];
    public AppraisalCycleRow? FocusedCycleOutsideRegister { get; private set; }
    public IReadOnlyList<AppraisalTemplateRow> Templates { get; private set; } = [];
    public IReadOnlySet<long> HrFinalizerIds { get; private set; } = new HashSet<long>();
    public IReadOnlySet<long> ReviewerIds { get; private set; } = new HashSet<long>();
    public IReadOnlyList<AppraisalPerson> People { get; private set; } = [];
    public CorporateKpiSummary? KpiSummary { get; private set; }
    public ILookup<long, CorporateKpiReading>? KpiReadings { get; private set; }
    public IReadOnlyList<AppraisalObjectiveRow> Objectives { get; private set; } = [];
    public IReadOnlyList<LinkedSiteKpi>? LinkedSiteKpis { get; private set; }
    public IReadOnlyList<AppraisalGoalVersion> ObjectiveHistory { get; private set; } = [];
    public IReadOnlyDictionary<long, string> SiteParentTitles { get; private set; } = new Dictionary<long, string>();
    public IReadOnlyDictionary<long, long> SiteParentGoalIds { get; private set; } = new Dictionary<long, long>();
    public IReadOnlyList<AppraisalObjectiveRow> ParentObjectives { get; private set; } = [];
    public IReadOnlyList<BranchSite> Branches { get; private set; } = [];
    public IReadOnlyList<AppraisalListRow> Participants { get; private set; } = [];
    public IReadOnlyList<AppraisalListRow> Rows { get; private set; } = [];
    public int Total { get; private set; }
    public int AssignedPageSize => ReviewPageSize is 10 or 25 or 50 or 100
        ? (Request.Query.ContainsKey(nameof(ReviewPageSize)) ? ReviewPageSize : 10) : 10;
    public int RegisterPageSize => IsTeam ? AssignedPageSize : IsStaffRegister || IsSelfAssessmentRegister ? StaffPageSize : 25;
    private StaffScorecardOptions AssignedOptions(int pageSize) => new(Today, null, ReviewSort, ReviewDescending, pageSize);
    public Dictionary<string, int> AssignedTabCounts { get; } = new(StringComparer.Ordinal);
    public string AssignedListLink(string? search, long? cycle, string? state, string? sort, bool descending, int page = 1) =>
        Url.Page("/Dashboard/Appraisals", new { roleDashboard = Definition.Slug, section = Section, Search = search,
            CycleFilter = cycle, State = state, ReviewSort = sort, ReviewDescending = descending ? true : (bool?)null,
            ReviewPageSize = AssignedPageSize, PageNumber = page })!;
    public int Pages => Math.Max(1, (Total + RegisterPageSize - 1) / RegisterPageSize);
    public int SelfAssessmentTaskCount { get; private set; }
    public DateOnly? NextSelfAssessmentDeadline { get; private set; }
    public bool CanViewCycleFeedback { get; private set; }
    public bool EditCycleTemplateLocked { get; private set; }
    public bool CanViewIndividualRegister { get; private set; }
    public bool CanCreateCycleFeedback { get; private set; }
    public List<CycleFeedbackProgress> CycleFeedback { get; private set; } = [];
    public IReadOnlyDictionary<long, CycleFeedbackTotals>? RoadmapFeedbackTotals { get; private set; }
    public string FeedbackLink(long? round = null, bool create = false, long? cycle = null) => Url.Page("/Dashboard/Feedback", new { roleDashboard = Definition.Slug, section = "appraisal-360", Id = round, CycleFilter = cycle ?? Id, Create = create })!;
    public IReadOnlyList<EmployeeFeedback> FeedbackSummaries { get; private set; } = [];
    public AppraisalDetail? Detail { get; private set; }
    public TaskScoreBreakdown? TaskPerformance { get; private set; }
    public bool TaskCalendarReady { get; private set; }
    public AppraisalTaskPolicy? TaskPolicy { get; private set; }

    public AppraisalFormVersion? Template { get; private set; }
    public IReadOnlyList<AppraisalFormSection> TemplateSections { get; private set; } = [];
    public IReadOnlyList<AppraisalCriterion> TemplateCriteria { get; private set; } = [];
    public string Link(string? mode = null, long? id = null, int? page = null) => Url.Page("/Dashboard/Appraisals", new { roleDashboard = Definition.Slug, section = Section, Mode = mode, Id = id, CycleFilter = CycleFilter ?? (Section == "corporate-kpi" ? 0L : (long?)null), Search, State, Archived = Archived ? true : (bool?)null, Attention, TemplateStatus = mode is "template" or "templates" ? TemplateStatus : null, PageNumber = page ?? PageNumber, ReviewFilter, ReviewSort, ReviewDescending = ReviewDescending ? true : (bool?)null, ReviewPageSize = IsTeam ? AssignedPageSize : Section == "staff-scorecard" ? StaffPageSize : (int?)null, ReviewView, DepartmentFilter, SiteFilter })!;
    public static string Label(string value) => value == "HR_REVIEW" ? Loc.T("Pending Finalization") : Loc.T(System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.Replace('_', ' ').ToLowerInvariant()));
    public static string HrFinalizerLabel(long? assignedId, string? name, string state) =>
        assignedId.HasValue
            ? (string.IsNullOrWhiteSpace(name) ? Loc.T("Assigned finalizer unavailable") : name)
            : state is "FINALIZED" or "RELEASED" or "ACKNOWLEDGED" or "CANCELLED"
                ? Loc.T("No HR finalizer was assigned")
                : Loc.T("Any eligible HR can finalize");

    public static int PersonalReviewStage(AppraisalListRow row) => row.State switch
    {
        "GOAL_DRAFT" or "GOALS_PENDING" => 0,
        "SELF_ASSESSMENT" => 1,
        "MANAGER_REVIEW" => 2,
        "HR_REVIEW" => 3,
        "FINALIZED" or "RELEASED" or "ACKNOWLEDGED" => 4,
        _ => -1
    };
    public bool CanActOnAppraisal(AppraisalListRow row) => !row.Legacy && (row.State switch
    {
        "GOAL_DRAFT" => row.CycleState == "OPEN" && Can("edit", "goals.submit"),
        "SELF_ASSESSMENT" => row.CycleState == "OPEN" && Can("edit", "self.submit"),
        "RELEASED" => (row.CycleState is "OPEN" or "CLOSED") && Can("edit", "acknowledge"),
        _ => false
    });
    public string AppraisalActionUrl(AppraisalListRow row) => Link("view", row.Id) + (row.State switch
    {
        "GOAL_DRAFT" when CanActOnAppraisal(row) => "#appraisal-goals",
        "SELF_ASSESSMENT" when CanActOnAppraisal(row) => "#appraisal-self",
        "RELEASED" or "ACKNOWLEDGED" => "#my-panel-result",
        _ => ""
    });
    private async Task Initialize(CancellationToken ct)
    {
        Actor = await service.AccessAsync(Section, ct); Definition = await navigation.GetDefinitionAsync(User, ct) ?? throw new UnauthorizedAccessException();
        var workspace = Section switch
        {
            "my-appraisal" or "self-assessment" => new[] { ("my-appraisal", Loc.T("My reviews")), ("self-assessment", Loc.T("Self assessment")) },
            "team-appraisals" or "review-subordinates" or "team-scorecards" => new[] { ("team-appraisals", Loc.T("My assignments")), ("review-subordinates", Loc.T("Review tasks")), ("team-scorecards", Loc.T("Scorecards")) },
            _ => Array.Empty<(string, string)>()
        };
        var tabs = new List<(string Slug, string Label)>();
        foreach (var (slug, label) in workspace)
        {
            try
            {
                if (slug != Section) await service.AccessAsync(slug, ct);
                tabs.Add((slug, label));
            }
            catch (UnauthorizedAccessException) { /* A workspace only advertises granted tabs. */ }
        }
        WorkspaceTabs = tabs;
        if (Section == "staff-scorecard" && Actor.Access.CanViewSensitive && Actor.Access.DataScope == "COMPANY")
        {
            try { AssignmentAccess = (await service.AccessAsync("appraisal-cycles", ct)).Access; }
            catch (UnauthorizedAccessException) { /* Keep the existing assignment access requirements. */ }
        }
        CompanyZone = await time.GetTimeZoneAsync(ct); Today = await time.GetTodayAsync(ct); Ready = await service.ReadyAsync(ct);
    }
    private async Task Load(bool editor, CancellationToken ct, long? previewCycleId = null)
    {
        if (!Ready) return;
        if (IsAssignmentWorkspace)
        {
            if (!CanOpenAssignments) throw new UnauthorizedAccessException();
            if (AssignmentWizard && !CanManageAssignment("assign")) throw new UnauthorizedAccessException();
            Cycles = (await service.CycleRowsAsync("appraisal-cycles", ct, Id))
                .Where(row => row.Cycle.WorkflowVersion == 2 && row.Cycle.WorkflowState is "DRAFT" or "OPEN").ToList();
            if (Id is long assignmentCycle)
            {
                if (!Cycles.Any(row => row.Cycle.Id == assignmentCycle))
                    throw new KeyNotFoundException();
                Participants = await service.ParticipantsAsync("appraisal-cycles", assignmentCycle, ct);
                if (!AssignmentWizard && (CanManageAssignment("assign") || CanManageAssignment("reassign")))
                    await LoadAssignmentPeople(ct);
            }
            if (ShowAssignmentDialog) await LoadAssignmentDialog(ct);
            return;
        }

        if (IsSetup && Id is long taskCycle && Mode == "cycle" && await AppraisalTaskService.ReadyAsync(db, ct))
        {
            var valid = await db.Set<AppraisalCycle>().AnyAsync(c => c.Id == taskCycle && c.CompanyId == Actor.CompanyId
                && c.WorkflowVersion == 2 && c.DeletedAt == null, ct);
            if (valid)
            {
                TaskCalendarReady = true;
                TaskPolicy = await db.Set<AppraisalTaskPolicy>().AsNoTracking().SingleOrDefaultAsync(p => p.CycleId == taskCycle, ct)
                    ?? new AppraisalTaskPolicy { CycleId = taskCycle };
            }
        }
        if (!IsSetup)
            Cycles = await service.CycleRowsAsync(Section, ct);
        if (IsSetup)
        {
            if ((Mode == "cycle" || IsCycleProgress) && Id is long cycleId)
                Cycles = [await service.SetupCycleAsync(Actor, cycleId, ct)];
            if (Id.HasValue && (Mode == "cycle" || IsCycleProgress) && HttpContext.RequestServices.GetService<FeedbackService>() is { } cycleFeedback && await cycleFeedback.Ready(ct))
            {
                try {
                    var hr = await cycleFeedback.Hr("view", ct);
                    CycleFeedback = await cycleFeedback.CycleProgress(Id.Value, ct);
                    CanViewCycleFeedback = true; CanCreateCycleFeedback = hr.Access.CanCreate;
                } catch (UnauthorizedAccessException) { /* Feedback has separate confidential HR permissions. */ }
            }
            if (Mode == null)
            {
                var register = await service.CycleRegisterAsync(Section, Search, State, PageNumber, ct, previewCycleId);
                CycleRegister = register.Rows;
                Total = register.Total;
                PageNumber = register.Page;
                var drawerRows = CycleRegister;
                if (long.TryParse(Request.Query["FocusCycleId"], out var focusCycleId) && focusCycleId > 0
                    && !CycleRegister.Any(row => row.Cycle.Id == focusCycleId))
                {
                    var focused = await service.CycleRegisterAsync(Section, null, null, 1, ct, cycleId: focusCycleId);
                    FocusedCycleOutsideRegister = focused.Rows.SingleOrDefault();
                    if (FocusedCycleOutsideRegister is { } row) drawerRows = [..CycleRegister, row];
                }
                var feedbackCycleIds = drawerRows.Where(row => row.Cycle.WorkflowVersion == 2)
                    .Select(row => row.Cycle.Id).ToArray();
                if (feedbackCycleIds.Length > 0 && HttpContext.RequestServices.GetService<FeedbackService>() is { } roadmapFeedback)
                {
                    try
                    {
                        if (await roadmapFeedback.Ready(ct))
                            (RoadmapFeedbackTotals, CanCreateCycleFeedback) = await roadmapFeedback.CycleProgressTotalsAsync(feedbackCycleIds, ct);
                    }
                    catch (UnauthorizedAccessException) { /* Feedback progress uses the existing confidential HR grant. */ }
                }
                var versions = drawerRows.Select(r => r.Cycle.TemplateVersionId).OfType<long>().Distinct().ToArray();
                if (versions.Length > 0)
                {
                    CycleTemplateCodes = await (
                        from version in db.Set<AppraisalFormVersion>()
                        join template in db.Set<AppraisalForm>() on version.AppraisalFormId equals template.Id
                        where versions.Contains(version.Id) && version.DeletedAt == null
                            && template.CompanyId == Actor.CompanyId && template.DeletedAt == null
                        select new { version.Id, template.FormCode })
                        .ToDictionaryAsync(template => template.Id, template => template.FormCode, ct);
                }
            }
            if (Mode == "templates") { var register = await service.TemplateRegisterAsync(Section, Search, PageNumber, ct, TemplateStatus); Templates = register.Rows; Total = register.Total; PageNumber = register.Page; }
            else if (Mode == "cycle") Templates = await service.TemplatesAsync(Section, ct);
            CycleCounts = await service.SetupCycleCountsAsync(Actor, ct);
            TemplateCounts = await service.SetupTemplateCountsAsync(Actor, ct);
            if (Mode is "templates" or "cycle")
                TemplateMetadata = await service.SetupTemplateMetadataAsync(Actor, Templates.Select(t => t.Version.Id).ToArray(), ct);
            if (Mode == "cycle" && !Id.HasValue && Can("create", "cycle.manage"))
            {
                var versions = Templates.Where(t => t.Version.IsImmutable && !t.Version.IsRetired && t.Version.ScoringVersion == 2)
                    .Select(t => t.Version.Id).ToArray();
                var sections = await db.Set<AppraisalFormSection>().AsNoTracking()
                    .Where(section => versions.Contains(section.FormVersionId) && section.DeletedAt == null)
                    .OrderBy(section => section.DisplayOrder).ToListAsync(ct);
                CycleTemplateSections = sections.ToLookup(section => section.FormVersionId);
            }
            if ((Mode == null && Can("edit", "assign")) || (Id.HasValue && IsCycleProgress))
            {
                try
                {
                    var register = await service.AccessAsync("staff-scorecard", ct);
                    CanViewIndividualRegister = register.Access.CanViewSensitive && register.Access.DataScope == "COMPANY";
                }
                catch (UnauthorizedAccessException) { }
            }
            if (Id.HasValue && IsCycleProgress)
            {
                Participants = await service.ParticipantsAsync(Section, Id.Value, ct);
            }
            if (Mode == "cycle" && ((!Id.HasValue && Can("create", "cycle.manage")) ||
                (Cycles.FirstOrDefault()?.Cycle is { WorkflowVersion: 2 } owned && owned.CreatedBy == Actor.UserId &&
                    owned.WorkflowState != "CLOSED" && Can("edit", "cycle.manage"))))
                CycleManagerChoices = await service.CycleManagerChoicesAsync(Actor, ct);
            if (Mode == "template" && Id.HasValue)
            {
                var t = await service.TemplateDetailAsync(Section, Id.Value, ct); Template = t.Version; TemplateSections = t.Sections; TemplateCriteria = t.Criteria;
                if (editor) Input = new() { Id = t.Version.Id, Code = t.Code, Version = Convert.ToBase64String(t.Version.RowVersion), Name = t.Version.VersionName, PeriodStart = t.Version.EffectiveFrom, Sections = ReadTemplateSections(t.Sections, t.Criteria) };
            }
            if (Mode == "cycle" && Id is long editedCycle && Request.Query["CycleEditPopup"] == "1")
                EditCycleTemplateLocked = await db.Set<Appraisal>().AnyAsync(appraisal => appraisal.AppraisalCycleId == editedCycle, ct);
            if (Mode == "cycle" && Id.HasValue && editor)
            {
                var c = Cycles.SingleOrDefault(x => x.Cycle.Id == Id)?.Cycle ?? throw new KeyNotFoundException();
                Input = new() { Id = c.Id, Version = Convert.ToBase64String(c.RowVersion), Code = c.CycleCode, Name = c.CycleName, CycleManagerIds = c.CycleManagerIds.ToList(), PeriodStart = c.PeriodStart, PeriodEnd = c.PeriodEnd, TemplateVersionId = c.TemplateVersionId ?? 0, GoalsDue = c.GoalsDue ?? Today, SelfDue = c.SelfDue ?? Today, ManagerDue = c.ManagerDue ?? Today, FinalizationDue = c.FinalizationDue ?? Today };
            }
            else if (editor && Mode == "cycle") Input = new() { PeriodStart = Today, PeriodEnd = Today.AddDays(30), GoalsDue = Today.AddDays(7), SelfDue = Today.AddDays(15), ManagerDue = Today.AddDays(23), FinalizationDue = Today.AddDays(30) };
            if (editor && !Id.HasValue && CopyFrom is long source)
            {
                if (Mode == "template" && Can("create", "template.manage"))
                {
                    var original = await service.TemplateDetailAsync(Section, source, ct);
                    if (original.Version.ScoringVersion == 2)
                    {
                        Input.Name = original.Version.VersionName;
                        Input.Sections = ReadTemplateSections(original.Sections, original.Criteria);
                    }
                }
                if (Mode == "cycle" && Can("create", "cycle.manage"))
                {
                    var original = (await service.SetupCycleAsync(Actor, source, ct)).Cycle;
                    if (original.WorkflowVersion == 2)
                    {
                        Input.Name = original.CycleName;
                        Input.PeriodStart = original.PeriodStart;
                        Input.PeriodEnd = original.PeriodEnd;
                        Input.GoalsDue = original.GoalsDue ?? Input.GoalsDue;
                        Input.SelfDue = original.SelfDue ?? Input.SelfDue;
                        Input.ManagerDue = original.ManagerDue ?? Input.ManagerDue;
                        Input.FinalizationDue = original.FinalizationDue ?? Input.FinalizationDue;
                        Input.TemplateVersionId = original.TemplateVersionId ?? 0;
                    }
                }
            }
            if(Mode=="cycle"&&Input.TemplateVersionId>0&&!Templates.Any(t=>t.Version.Id==Input.TemplateVersionId)){
                var pinned=await service.TemplateDetailAsync(Section,Input.TemplateVersionId,ct);
                Templates=Templates.Append(new AppraisalTemplateRow(pinned.Version,pinned.Code,pinned.Version.VersionName)).ToList();
            }

        }
        else if (IsObjective)
        {
            if (Section == "corporate-kpi" && Mode != "objective")
            {
                // All cycles is the default; zero is the select's explicit All value.
                if (CycleFilter == 0)
                    CycleFilter = null;
            }

            People = await service.PeopleAsync(Section, ct); Branches = await db.BranchSites.AsNoTracking().Where(b => b.CompanyId == Actor.CompanyId && b.IsActive && b.DeletedAt == null).OrderBy(b => b.SiteName).ToListAsync(ct);
            if (Mode != "objective") { var register = await service.ObjectiveRegisterAsync(Section, CycleFilter, Search, PageNumber, ct, Section == "corporate-kpi" && Archived); Objectives = register.Rows; Total = register.Total; PageNumber = register.Page; }
            else if (Id is long objectiveId)
                Objectives = [await service.ObjectiveDetailAsync(Section, objectiveId, ct)];
            if (Section == "site-operational-kpi" && (Mode == "objective" || ShowObjectiveDialog))
            {
                var pinned = Mode == "objective" ? Objectives.SingleOrDefault()?.Version.ParentVersionId : null;
                var parentCycle = ShowObjectiveDialog ? null : Objectives.SingleOrDefault()?.Goal.CycleId ?? CycleFilter;
                ParentObjectives = await service.ObjectivesAsync(Section, parentCycle, ct, true, pinned);
            }
            if (Section == "site-operational-kpi")
            {
                // Presentation data only: preserve the existing register, scope and write handlers.
                var parentIds = Objectives.SelectMany(o => new[] { o.Version.ParentVersionId, o.PublishedDefinition?.ParentVersionId })
                    .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
                var parents = await (from v in db.Set<AppraisalGoalVersion>().AsNoTracking()
                    join g in db.Set<AppraisalGoal>().AsNoTracking() on v.GoalId equals g.Id
                    where parentIds.Contains(v.Id) && g.CompanyId == Actor.CompanyId && g.Kind == "CORPORATE" && g.DeletedAt == null
                    select new { v.Id, v.Title, v.GoalId }).ToListAsync(ct);
                SiteParentTitles = parents.ToDictionary(p => p.Id, p => p.Title);
                SiteParentGoalIds = parents.ToDictionary(p => p.Id, p => p.GoalId);
                var siteIds = Objectives.Select(o => o.Goal.Id).ToArray();
                var readings = await (from g in db.Set<AppraisalGoal>().AsNoTracking()
                    where siteIds.Contains(g.Id) && g.CompanyId == Actor.CompanyId && g.Kind == "SITE" && g.DeletedAt == null
                    from reading in (from v in db.Set<AppraisalGoalVersion>().AsNoTracking()
                        join m in db.Set<AppraisalKpiMeasurement>().AsNoTracking() on v.Id equals m.GoalVersionId
                        where v.GoalId == g.Id && v.IsPublished
                        orderby m.Id descending
                        select new { v, m }).Take(30)
                    select new CorporateKpiReading(g.Id, reading.v.Id, reading.v.VersionNo, reading.v.Target, reading.m.Actual, reading.m.RecordedAt)).ToListAsync(ct);
                KpiReadings = readings.ToLookup(r => r.GoalId);
            }
            if (Section == "corporate-kpi")
            {
                var goalIds = Objectives.Select(row => row.Goal.Id).ToArray();
                if (Mode != "objective" && (Kpi ?? FocusKpiId) is long focusId)
                {
                    FocusedCorporateKpi = Objectives.FirstOrDefault(row => row.Goal.Id == focusId)
                        ?? await service.ObjectiveDetailAsync(Section, focusId, ct);
                    if (!goalIds.Contains(focusId)) goalIds = [.. goalIds, focusId];
                }
                if (goalIds.Length > 0)
                {
                    LinkedSiteKpis = await service.LinkedSiteKpisAsync(Actor.CompanyId, goalIds, ct);
                    KpiReadings = await service.CorporateMeasurementsAsync(goalIds, ct);
                    var versions = await db.Set<AppraisalGoalVersion>().AsNoTracking()
                        .Where(v => goalIds.Contains(v.GoalId)).OrderByDescending(v => v.VersionNo).ToListAsync(ct);
                    KpiVersions = versions.GroupBy(v => v.GoalId).ToDictionary(g => g.Key,
                        g => (IReadOnlyList<AppraisalGoalVersion>)g.Take(100).ToList());
                }
                if (KpiEdit == 1)
                    await LoadCorporateEditorInput(editor, ct);
                if (Mode != "objective" && CycleFilter is long cycle)
                    KpiSummary = await service.CorporateSummaryAsync(cycle, Today, ct);
            }
            if (Mode == "objective" && Id.HasValue && editor)
            {
                var x = Objectives.SingleOrDefault(o => o.Goal.Id == Id) ?? throw new KeyNotFoundException();
                ObjectiveHistory = await db.Set<AppraisalGoalVersion>().AsNoTracking().Where(v => v.GoalId == x.Goal.Id).OrderByDescending(v => v.VersionNo).Take(100).ToListAsync(ct);
                Input = new() { Id = x.Goal.Id, Version = Convert.ToBase64String(x.Goal.RowVersion), Name = x.Version.Title, Description = x.Version.Description, Direction = x.Version.Direction, Unit = x.Version.Unit, Target = x.Version.Target, Weight = x.Version.Weight, RollupMode = x.Version.RollupMode, IsRequired = x.Version.IsRequired, DueDate = x.Version.DueDate, CycleId = x.Goal.CycleId, EmployeeId = x.Goal.OwnerEmployeeId, BranchId = x.Goal.BranchId, ParentVersionId = x.Version.ParentVersionId, Actual = x.Goal.ProgressActual };
            }
            else if (editor && (Mode == "objective" || ShowObjectiveDialog) && KpiEdit != 1) Input = new() { CycleId = CycleFilter ?? 0, DueDate = Today, Weight = 100 };
        }
        else if (IsReview)
        {
            if (Id.HasValue)
            {
                Detail = await service.DetailAsync(Section, Id.Value, ct);
                if (IsOwn && await AppraisalTaskService.ReadyAsync(db, ct))
                {
                    var review = Detail;
                    if (!review.Legacy && review.ReleasedAt.HasValue)
                    {
                        var snapshot = await db.Set<AppraisalReviewVersion>().AsNoTracking()
                            .Where(v => v.AppraisalId == review.Id && v.Revision == review.Revision && v.Kind == "FINAL")
                            .Select(v => v.PayloadJson).SingleOrDefaultAsync(ct);
                        if (snapshot != null)
                        {
                            using var document = JsonDocument.Parse(snapshot);
                            if (document.RootElement.GetProperty("payload").TryGetProperty("taskPerformance", out var breakdown)
                                && breakdown.ValueKind == JsonValueKind.Object)
                                TaskPerformance = breakdown.Deserialize<TaskScoreBreakdown>();
                        }
                    }
                    else if (!review.Legacy)
                    {
                        var cycleId = await db.Set<Appraisal>().Where(a => a.Id == review.Id)
                            .Select(a => a.AppraisalCycleId).SingleAsync(ct);
                        TaskPerformance = await AppraisalTaskService.ScoreAsync(db, Actor.CompanyId, cycleId,
                            review.EmployeeId, DateTimeOffset.UtcNow, CompanyZone, ct);
                    }
                }
                if (Section == "my-appraisal" && Actor.EmployeeId.HasValue && HttpContext.RequestServices.GetService<FeedbackService>() is { } feedback && await feedback.Ready(ct))
                {
                    var cycle = await db.Set<Appraisal>().Where(a => a.Id == Id.Value).Select(a => a.AppraisalCycleId).SingleAsync(ct);
                    FeedbackSummaries = await feedback.Released(cycle, Actor.EmployeeId.Value, ct);
                }
                if (Section is "team-appraisals" or "review-subordinates" or "staff-scorecard" && HttpContext.RequestServices.GetService<FeedbackService>() is { } reviewerFeedback && await reviewerFeedback.Ready(ct))
                {
                    try { FeedbackSummaries = await reviewerFeedback.ReviewerSummaries(Section, Id.Value, ct); }
                    catch (UnauthorizedAccessException) { /* Unassigned administrators do not receive released employee feedback. */ }
                }
                Objectives = await service.ObjectivesAsync(Section, null, ct);
                if (Section == "staff-scorecard")
                {
                    People = await service.PeopleAsync(Section, ct);
                    if (Detail.State is "GOALS_PENDING" or "MANAGER_REVIEW")
                        AssignedReviewerRoute = await service.AssignedReviewerRouteAsync(Actor, Detail.Id, ct);
                }
                if (editor)
                {
                    Input = new() { Id = Detail.Id, Version = Detail.Version, Comments = IsOwn ? Detail.SelfComments : Detail.ManagerComments, DueDate = Today };
                    var existing = IsOwn ? Detail.SelfInputs : Detail.ManagerInputs;
                    Input.Inputs = Detail.Criteria.Where(c => c.CriterionKind == "RATING").Select(c => { var x = existing.SingleOrDefault(e => e.CriterionId == c.Id); return new AppraisalInputDraft { CriterionId = c.Id, Value = x?.Value, NotApplicable = x?.NotApplicable ?? false, NotApplicableReason = x?.NotApplicableReason, Comments = x?.Comments }; }).Concat(Detail.Goals.Where(g => g.SectionId.HasValue).Select(g => { var x = existing.SingleOrDefault(e => e.GoalVersionId == g.Id); return new AppraisalInputDraft { GoalVersionId = g.Id, Value = x?.Value, NotApplicable = x?.NotApplicable ?? false, NotApplicableReason = x?.NotApplicableReason, Comments = x?.Comments }; })).ToList();
                    if (Mode == "goal" && Request.Query.TryGetValue("goal", out var goal) && long.TryParse(goal, out var goalId))
                    {
                        var g = Detail.Goals.SingleOrDefault(x => x.GoalId == goalId) ?? throw new KeyNotFoundException(); Input.GoalId = goalId; Input.Name = g.Title; Input.Description = g.Description; Input.Direction = g.Direction; Input.Unit = g.Unit; Input.Target = g.Target; Input.Weight = g.Weight; Input.SectionId = g.SectionId; Input.DueDate = g.DueDate; Input.IsRequired = g.IsRequired; Input.ParentVersionId = g.ParentVersionId;
                    }
                }
            }
            else
            {
                if (IsStaffRegister) RegisterOrganisation = await service.RegisterOrganisationAsync(ct);
                var myAppraisal = Section == "my-appraisal";
                var list = await service.ReviewRegisterAsync(Section, Search, CycleFilter, State, PageNumber,
                    IsStaffRegister ? StaffOptions(StaffPageSize) : IsSelfAssessmentRegister ? SelfAssessmentOptions(StaffPageSize) :
                    IsMyScorecardRegister || myAppraisal ? MyScorecardOptions() : IsTeam ? AssignedOptions(AssignedPageSize) : null,
                    IsStaffRegister || IsMyScorecardRegister || IsMyAppraisalHub, ct);
                Rows = list.Rows; Total = list.Total; StaffFacets = list.Facets;
                if (IsTeam)
                {
                    foreach (var tab in WorkspaceTabs)
                        AssignedTabCounts[tab.Slug] = tab.Slug == Section ? Total :
                            (await service.ListAsync(tab.Slug, Search, CycleFilter, State, 1, ct)).Total;
                }
                PageNumber = Math.Clamp(PageNumber, 1, Pages);
                if (IsMyScorecardRegister)
                {
                    ScorecardOverview = await service.MyScorecardOverviewAsync(Today, ct);
                    ScorecardFeedback = await service.MyScorecardFeedbackAsync(Rows.Select(row => row.Id).ToArray(), ct);
                }
                if (myAppraisal)
                {
                    MyReviewTabCount = list.Facets.Sum(facet => facet.Count);
                    CurrentAppraisal = (await service.ReviewRegisterAsync(Section, null, CycleFilter, null, 1,
                        new(Today, "current", null, false, 1), false, ct)).Rows.FirstOrDefault();
                    if (list.Facets.Any(facet => facet.Actionable))
                    {
                        UrgentAppraisalId = (await service.ReviewRegisterAsync(Section, Search, CycleFilter, null, 1,
                            new(Today, "action", "deadline", false, 1), false, ct)).Rows.FirstOrDefault()?.Id;
                    }
                    ScorecardFeedback = await service.ReleasedManagerFeedbackAsync(Section, Rows.Select(row => row.Id).ToArray(), ct);
                }
                if (IsSelfAssessmentRegister && list.Facets.Any(facet => facet.Actionable))
                {
                    var next = await service.ReviewRegisterAsync(Section, Search, CycleFilter, null, 1,
                        new(Today, "action", "deadline", false, 1), false, ct);
                    NextSelfAssessmentDeadline = next.Rows.FirstOrDefault()?.Due;
                }
                if (IsMyAppraisalHub && WorkspaceTabs.Any(tab => tab.Slug == "self-assessment"))
                    SelfAssessmentTaskCount = await service.SelfAssessmentActionCountAsync(CycleFilter, ct);
                if (Section == "self-assessment" && WorkspaceTabs.Any(tab => tab.Slug == "my-appraisal"))
                    MyReviewTabCount = (await service.ListAsync("my-appraisal", null, CycleFilter, null, 1, ct)).Total;
                if (Section == "my-appraisal" && Actor.EmployeeId.HasValue && HttpContext.RequestServices.GetService<FeedbackService>() is { } feedback && await feedback.Ready(ct))
                    FeedbackSummaries = await feedback.Released(CycleFilter, Actor.EmployeeId.Value, ct);
            }
        }
    }

    private async Task LoadAssignmentDialog(CancellationToken ct)
    {
        WizardCycles = Cycles;
        await LoadAssignmentPeople(ct);
        var cycleIds = WizardCycles.Select(row => row.Cycle.Id).ToArray();
        var assignments = await db.Set<Appraisal>().AsNoTracking().Where(a => cycleIds.Contains(a.AppraisalCycleId))
            .Select(a => new { a.EmployeeId, a.AppraisalCycleId }).ToListAsync(ct);
        WizardParticipantCycles = assignments.GroupBy(a => a.EmployeeId)
            .ToDictionary(group => group.Key, group => group.Select(a => a.AppraisalCycleId).Distinct().ToArray());
    }

    private async Task LoadAssignmentPeople(CancellationToken ct)
    {
        People = await service.PeopleAsync("appraisal-cycles", ct);
        ReviewerIds = await service.ReviewerIdsAsync("appraisal-cycles", ct);
        HrFinalizerIds = await service.FinalizerIdsAsync("appraisal-cycles", ct);
    }

    private async Task LoadCorporateEditorInput(bool initializeInput, CancellationToken ct)
    {
        if (initializeInput)
        {
            if (FocusedCorporateKpi is { } x)
                Input = new() { Id = x.Goal.Id, Version = Convert.ToBase64String(x.Goal.RowVersion), Name = x.Version.Title, Description = x.Version.Description, Direction = x.Version.Direction, Unit = x.Version.Unit, Target = x.Version.Target, Weight = x.Version.Weight, RollupMode = x.Version.RollupMode, IsRequired = x.Version.IsRequired, DueDate = x.Version.DueDate, CycleId = x.Goal.CycleId, EmployeeId = x.Goal.OwnerEmployeeId };
            else Input = new() { CycleId = CycleFilter ?? 0, DueDate = Today, Weight = 100 };
        }
        KpiCycleWeights = await (from goal in db.Set<AppraisalGoal>().AsNoTracking()
            join version in db.Set<AppraisalGoalVersion>().AsNoTracking() on goal.CurrentVersionId equals version.Id
            where goal.CompanyId == Actor.CompanyId && goal.Kind == "CORPORATE" && goal.DeletedAt == null &&
                  goal.ArchivedAt == null && goal.Id != Input.Id
            group version by goal.CycleId into g select new { CycleId = g.Key, Weight = g.Sum(v => v.Weight) })
            .ToDictionaryAsync(x => x.CycleId, x => x.Weight, ct);
    }

    public async Task<IActionResult> OnGetCorporateEditorAsync(string roleDashboard, CancellationToken ct)
    {
        try
        {
            await Initialize(ct);
            if (Section != "corporate-kpi" || roleDashboard != Definition.Slug || KpiEdit != 1 || !Ready)
                return BadRequest();
            if (!ModelState.IsValid || Search?.Length > 150) return BadRequest();
            if (Kpi is long id)
                FocusedCorporateKpi = await service.ObjectiveDetailAsync(Section, id, ct);
            else if (!Can("create"))
                return Forbid();
            if (CycleFilter == 0) CycleFilter = null;
            Cycles = await service.CycleRowsAsync(Section, ct);
            People = await service.PeopleAsync(Section, ct);
            await LoadCorporateEditorInput(true, ct);
            return Partial("_CorporateKpiEditPopup", this);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
    }

    public async Task<IActionResult> OnGetSiteEditorAsync(string roleDashboard, CancellationToken ct)
    {
        try
        {
            await Initialize(ct);
            if (Section != "site-operational-kpi" || roleDashboard != Definition.Slug || Mode != "objective" || !Ready || !Id.HasValue)
                return NotFound();
            if (!ModelState.IsValid || Search?.Length > 150) return BadRequest();
            await Load(true, ct);
            return Partial("_SiteKpiEditor", this);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
    }

    public async Task<IActionResult> OnPostSiteEditorAsync(CancellationToken ct)
    {
        if (Section != "site-operational-kpi" || Mode != "objective" || !Id.HasValue || Id.Value != Input.Id)
            return BadRequest();
        var result = await OnPostAsync("save-objective", ct);
        if (result is RedirectResult redirect) return new JsonResult(new { redirect = redirect.Url });
        if (result is not PageResult) return result;
        Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        return Partial("_SiteKpiEditor", this);
    }

    public async Task<IActionResult> OnGetCyclePreviewAsync(string roleDashboard, long focusCycleId, CancellationToken ct)
    {
        try
        {
            await Initialize(ct);
            if (!IsSetup || roleDashboard != Definition.Slug || Mode != null || !Ready || focusCycleId <= 0)
                return NotFound();
            await Load(true, ct, focusCycleId);
            if (CycleRegister.SingleOrDefault() is not { } row) return NotFound();
            return Partial("_AppraisalCycleDrawer", (this, row, $"feedback-cycle-{focusCycleId}"));
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
    }

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken ct)
    {
        try
        {
            await Initialize(ct);
            if (Mode == "calculation-guide")
                return RedirectToPage("/Dashboard/CalculationGuide", new { roleDashboard = Definition.Slug });
            if (!ModelState.IsValid || Search?.Length > 150)
                return BadRequest(Loc.T("Check the filter values and keep search text under 150 characters."));

            if (Section == "corporate-kpi" && Mode == "objective")
                return LocalRedirect(CorporatePopupLink(Id, true));

            if (IsSetup && Mode == "assign")
                return RedirectToPage("/Dashboard/Appraisals", new { roleDashboard = Definition.Slug, section = "staff-scorecard", Mode, Id, AssignmentWizard });

            var destination = Section;
            if ((Id.HasValue || Section is "my-scorecard" or "team-scorecards") &&
                AppraisalAuthorization.ReviewWorkspace(Section) is { } workspace)
            {
                try
                {
                    var main = await service.AccessAsync(workspace, ct);
                    if (AppraisalAuthorization.CoversReviewAccess(main.Access, Actor.Access))
                        destination = workspace;
                }
                catch (UnauthorizedAccessException) { /* Keep the granted entry point. */ }
            }

            if (roleDashboard != Definition.Slug || destination != Section)
            {
                var path = Url.Page("/Dashboard/Appraisals", new { roleDashboard = Definition.Slug, section = destination });
                return LocalRedirect(path + Request.QueryString);
            }
            await Load(true, ct);
            if (IsCycleProgress && Id.HasValue && Request.Query["ParticipantProgressPopup"] == "1")
                return Ready ? Partial("_AppraisalParticipants", this) : NotFound();
            return Page();
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
    }
    public async Task<IActionResult> OnPostAsync(string operation, CancellationToken ct)
    {
        try
        {
            await Initialize(ct);
            if (Mode == "calculation-guide") return BadRequest();
            if (ObjectiveDialog && (!ShowObjectiveDialog || operation != "save-objective" || Input.Id != 0)) return BadRequest();
            if (!IsAssignmentWorkspace && (IsSetup || Section == "staff-scorecard") &&
                operation is ("assign" or "assign-many" or "reassign" or "assign-finalizer" or "cancel"))
                return Forbid();
            if (IsAssignmentWorkspace)
            {
                if (AssignmentWizard && operation == "assign-many") Id = Input.CycleId;
                var action = operation switch
                {
                    "assign-many" => "assign",
                    "assign-finalizer" or "reassign" => "reassign",
                    "cancel" => "cancel",
                    _ => null
                };
                if (action == null || !CanManageAssignment(action) || Id is not long cycleId)
                    return Forbid();
                if (operation == "assign-many" && Input.CycleId != cycleId)
                    return BadRequest();
                if (ModelState.IsValid)
                {
                    await service.ExecuteAsync("appraisal-cycles", operation, Input, ct);
                    Message = Loc.T(operation == "assign-many" ? "Appraisals assigned." : "Appraisal assignment updated.");
                    var destination = Link("assign", cycleId);
                    var popupMode = Request.Query["ManageAssignmentsPopup"].ToString();
                    if (popupMode is "1" or "assign")
                        destination = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(destination, "ManageAssignmentsPopup", popupMode);
                    return Redirect(destination);
                }
                await Load(false, ct);
                return Page();
            }
            if (!ModelState.IsValid) { await Load(false, ct); return Page(); }
            var result = await service.ExecuteAsync(Section, operation, Input, ct); Message = operation switch { "save-objective" when Section == "corporate-kpi" => Loc.T("KPI draft saved. Review it and publish when ready."), "publish-objective" when Section == "corporate-kpi" => Loc.T("KPI published. Record its actual progress or update its linked site results."), "objective-progress" when Section == "corporate-kpi" => Loc.T("Progress updated. Compare the actual result with the target."), "archive-objective" when Section == "corporate-kpi" => Loc.T("KPI archived. Choose Archived in Records to view its history."), "save-template" => Loc.T("Template draft saved. Publish it when ready to use in a cycle."), "publish-template" => Loc.T("Template published. You can now select it when adding a cycle."), "save-cycle" => Loc.T("Review cycle saved."), "assign" => Loc.T("Employee assigned to the review cycle."), "finalize" => Loc.T("Appraisal finalized. Release the result when it is ready for the employee."), "release-result" => Loc.T("Appraisal result released to the employee."), "submit-goals" when Section == "my-scorecard" => Loc.T("Goal set submitted for agreement."), _ => Loc.T("Appraisal changes saved.") };
            if (IsSetup)
            {
                if (Request.Query["TemplatePopup"] == "1" && operation is ("save-template" or "revise-template" or "retire-template"))
                    return RedirectToPage("/Dashboard/Appraisals", new { roleDashboard = Definition.Slug, section = Section,
                        Mode = "templates", EditTemplateId = operation == "revise-template" ? (long?)result : null });
                if (operation == "publish-template")
                    return RedirectToPage("/Dashboard/Appraisals", new { roleDashboard = Definition.Slug, section = Section, Mode = "templates" });
                if (operation == "save-cycle" && Input.Id != 0 && Request.Query["CycleEditPopup"] == "1")
                    Message = Loc.T("Cycle updated");
                if (operation == "save-cycle" && (Input.Id == 0 || Request.Query["CycleEditPopup"] == "1"))
                    return RedirectToPage("/Dashboard/Appraisals", new { roleDashboard = Definition.Slug, section = Section, Search = Input.Code?.Trim(), FocusCycleId = result });
                if (operation.Contains("template")) return Redirect(Link("template", result));
                if (operation == "save-cycle") return Redirect(Link("cycle", result));
                if (operation is "open-cycle" or "close-cycle" or "reopen-cycle") return Redirect(Link("cycle", Input.Id));
                return Redirect(Link(Mode, Id));
            }
            if (Section == "corporate-kpi")
            {
                if (operation is "save-objective" or "publish-objective" or "objective-progress")
                    return Redirect(CorporatePopupLink(result, tab: operation == "objective-progress" ? "progress" : null));

                if (Mode == "objective") return Redirect(Link("objective", result));
            }
            return Redirect(Link(IsObjective ? (Mode == "table" ? "table" : null) : "view", IsObjective ? null : result));
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (Exception e) when (e is AppraisalRuleException or System.ComponentModel.DataAnnotations.ValidationException)
        { ModelState.AddModelError("", e.Message); await Load(false, ct); return Page(); }
    }
    public async Task<IActionResult> OnPostTaskPolicyAsync(long taskCycle, int? completion, int? onTime,
        int? quality, int? contribution, string? policyVersion, CancellationToken ct)
    {
        try
        {
            await Initialize(ct);
            if (!IsSetup || !Can("edit", "cycle.manage") || !await AppraisalTaskService.ReadyAsync(db, ct)) return Forbid();
            if (!ModelState.IsValid || completion is not (>= 0 and <= 100) || onTime is not (>= 0 and <= 100)
                || quality is not (>= 0 and <= 100) || contribution is not (>= 0 and <= 100)
                || completion + onTime + quality != 100)
                throw new AppraisalRuleException(Loc.T("Completion, on-time and quality weights must add up to 100%. Enter a separate task share of 0% to 100% for the final appraisal."));
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
                var actor = await service.AccessAsync(Section, ct);
                AppraisalAuthorization.Operation(actor, "edit", "cycle.manage");
                var cycle = await db.Set<AppraisalCycle>().SingleOrDefaultAsync(c => c.Id == taskCycle
                    && c.CompanyId == actor.CompanyId && c.DeletedAt == null && c.WorkflowVersion == 2, ct);
                if (cycle == null) throw new UnauthorizedAccessException();
                if (cycle.WorkflowState is not ("DRAFT" or "OPEN") || await db.Set<Appraisal>().AnyAsync(a =>
                    a.AppraisalCycleId == taskCycle && (a.HrReviewedAt != null || a.ReleasedAt != null ||
                        db.Set<AppraisalReviewVersion>().Any(v => v.AppraisalId == a.Id && v.Kind == "FINAL")), ct))
                    throw new AppraisalRuleException(Loc.T("Task scoring is locked after the first result is finalized or the cycle closes."));
                var policy = await db.Set<AppraisalTaskPolicy>().SingleOrDefaultAsync(p => p.CycleId == taskCycle, ct);
                if (Convert.ToBase64String(policy?.Version ?? []) != (policyVersion ?? ""))
                    throw new AppraisalRuleException(Loc.T("The scoring policy changed. Reload before saving."));
                if (policy == null) { policy = new() { CycleId = taskCycle }; db.Add(policy); }
                policy.Completion = completion.Value;
                policy.OnTime = onTime.Value;
                policy.Quality = quality.Value;
                policy.Contribution = contribution.Value;
                HttpContext.RequestServices.GetRequiredService<IHrmsAuditWriter>().Record(nameof(AppraisalCycle), AuditAction.Update,
                    taskCycle, "Task calendar scoring policy updated", new { companyId = actor.CompanyId, completion, onTime, quality, contribution });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            });
            Message = Loc.T("Task scoring policy saved.");
            return Redirect(Link("cycle", taskCycle));
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (Exception ex) when (ex is AppraisalRuleException or DbUpdateConcurrencyException)
        {
            Message = ex is AppraisalRuleException ? ex.Message : Loc.T("The scoring policy changed. Reload before saving.");
            return Redirect(Link("cycle", taskCycle));
        }
    }

    public async Task<IActionResult> OnGetExportAsync(CancellationToken ct)
    {
        try
        {
            await Initialize(ct); AppraisalAuthorization.Operation(Actor, "export");
            if (!IsReview || !Ready) return BadRequest();
            var csv = new StringBuilder("Employee number,Employee,Cycle,Status,Released score\r\n");
            static string Cell(string? value) => "\"" + ((value ?? "").StartsWith('=') || (value ?? "").StartsWith('+') || (value ?? "").StartsWith('-') || (value ?? "").StartsWith('@') || (value ?? "").StartsWith('\t') ? "'" : "") + (value ?? "").Replace("\"", "\"\"") + "\"";
            var pages = 1; var count = 0;
            for (var p = 1; p <= pages; p++)
            {
                var result = await service.ReviewRegisterAsync(Section, Search, CycleFilter, State, p,
                    Section == "staff-scorecard" ? StaffOptions(25) : Section == "self-assessment" ? SelfAssessmentOptions(25) :
                    Section is "my-scorecard" or "my-appraisal" ? MyScorecardOptions() : IsTeam ? AssignedOptions(25) : null, false, ct); if (result.Total > 10000) throw new AppraisalRuleException(Loc.T("Narrow your filters to export at most 10,000 reviews.")); pages = Math.Max(1, (result.Total + 24) / 25);
                foreach (var row in result.Rows) { csv.AppendJoin(',', Cell(row.EmployeeNo), Cell(row.Employee), Cell(row.Cycle), Cell(Label(row.State)), row.ReleasedScore?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "").Append("\r\n"); count++; }
            }
            var writer = HttpContext.RequestServices.GetRequiredService<IHrmsAuditWriter>(); writer.Record("Appraisal", AuditAction.Update, 0, "Appraisal: Export", new { rowCount = count, companyId = Actor.CompanyId }); await db.SaveChangesAsync(ct);
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv", "appraisal-register.csv");
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (AppraisalRuleException e) { return BadRequest(e.Message); }
    }
    public static JsonElement? Payload(AppraisalReviewVersion? version)
    { if (version == null) return null; using var doc = JsonDocument.Parse(version.PayloadJson); return doc.RootElement.GetProperty("payload").Clone(); }
}
