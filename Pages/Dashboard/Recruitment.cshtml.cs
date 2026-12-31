using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
[RequestSizeLimit(12 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 12 * 1024 * 1024)]
public sealed partial class RecruitmentModel(HrmsDbContext db, RecruitmentService service, INavigationPermissionService navigation,
    UserGroupGrantService userGroups, ICompanyTimeService companyTime,IDataProtectionProvider protection,
    RecruitmentSettings? settings = null, IRecruitmentFileStorage? files = null, RecruitmentArchiveService? archive = null,
    IRecruitmentFormConfigService? formConfigService = null) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    public ModuleAccess? ToolsAccess { get; private set; }
    public string? EmailConfigurationIssue => settings?.EmailConfigurationIssue(User?.GetCompanyId());
    public bool EmailConfigured => EmailConfigurationIssue == null;
    public static readonly Dictionary<string,string> Sections = new() { ["job-vacancies"]="Job vacancies", ["candidates-applicants"]="Candidates / Applicants", ["employee-fill-up-forms"]="Employee Fill-Up Forms", ["interviews"]="Interviews", ["job-offers"]="Job offers", ["form-fields"]="Form Fields Setup" };
    public Dictionary<string,string> AllowedSections { get; } = [];
    public string Title => Loc.T(Sections.GetValueOrDefault(Section,"Recruitment"));
    [BindProperty(SupportsGet=true)] public string Section { get; set; } = "job-vacancies";
    [BindProperty(SupportsGet=true)] public string? Mode { get; set; }
    public bool IsRecordOpen => Mode != null || Input.Id.HasValue;
    [BindProperty(SupportsGet=true)] public string? Search { get; set; }
    [BindProperty(SupportsGet=true)] public int PageNumber { get; set; } = 1;
    [BindProperty(SupportsGet=true)] public long? VacancyFilter { get; set; }
    [BindProperty(SupportsGet=true)] public long? BranchFilter { get; set; }
    [BindProperty(SupportsGet=true)] public long? DepartmentFilter { get; set; }
    [BindProperty(SupportsGet=true)] public long? SourceFilter { get; set; }
    [BindProperty(SupportsGet=true)] public string? StatusFilter { get; set; }
    private string? _vacancyTab;
    [BindProperty(SupportsGet=true), ValidateNever]
    public string? VacancyTab
    {
        get => string.IsNullOrWhiteSpace(_vacancyTab) ? "active" : _vacancyTab;
        set => _vacancyTab = value;
    }
    public int OpenVacancyCount { get; private set; }
    public int ClosedVacancyCount { get; private set; }
    public int AllVacancyCount { get; private set; }
    [BindProperty(SupportsGet = true), ValidateNever]
    public bool CanEditSalary { get; private set; }
    public bool CanViewSalary { get; private set; }
    public decimal? SelectedGradeMinSalary { get; private set; }
    public decimal? SelectedGradeMaxSalary { get; private set; }
    public bool VacancyDetailsLocked { get; private set; }
    [BindProperty(SupportsGet=true)] public DateOnly? AppliedFrom { get; set; }
    [BindProperty(SupportsGet=true)] public DateOnly? AppliedTo { get; set; }
    [BindProperty] public RecruitmentInput Input { get; set; } = new();
    [BindProperty,ValidateNever] public ScreeningActionInput ScreeningInput { get; set; }=new();
    [BindProperty,ValidateNever] public FillUpActionInput FillUpAction { get; set; }=new();
    [BindProperty, ValidateNever] public ApplicationDecisionInput DecisionInput { get; set; } = new();
    [BindProperty, ValidateNever] public OfferApprovalDecisionInput OfferDecisionInput { get; set; } = new();
    [BindProperty, ValidateNever] public OfferApprovalReassignInput OfferReassignInput { get; set; } = new();
    [BindProperty, ValidateNever] public OfferWorkflowConfigInput OfferWorkflowInput { get; set; } = new();
    public OfferContextSummary? OfferContext { get; private set; }
    public bool IsOfferConverted { get; private set; }
    public OfferApprovalStateView? OfferApprovalState { get; private set; }
    public string? OfferPreviewHtml { get; private set; }
    [BindProperty, ValidateNever] public IFormFile? OfferPdfFile { get; set; }
    [BindProperty, ValidateNever] public IFormFile? ProfilePhoto { get; set; }
    [BindProperty, ValidateNever] public int PhotoRotation { get; set; }
    [BindProperty, ValidateNever] public double PhotoZoom { get; set; } = 1;
    [BindProperty, ValidateNever] public double PhotoPanX { get; set; }
    [BindProperty, ValidateNever] public double PhotoPanY { get; set; }
    public List<OfferCandidateOption> OfferCandidates { get; private set; } = [];
    public List<ApprovalWorkflowDefinition> OfferWorkflows { get; private set; } = [];
    public bool HasActiveOfferWorkflow => OfferWorkflows.Any(w => w.IsActive);
    public List<ApprovalWorkflowStep> ActiveOfferWorkflowSteps { get; private set; } = [];
    public List<Choice> EligibleOfferApproverUsers { get; private set; } = [];
    public sealed record OfferCandidateOption(
        long ApplicationId,
        string ApplicationNo,
        string CandidateName,
        long PositionId,
        string PositionTitle,
        string DepartmentName,
        string CompanyName,
        long? EmploymentTypeId,
        string EmploymentTypeName,
        string BranchName,
        string HiringManagerName,
        decimal? ExpectedSalary,
        decimal? GradeMinSalary,
        decimal? GradeMaxSalary);
    public bool RequireFillUpBeforeInterview => settings?.RequireFillUpBeforeInterview ?? true;
    public FormConfigSchema? ActiveFormConfig { get; private set; }
    public Dictionary<string, FormConfigSchema> AllFormConfigs { get; private set; } = [];
    private string? _formTab;
    [BindProperty(SupportsGet = true), ValidateNever]
    public string? FormTab
    {
        get => string.IsNullOrWhiteSpace(_formTab) ? "apply" : _formTab;
        set => _formTab = value;
    }
    [BindProperty, ValidateNever] public List<FormFieldDefinition> FormFieldsInput { get; set; } = [];
    [TempData] public string? Message { get; set; }
    [TempData] public string? StageError { get; set; }
    [TempData] public string? BookingUrl { get; set; }
    public int Count { get; private set; }
    public List<Row> Rows { get; private set; } = [];
    public List<Choice> Positions { get; private set; } = [];
    public List<Choice> Vacancies { get; private set; } = [];
    public List<Choice> Applications { get; private set; } = [];
    public List<CandidateApplicationItem> CandidateApplications { get; private set; } = [];
    public List<string> CandidatePositions { get; private set; } = [];
    public List<Choice> Branches { get; private set; } = [];
    public List<Choice> Employees { get; private set; } = [];
    public List<Choice> InterviewerPositions { get; private set; } = [];
    public List<InterviewerEmployeeItem> InterviewerEmployees { get; private set; } = [];
    public List<Choice> Departments { get; private set; }=[];
    public List<VacancyRequisitionChoice> Requisitions { get; private set; } = [];
    public List<InterviewScorecardTemplate> ScorecardTemplates { get; private set; } = [];
    public List<JobPosting> VacancyPostings { get; private set; } = [];
    public DateOnly CompanyToday { get; private set; }
    public string CompanyName { get; private set; } = Loc.T("Current company");
    public int ApprovedHeadcount { get; private set; }
    public int AllocatedHeadcount { get; private set; }
    public int RemainingHeadcount { get; private set; }
    public int ActivePostingCount { get; private set; }
    public string SelectedDepartmentName { get; private set; } = "—";
    public bool PreHireAllowed { get; private set; }
    public List<ApplicantDocument> Documents { get; private set; } = [];
    public long? CurrentCvDocumentId { get; private set; }
    public List<RecruitmentStatusHistory> History { get; private set; } = [];
    public List<InterviewFeedback> DecisionFeedback { get; private set; } = [];
    public List<ApplicationScreeningAssessment> ScreeningAssessments { get; private set; }=[];
    public ApplicantFillUpForm? FillUpForm { get; private set; }
    public List<ApplicantFillUpSubmission> FillUpSubmissions { get; private set; }=[];
    public List<ApplicantEmergencyContact> EmergencyContacts { get; private set; }=[];
    public long? ExistingFillUpFormId { get; private set; }
    public DateTimeOffset? FillUpInvitationExpiry { get; private set; }
    public string? FillUpRecruiter { get; private set; }
    public string FillUpEmailStatus { get; private set; } = "NOT QUEUED";
    public string? FillUpEmailError { get; private set; }
    public DateTimeOffset? FillUpEmailSentAt { get; private set; }
    public Dictionary<string,int> CandidateCounts { get; private set; }=[];
    public string? PublicApplicationUrl { get; private set; }
    public string? PublicApplicationPreviewUrl { get; private set; }
    public string? FillUpPreviewUrl { get; private set; }
    public bool ShowDecisionPanel { get; private set; }
    public bool CanRecordDecision { get; private set; }
    public string? DecisionReadiness { get; private set; }
    public IReadOnlyList<GrantableUserGroup> UserGroups { get; private set; } = [];
    public CandidatePreHireSummary? PreHireSummary { get; private set; }
    public CandidateReviewLoadResult? ConvertCandidateReview { get; private set; }
    public string? ConvertApplicationNo { get; private set; }
    public string? CurrentCompanyLeaderLabel { get; private set; }
    public bool CanBeCompanyLeader { get; private set; }
    public List<ReferenceValue> References { get; private set; } = [];
    public IEnumerable<ReferenceValue> Ref(string type) => References.Where(r=>r.ReferenceType.TypeCode==type);
    public string? RefName(long? id) => id.HasValue && id.Value > 0 ? References.FirstOrDefault(r => r.Id == id.Value)?.ValueName : null;
    private string? UnprotectPersonal(byte[]? ciphertext)
    {
        if (ciphertext == null) return null;
        try { return System.Text.Encoding.UTF8.GetString(protection.CreateProtector("HRMS.PersonalData.v1").Unprotect(ciphertext)); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }
    public string StatusDisplay(string status) => Loc.T(References.FirstOrDefault(r=>r.ReferenceType?.TypeCode=="APPLICATION_STATUS"&&r.ValueCode==status)?.ValueName??(status=="NEW"?"Unprocessed":status.Replace('_',' ')));
    public string[] Statuses => Section switch { "job-vacancies" when !Input.Id.HasValue=>["DRAFT","OPEN"], "job-vacancies"=>Input.Status switch { "DRAFT"=>["DRAFT","OPEN","CANCELLED"],"OPEN"=>["OPEN","CLOSED","CANCELLED"],"CLOSED"=>["CLOSED"],"CANCELLED"=>["CANCELLED"],_=>["DRAFT"] },"candidates-applicants"=>["INVITED","NEW","SCREENING","SHORTLISTED","ON_HOLD","READY_FOR_INTERVIEW","INTERVIEW","OFFER","HIRED","REJECTED","WITHDRAWN"],"employee-fill-up-forms"=>["FILLUP_INVITED","FILLUP_IN_PROGRESS","FILLUP_SUBMITTED","FILLUP_CORRECTION_REQUIRED","READY_FOR_INTERVIEW"],"interviews"=>["PENDING_SLOT_SELECTION","SCHEDULED","COMPLETED","CANCELLED","NO_SHOW"],"job-offers"=>["DRAFT","PENDING_APPROVAL","RETURNED_FOR_REVISION","APPROVED","SENT","ACCEPTED","DECLINED","REJECTED","EXPIRED"],_=>[] };
    public bool CanSave => Mode=="convert" ? CanConvert : (Section is "candidates-applicants" or "job-offers")&&!Access.CanViewSensitive ? false : Mode=="add" ? Access.CanCreate : Access.CanEdit;
    public bool CanConvert { get; private set; }
    public bool CanUseRecruitmentTools => ToolsAccess is not null;
    public bool IsAdministrator => Access?.DataScope is "COMPANY" or "ORGANIZATION" || (!navigation.IsDatabaseDriven && (User.IsInRole("SYSTEM_DEVELOPER") || User.IsInRole("SUPER_ADMIN")));
    public bool Editable => SelectedArchivedAt == null && CanSave && Mode is "add" or "edit" or "convert";
    private long _company;
    public sealed class CandidatePreHireSummary
    {
        public bool IsSubmitted { get; set; }
        public DateTimeOffset? SubmittedAt { get; set; }
        public string FullName { get; set; } = "";
        public string? PreferredName { get; set; }
        public string? PersonalEmail { get; set; }
        public string? MobileNo { get; set; }
        public string? IdentityNumber { get; set; }
        public string? PassportNumber { get; set; }
        public DateOnly? DateOfBirth { get; set; }
        public string? Gender { get; set; }
        public string? Race { get; set; }
        public string? Religion { get; set; }
        public string? Nationality { get; set; }
        public string? MaritalStatus { get; set; }
        public string? Address { get; set; }
        public string? PermanentAddress { get; set; }
        public string? BankName { get; set; }
        public string? AccountHolderName { get; set; }
        public string? BankAccountNo { get; set; }
        public string? BankAccountNoMasked { get; set; }
        public string? EpfNo { get; set; }
        public string? SocsoNo { get; set; }
        public string? IncomeTaxNo { get; set; }
        public string? TaxResidency { get; set; }
        public List<PreHireEmergencyContact> EmergencyContacts { get; set; } = [];
        public List<PreHireDependant> Dependants { get; set; } = [];
    }

    public sealed record PreHireEmergencyContact(string Name, string? Relationship, string Phone, string? Email, bool IsPrimary);
    public sealed record PreHireDependant(string FullName, string? Relationship, DateOnly? DateOfBirth, string? IcOrPassport);
    public sealed record SupervisorOption(long Id, string Label, int GradeLevel, string GradeName);
    public sealed record SupervisorPositionGroup(long PositionId, string PositionTitle, string GradeName, int GradeLevel, List<SupervisorOption> Supervisors);
    public List<SupervisorPositionGroup> SupervisorGroups { get; private set; } = [];

    public sealed record Choice(long Id,string Label,decimal? MinSalary=null,decimal? MaxSalary=null);
    public sealed record InterviewerEmployeeItem(long Id, string Label, long PositionId, string PositionTitle);
    public sealed record CandidateApplicationItem(long Id, string Label, string PositionTitle, string StatusCode = "", string StatusLabel = "", string GroupLabel = "");
    public sealed record VacancyRequisitionChoice(long Id,string Label,long PositionId,string PositionLabel,string DepartmentName,
        int Approved,int Allocated,int Remaining,DateOnly? TargetStartDate,long? HiringManagerId,decimal? MinSalary=null,decimal? MaxSalary=null);
    public sealed record DocumentDisplay(long Id, string FileName, string Kind, string ContentType, string ScanStatus, DateTimeOffset UploadedAt, bool IsClean, bool Exists);
    public static DocumentDisplay GetDocumentDisplay(ApplicantDocument d, IRecruitmentFileStorage? storage = null)
    {
        var fileName = $"Document-{d.Id}";
        var kind = "Document";
        var contentType = "application/octet-stream";
        var scan = "quarantined";
        if (!string.IsNullOrWhiteSpace(d.Metadata))
        {
            try
            {
                using var json = JsonDocument.Parse(d.Metadata);
                if (json.RootElement.TryGetProperty("fileName", out var fn)) fileName = fn.GetString() ?? fileName;
                if (json.RootElement.TryGetProperty("kind", out var kd)) kind = kd.GetString() ?? kind;
                if (json.RootElement.TryGetProperty("contentType", out var ct)) contentType = ct.GetString() ?? contentType;
                if (json.RootElement.TryGetProperty("scan", out var sc)) scan = sc.GetString() ?? scan;
            }
            catch { }
        }
        var exists = storage?.Exists(d.FileObjectKey) ?? true;
        return new DocumentDisplay(d.Id, fileName, kind, contentType, scan, d.UploadedAt, scan.Equals("clean", StringComparison.OrdinalIgnoreCase), exists);
    }
    public DocumentDisplay GetDocument(ApplicantDocument d) => GetDocumentDisplay(d, files);
    public sealed class Row
    {
        public long Id {get;set;}
        public DateTimeOffset? ArchivedAt {get;set;}
        public byte[] Version {get;set;}=[];
        public bool Finished {get;set;}
        public bool CanArchive {get;set;}
        public string? ArchiveBlockedReason {get;set;}
        public string Code {get;set;}="";
        public string Name {get;set;}="";
        public string Detail {get;set;}="";
        public long? StatusId {get;set;}
        public bool Locked {get;set;}
        public long? EmployeeId {get;set;}
        public string? DecisionNotice {get;set;}
        public long? VacancyId {get;set;}
        public long? BranchId {get;set;}
        public long? DepartmentId {get;set;}
        public long? SourceId {get;set;}
        public DateTimeOffset? ApplicationDate {get;set;}
        public string? ApplicationDateDisplay {get;set;}
        public string? VacancyTitle {get;set;}
        public string? SiteName {get;set;}
        public string? SourceName {get;set;}
        public string? Email {get;set;}
        public string? Mobile {get;set;}
        public string? WorkflowStatus {get;set;}
        public int ProgressPercent {get;set;}
        public DateTimeOffset? InvitationExpiry {get;set;}
        public DateTimeOffset? SubmittedAt {get;set;}
        public DateTimeOffset? ReviewedAt {get;set;}
        public string? Recruiter {get;set;}
        public int Openings {get;set;}
        public string? RequisitionNo {get;set;}
        public int RoundNo {get;set;}
        public string? PositionTitle {get;set;}
        public string? InterviewerName {get;set;}
        public string? InterviewerDepartment {get;set;}
        public DateTimeOffset? ScheduledStart {get;set;}
        public DateTimeOffset? ScheduledEnd {get;set;}
        public string? ScheduledTimeDisplay {get;set;}
        public string? StatusCode {get;set;}
        public string? StatusName {get;set;}
        public string? InterviewMode {get;set;}
        public string? Location {get;set;}
        public string? MeetingUrl {get;set;}
        public string? EvaluationStatus {get;set;}
        public string? BookingToken {get;set;}
        public string? BookingUrl {get;set;}
        public DateOnly? StartDate {get;set;}
        public string? DepartmentName {get;set;}
        public string? EmployeeNo {get;set;}
    }

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        if(!Sections.ContainsKey(Section) || User.GetCompanyId() is not {} company) return false;
        _company=company;
        CompanyName=await db.Companies.Where(c=>c.Id==company&&c.DeletedAt==null).Select(c=>c.CompanyName).SingleAsync(ct);
        Definition=(await navigation.GetDefinitionAsync(User,ct))!;
        Access=(await navigation.GetRecruitmentAccessAsync(User,RecruitmentStageAccess.ForSection(Section),ct))!;
        if(Definition==null||Access==null) return false;
        ToolsAccess=await navigation.GetModuleAccessAsync(User,RecruitmentModuleSlugs.Tools,ct);
        // These are company HR workflows; a SELF or TEAM grant cannot broaden to all applicants.
        var scope=await db.Modules.Where(m=>m.Id==Access.ModuleId).Select(m=>m.DataScope).SingleAsync(ct);
        if(scope is "SELF" or "TEAM" or "ASSIGNED")return false;
        foreach(var pair in Sections)
            if(await navigation.GetRecruitmentAccessAsync(User,RecruitmentStageAccess.ForSection(pair.Key),ct)!=null)
                AllowedSections.Add(pair.Key,Loc.T(pair.Value));
        CanConvert=Section=="job-offers"&&await RecruitmentConversionReadiness.CanConvertAsync(navigation,User,ct);
        return true;
    }

    public async Task<IActionResult> OnPostDecisionAsync(string roleDashboard,string returnSection,long decisionRecordId,CancellationToken ct)
    {
        Section=returnSection is "candidates-applicants" or "interviews"?returnSection:"candidates-applicants";
        Mode="view";
        if(!await AuthorizeAsync(ct)||!Access.CanApprove||!Access.CanViewSensitive)return Forbid();
        try
        {
            await service.DecisionAsync(DecisionInput.ToWorkflowInput(),ct);
            Message=Loc.T("Hiring decision recorded.");
            if(DecisionInput.Action is "OFFER" or "NEXT_ROUND")
                return RedirectToPage(new{roleDashboard=Definition.Slug,section=DecisionInput.Action=="OFFER"?"job-offers":"interviews",mode="add",applicationId=DecisionInput.ApplicationId});
            return RedirectToPage(new{roleDashboard=Definition.Slug,section="candidates-applicants",mode="view",id=DecisionInput.ApplicationId});
        }
        catch(Exception ex) when(ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("",ex is EmployeeRuleException?ex.Message:Loc.T("This application changed. Refresh before recording the decision."));
            await LoadAsync(ct);
            if(!await LoadInputAsync(decisionRecordId,ct))return NotFound();
            return Page();
        }
    }

    public async Task<IActionResult> OnPostScreeningAsync(string roleDashboard,CancellationToken ct)
    {
        Section="candidates-applicants";Mode="view";
        if(!await AuthorizeAsync(ct)||!Access.CanEdit||!Access.CanViewSensitive)return Forbid();
        try
        {
            await service.ScreenApplicationAsync(ScreeningInput,ct);
            Message=ScreeningInput.Action=="ASSESS"?Loc.T("Screening assessment recorded."):Loc.T("Application stage updated.");
            return RedirectToPage(new{roleDashboard=Definition.Slug,section=Section,mode="view",id=ScreeningInput.ApplicationId});
        }
        catch(Exception ex) when(ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();ModelState.AddModelError("",ex is EmployeeRuleException?ex.Message:Loc.T("This application changed. Refresh and try again."));
            await LoadAsync(ct);if(!await LoadInputAsync(ScreeningInput.ApplicationId,ct))return NotFound();return Page();
        }
    }

    public async Task<IActionResult> OnPostInviteFillUpAsync(string roleDashboard,long applicationId,string applicationVersion,CancellationToken ct)
    {
        Section="candidates-applicants";Mode="view";
        if(!await AuthorizeAsync(ct)||!Access.CanEdit||!Access.CanViewSensitive)return Forbid();
        try
        {
            var id=await service.InviteFillUpAsync(applicationId,applicationVersion,ct);
            Message=Loc.T("Employee fill-up invitation queued.");
            return RedirectToPage(new{roleDashboard=Definition.Slug,section="employee-fill-up-forms",mode="view",id});
        }
        catch(Exception ex) when(ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();ModelState.AddModelError("",ex is EmployeeRuleException?ex.Message:Loc.T("This application changed. Refresh and try again."));
            await LoadAsync(ct);if(!await LoadInputAsync(applicationId,ct))return NotFound();return Page();
        }
    }

    public async Task<IActionResult> OnPostFillUpAsync(string roleDashboard,CancellationToken ct)
    {
        Section="employee-fill-up-forms";Mode="view";
        if(!await AuthorizeAsync(ct)||!Access.CanEdit||!Access.CanViewSensitive)return Forbid();
        try
        {
            await service.UpdateFillUpAsync(FillUpAction,ct);
            Message=FillUpAction.Action switch
            {
                "READY" => Loc.T("The form is ready and interview scheduling is now available."),
                "RESEND" => Loc.T("A new invitation was queued for immediate email delivery."),
                _ => Loc.T("Employee fill-up workflow updated.")
            };
            return RedirectToPage(new{roleDashboard=Definition.Slug,section=Section,mode="view",id=FillUpAction.FormId});
        }
        catch(Exception ex) when(ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();ModelState.AddModelError("",ex is EmployeeRuleException?ex.Message:Loc.T("This form changed. Refresh and try again."));
            await LoadAsync(ct);if(!await LoadInputAsync(FillUpAction.FormId,ct))return NotFound();return Page();
        }
    }

    public async Task<IActionResult> OnGetAsync(string roleDashboard,long? id,long? requisitionId,long? applicationId,CancellationToken ct)
    {
        if(Section=="interviews"&&(id.HasValue||Mode=="edit"))return RedirectToPage("/Dashboard/Interviews",new{roleDashboard,Id=id,Mode,ApplicationId=applicationId,Search,Status=StatusFilter,VacancyId=VacancyFilter,PageNumber,IncludeArchived=RecordView is "all" or "archived"});
        if(!await AuthorizeAsync(ct))return Forbid();
        if(!RecruitmentLegacyView.Enabled(HttpContext) && Mode == null && !id.HasValue && RecruitmentModuleSlugs.TryResolveRedirect(null, Section, out var newPage, out var rValues))
        {
            var dict = new RouteValueDictionary(rValues) { ["roleDashboard"] = Definition.Slug };
            return RedirectToPage(newPage, dict);
        }
        if (Section == "job-vacancies" && Mode == "add")
            return RedirectToPage("/Dashboard/RecruitmentWorkflow", new { roleDashboard = Definition.Slug, section = "requisitions", id = requisitionId, mode = requisitionId.HasValue ? null : "add" });
        if(id.HasValue&&Section is "candidates-applicants" or "employee-fill-up-forms")
        {
            var candidateId=Section=="candidates-applicants"?id.Value:await db.Set<ApplicantFillUpForm>().Where(f=>f.Id==id&&f.DeletedAt==null).Select(f=>f.ApplicationId).SingleOrDefaultAsync(ct);
            if(await service.BlindInterviewAsync(candidateId,ct) is {} assignedInterview)return RedirectToPage("/Dashboard/Interviews",new{roleDashboard,Id=assignedInterview,Mine=true});
        }
        if(Definition.Slug!=roleDashboard)return RedirectToPage(new{roleDashboard=Definition.Slug,Section,Mode,id});
        if(Mode is not (null or "add" or "edit" or "view" or "convert"))return BadRequest();
        if(Section=="employee-fill-up-forms"&&Mode is "add" or "edit" or "convert")return BadRequest();
        if(Section=="candidates-applicants"&&Mode=="edit")return BadRequest();
        if(Mode=="convert"&&!CanConvert)return Forbid();
        if(Mode=="add"&&!Access.CanCreate)return Forbid();
        if(Mode=="add"&&(Section is "candidates-applicants" or "job-offers")&&!Access.CanViewSensitive)return Forbid();
        ModelState.Remove("VacancyTab");
        ModelState.Remove("FormTab");
        ModelState.Remove("FormFieldsInput");
        await LoadAsync(ct);
        if(id.HasValue){if(!await LoadInputAsync(id.Value,ct))return NotFound();}
        else if(Mode is "edit" or "view" or "convert")return BadRequest();
        else
        {
            Input.Status=Section=="candidates-applicants"?"NEW":Section=="interviews"?"PENDING_SLOT_SELECTION":Statuses.FirstOrDefault()??"";
            var today=await companyTime.GetTodayAsync(ct);
            Input.OpeningDate=today;Input.OfferDate=today;
            var localNow=TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,await companyTime.GetTimeZoneAsync(ct));
            Input.ScheduledStart=localNow;Input.ScheduledEnd=localNow.AddHours(1);
            Input.PrivacyNoticeVersion="RECRUITMENT_V1";
            if(Section=="interviews")
            {
                Input.InterviewMode="VIRTUAL";
                Input.RoundNo=1;
            }
            if(Section=="job-offers"&&Mode=="add")
            {
                Input.Status="DRAFT";
                Input.SalaryFrequency="MONTHLY";
                Input.ProbationMonths=3;
                Input.OfferTemplateCode="UPLOADED_PDF";
                Input.ExpiryDate ??= today.AddDays(7);
                Input.EmploymentTypeId = Input.EmploymentTypeId != 0 ? Input.EmploymentTypeId : (Ref("EMPLOYMENT_TYPE").FirstOrDefault()?.Id ?? 0);
            }
            if(applicationId.HasValue&&Mode=="add"&&Section is "interviews" or "job-offers")
            {
                var application=await Apps.SingleOrDefaultAsync(a=>a.Id==applicationId,ct);
                if(application==null)return NotFound();
                Input.ApplicationId=application.Id;Input.PositionId=application.AppliedPositionId;
                Input.RoundNo=await service.GetNextValidRoundAsync(application.Id,ct);
                if(Section=="job-offers")
                {
                    if (Input.ProposedStartDate == null && application.AvailabilityDate.HasValue && application.AvailabilityDate.Value >= today)
                    {
                        Input.ProposedStartDate = application.AvailabilityDate.Value;
                    }
                    OfferContext=await service.GetOfferContextSummaryAsync(application.Id,application.AppliedPositionId,ct);
                    if(OfferContext!=null)
                    {
                        if(OfferContext.EmploymentTypeId.HasValue&&Input.EmploymentTypeId==0)Input.EmploymentTypeId=OfferContext.EmploymentTypeId.Value;
                        if(Input.BasicSalary<=0)Input.BasicSalary=OfferContext.ExpectedSalary??OfferContext.GradeMinSalary??4000m;
                        SelectedDepartmentName=OfferContext.DepartmentName;
                    }
                }
            }
            if(Section=="job-offers"&&Mode=="add")
            {
                Input.ProposedStartDate ??= today.AddDays(14);
            }
            if(requisitionId.HasValue&&Section=="job-vacancies"&&Mode=="add")
            {
                var request=await db.Set<JobRequisition>().AsNoTracking().SingleOrDefaultAsync(r=>r.Id==requisitionId&&r.CompanyId==_company&&r.DeletedAt==null&&r.ArchivedAt==null&&db.ReferenceValues.Any(s=>s.Id==r.StatusId&&s.ValueCode=="APPROVED"),ct);
                if(request==null)return NotFound();
                var allocated=await db.Set<JobVacancy>().Where(v=>v.RequisitionId==request.Id&&v.DeletedAt==null
                    &&!db.ReferenceValues.Any(s=>s.Id==v.StatusId&&s.ValueCode=="CANCELLED")).SumAsync(v=>(int?)v.Openings,ct)??0;
                Input.RequisitionId=request.Id;Input.PositionId=request.PositionId??0;Input.Title=await db.Positions.Where(p=>p.Id==request.PositionId&&p.CompanyId==_company).Select(p=>p.PositionTitle).SingleAsync(ct);
                Input.HiringManagerId=request.RequestedByEmployeeId;Input.TargetStartDate=request.TargetStartDate;Input.Openings=Math.Max(0,request.Headcount-allocated);
                await LoadVacancySummaryAsync(request.Id,null,ct);
            }
        }
        return Page();
    }

    public async Task<IActionResult> OnPostResendAsync(string roleDashboard,CancellationToken ct)
    {
        if(!await AuthorizeAsync(ct)||Section!="job-offers"||!Access.CanEdit||!Access.CanViewSensitive||!Input.Id.HasValue)return Forbid();
        try{
            var isConv = await (from o in db.Set<JobOffer>().AsNoTracking()
                                join a in Apps on o.ApplicationId equals a.Id
                                where o.Id == Input.Id.Value
                                select a.ConvertedEmployeeId != null).FirstOrDefaultAsync(ct);
            if (isConv) throw new EmployeeRuleException(Loc.T("This candidate has already been converted to an employee."));
            await service.ResendOfferLinkAsync(Input.Id.Value,Input.RowVersion,ct);
            Message=Loc.T("A fresh candidate link has been queued. Previous unused links are revoked.");
        }
        catch(EmployeeRuleException e){Message=e.Message;}
        catch(DbUpdateException){Message=Loc.T("This offer changed. Refresh and try again.");}
        return RedirectToPage(new{roleDashboard=Definition.Slug,Section,mode="view",id=Input.Id});
    }

    public async Task<IActionResult> OnPostOfferApprovalAsync(string roleDashboard, CancellationToken ct)
    {
        Section = "job-offers";
        Mode = "view";
        if (!await AuthorizeAsync(ct) || !Access.CanApprove || !Access.CanViewSensitive) return Forbid();
        try
        {
            await service.DecideOfferApprovalAsync(OfferDecisionInput, ct);
            Message = OfferDecisionInput.Decision.ToUpperInvariant() switch
            {
                "APPROVE" => Loc.T("Approval decision recorded."),
                "RETURN_FOR_REVISION" => Loc.T("Job offer returned to HR for revision."),
                "REJECT" => Loc.T("Job offer approval rejected."),
                _ => Loc.T("Approval decision recorded.")
            };
            return RedirectToPage(new { roleDashboard = Definition.Slug, Section = "job-offers", mode = "view", id = OfferDecisionInput.OfferId, RecordView });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("This offer changed. Refresh and try again."));
            await LoadAsync(ct);
            if (!await LoadInputAsync(OfferDecisionInput.OfferId, ct)) return NotFound();
            return Page();
        }
    }

    public async Task<IActionResult> OnPostReassignOfferTaskAsync(string roleDashboard, CancellationToken ct)
    {
        Section = "job-offers";
        Mode = "view";
        if (!await AuthorizeAsync(ct) || !Access.CanApprove || !Access.CanViewSensitive) return Forbid();
        try
        {
            if (string.IsNullOrWhiteSpace(OfferReassignInput.Reason) || OfferReassignInput.Reason.Trim().Length < 5)
                throw new EmployeeRuleException(Loc.T("Enter a reassignment explanation (at least 5 characters)."));
            await service.ReassignOfferApprovalTaskAsync(OfferReassignInput, ct);
            Message = Loc.T("Approval step reassigned and the new approver has been notified.");
            return RedirectToPage(new { roleDashboard = Definition.Slug, Section = "job-offers", mode = "view", id = OfferReassignInput.OfferId, RecordView });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("This approval task changed. Refresh and try again."));
            await LoadAsync(ct);
            if (!await LoadInputAsync(OfferReassignInput.OfferId, ct)) return NotFound();
            return Page();
        }
    }

    public async Task<IActionResult> OnPostSendOfferAsync(string roleDashboard, long offerId, string rowVersion, bool confirmSendOffer, CancellationToken ct)
    {
        Section = "job-offers";
        Mode = "view";
        if (!await AuthorizeAsync(ct) || !Access.CanEdit || !Access.CanViewSensitive) return Forbid();
        try
        {
            if (!confirmSendOffer)
                throw new EmployeeRuleException(Loc.T("Confirm that you have reviewed the final approved offer letter before sending it to the candidate."));
            var doc = await service.SendApprovedOfferAsync(offerId, rowVersion, ct);
            Message = Loc.T("Offer letter (Version {0}) has been generated and sent to {1}.", doc.VersionNo, doc.SentToEmail);
            return RedirectToPage(new { roleDashboard = Definition.Slug, Section = "job-offers", mode = "view", id = offerId, RecordView });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("This offer changed. Refresh and try again."));
            await LoadAsync(ct);
            if (!await LoadInputAsync(offerId, ct)) return NotFound();
            return Page();
        }
    }

    public async Task<IActionResult> OnPostRetrySendOfferAsync(string roleDashboard, long offerId, string rowVersion, CancellationToken ct)
    {
        Section = "job-offers";
        Mode = "view";
        if (!await AuthorizeAsync(ct) || !Access.CanEdit || !Access.CanViewSensitive) return Forbid();
        try
        {
            var doc = await service.RetrySendOfferAsync(offerId, rowVersion, ct);
            Message = Loc.T("Offer email delivery succeeded on retry (Version {0}). Offer status is now Sent.", doc.VersionNo);
            return RedirectToPage(new { roleDashboard = Definition.Slug, Section = "job-offers", mode = "view", id = offerId, RecordView });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("Retry failed. Refresh and try again."));
            await LoadAsync(ct);
            if (!await LoadInputAsync(offerId, ct)) return NotFound();
            return Page();
        }
    }

    public async Task<IActionResult> OnPostSaveOfferWorkflowAsync(string roleDashboard, CancellationToken ct)
    {
        Section = "job-offers";
        if (!await AuthorizeAsync(ct) || !Access.CanApprove) return Forbid();
        try
        {
            if (OfferWorkflowInput.Steps != null)
            {
                foreach (var s in OfferWorkflowInput.Steps)
                {
                    s.MinSalaryThreshold = null;
                }
                OfferWorkflowInput.Steps = OfferWorkflowInput.Steps
                    .Where(s => !string.IsNullOrWhiteSpace(s.StepName) || s.ApproverUserId.HasValue || !string.IsNullOrWhiteSpace(s.ApproverRoleCode))
                    .ToList();
            }
            await service.SaveOfferApprovalWorkflowAsync(OfferWorkflowInput, ct);
            Message = Loc.T("Company Job Offer approval workflow configuration saved.");
            return RedirectToPage(new { roleDashboard = Definition.Slug, Section = "job-offers", RecordView });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("Workflow configuration could not be saved."));
            await LoadAsync(ct);
            return Page();
        }
    }

    public async Task<IActionResult> OnGetOfferFileAsync(
        string roleDashboard,
        long offerId,
        string kind = "offer",
        long? versionId = null,
        bool inline = false,
        CancellationToken ct = default)
    {
        Section = "job-offers";
        if (!await AuthorizeAsync(ct) || !Access.CanViewSensitive) return Forbid();
        if (files == null) return NotFound();

        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
        try
        {
            var (bytes, fileName, contentType) = await service.ReadOfferPdfForHrAsync(offerId, kind, versionId, files, ct);
            if (inline)
            {
                var disposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
                disposition.SetHttpFileName(fileName);
                Response.Headers.ContentDisposition = disposition.ToString();
                return File(bytes, contentType);
            }
            return File(bytes, contentType, fileName);
        }
        catch (FileNotFoundException)
        {
            return NotFound(Loc.T("The requested offer PDF was not found."));
        }
        catch (EmployeeRuleException ex)
        {
            return NotFound(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            return StatusCode(503, Loc.T("Document storage is temporarily unavailable. Contact the administrator."));
        }
    }

    public async Task<IActionResult> OnPostReplaceSignedOfferPdfAsync(
        string roleDashboard,
        long offerId,
        string rowVersion,
        IFormFile? signedOfferPdf,
        string reason,
        CancellationToken ct)
    {
        Section = "job-offers";
        Mode = "view";
        if (!await AuthorizeAsync(ct) || !Access.CanEdit || !Access.CanViewSensitive) return Forbid();
        if (files == null) return StatusCode(503);

        StoredRecruitmentFile? stored = null;
        try
        {
            if (signedOfferPdf == null || signedOfferPdf.Length == 0)
                throw new EmployeeRuleException(Loc.T("Choose a signed Offer Letter PDF file (.pdf) to upload."));
            stored = await files.StoreOfferPdfAsync(signedOfferPdf, ct);
            await service.ReplaceSignedOfferPdfAsync(offerId, rowVersion, stored, reason, ct);
            Message = Loc.T("Signed offer letter PDF updated and recorded in audit history.");
            return RedirectToPage(new { roleDashboard = Definition.Slug, Section = "job-offers", mode = "view", id = offerId, RecordView });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            if (stored != null) files.RemoveUncommitted(stored.Key);
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("This offer changed. Refresh and try again."));
            await LoadAsync(ct);
            if (!await LoadInputAsync(offerId, ct)) return NotFound();
            return Page();
        }
    }

    public async Task<IActionResult> OnPostRequestSignedOfferReuploadAsync(
        string roleDashboard,
        long offerId,
        string rowVersion,
        string? hrNote,
        CancellationToken ct)
    {
        Section = "job-offers";
        Mode = "view";
        if (!await AuthorizeAsync(ct) || !Access.CanEdit || !Access.CanViewSensitive) return Forbid();
        try
        {
            await service.RequestSignedOfferReuploadAsync(offerId, rowVersion, hrNote, ct);
            Message = Loc.T("A private re-upload link has been sent to the candidate's personal email.");
            return RedirectToPage(new { roleDashboard = Definition.Slug, Section = "job-offers", mode = "view", id = offerId, RecordView });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("This offer changed. Refresh and try again."));
            await LoadAsync(ct);
            if (!await LoadInputAsync(offerId, ct)) return NotFound();
            return Page();
        }
    }

    private string BuildBookingUrl(string token, bool allowRelativeFallback = false)
    {
        var relativePath = $"/Recruitment/InterviewSchedule?token={Uri.EscapeDataString(token)}";
        if (settings != null)
        {
            if (!allowRelativeFallback)
                return settings.PublicUrl(relativePath);
            try
            {
                return settings.PublicUrl(relativePath);
            }
            catch (EmployeeRuleException)
            {
            }
        }
        return relativePath;
    }

    public async Task<IActionResult> OnPostResendBookingLinkAsync(string roleDashboard, long interviewId, CancellationToken ct)
    {
        Section = "interviews";
        if(!await AuthorizeAsync(ct) || !Access.CanEdit) return Forbid();
        try
        {
            var token = await service.CreateInterviewBookingTokenAsync(interviewId, protection, ct);
            var bookingUrl = BuildBookingUrl(token);
            await service.ResendInterviewBookingInvitationAsync(interviewId, bookingUrl, ct);
            BookingUrl = bookingUrl;
            Message = Loc.T("Self-scheduling link resent to candidate.");
        }
        catch(Exception ex) when(ex is EmployeeRuleException or DbUpdateException)
        {
            Message = ex.Message;
        }
        return RedirectToPage(new { roleDashboard = Definition.Slug, Section = "interviews", Mode = (string?)null });
    }

    public async Task<IActionResult> OnPostCancelInterviewAsync(string roleDashboard, long interviewId, string? cancelReason, CancellationToken ct)
    {
        Section = "interviews";
        if(!await AuthorizeAsync(ct) || !Access.CanEdit) return Forbid();
        try
        {
            var reason = string.IsNullOrWhiteSpace(cancelReason) ? "Interview cancelled by HR." : cancelReason.Trim();
            await service.CancelInterviewAsync(interviewId, reason, ct);
            Message = Loc.T("Interview session cancelled.");
        }
        catch(Exception ex) when(ex is EmployeeRuleException or DbUpdateException)
        {
            Message = ex.Message;
        }
        return RedirectToPage(new { roleDashboard = Definition.Slug, Section = "interviews", Mode = (string?)null });
    }

    public async Task<IActionResult> OnPostSaveFormFieldsAsync(string roleDashboard, CancellationToken ct)
    {
        Section = "form-fields";
        if (!await AuthorizeAsync(ct) || !Access.CanEdit) return Forbid();
        try
        {
            if (formConfigService != null)
            {
                var actorId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : (long?)null;
                await formConfigService.SaveFormConfigAsync(_company, FormTab, FormFieldsInput, actorId, ct);
                Message = Loc.T("Form field configuration saved successfully.");
            }
            return RedirectToPage(new { roleDashboard = Definition.Slug, Section = "form-fields", FormTab });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("Configuration could not be saved. Refresh and try again."));
            await LoadAsync(ct);
            return Page();
        }
    }

    public async Task<IActionResult> OnPostResetFormFieldsAsync(string roleDashboard, CancellationToken ct)
    {
        Section = "form-fields";
        if (!await AuthorizeAsync(ct) || !Access.CanEdit) return Forbid();
        try
        {
            if (formConfigService != null)
            {
                var actorId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : (long?)null;
                await formConfigService.ResetFormConfigAsync(_company, FormTab, actorId, ct);
                Message = Loc.T("Form field configuration reset to default settings.");
            }
            return RedirectToPage(new { roleDashboard = Definition.Slug, Section = "form-fields", FormTab });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("Configuration could not be reset."));
            await LoadAsync(ct);
            return Page();
        }
    }

    public async Task<IActionResult> OnPostAsync(string roleDashboard, [FromForm] string? scheduleAction, [FromForm] string? offerAction = null, CancellationToken ct = default)
    {
        if(!await AuthorizeAsync(ct))return Forbid();
        if (Section == "job-vacancies" && !Input.Id.HasValue) return Forbid();
        if(Mode=="convert"?!CanConvert:Input.Id.HasValue?!Access.CanEdit:!Access.CanCreate)return Forbid();
        if(Section=="job-offers"&&Input.Status=="ACCEPTED"&&!Access.CanApprove)return Forbid();
        if(Section=="candidates-applicants"&&(!Access.CanViewSensitive||Input.Id.HasValue))return Forbid();
        if(Section=="job-offers"&&Mode!="convert"&&!Access.CanViewSensitive)return Forbid();
        try
        {
            // Auxiliary handler models (DecisionInput, OfferDecisionInput, OfferReassignInput, OfferWorkflowInput, ScreeningInput, FillUpAction)
            // fall back to plain property names during Razor model binding.
            // Their required validation belongs only to their dedicated POST handlers.
            var auxiliaryFields = typeof(ApplicationDecisionInput).GetProperties()
                .Concat(typeof(OfferApprovalDecisionInput).GetProperties())
                .Concat(typeof(OfferApprovalReassignInput).GetProperties())
                .Concat(typeof(OfferWorkflowConfigInput).GetProperties())
                .Concat(typeof(OfferWorkflowStepInput).GetProperties())
                .Concat(typeof(ScreeningActionInput).GetProperties())
                .Concat(typeof(FillUpActionInput).GetProperties())
                .Concat(typeof(FormFieldDefinition).GetProperties())
                .Select(p => p.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var key in ModelState.Keys.Where(k =>
                k.StartsWith(nameof(DecisionInput) + ".", StringComparison.Ordinal) ||
                k.StartsWith(nameof(OfferDecisionInput) + ".", StringComparison.Ordinal) ||
                k.StartsWith(nameof(OfferReassignInput) + ".", StringComparison.Ordinal) ||
                k.StartsWith(nameof(OfferWorkflowInput) + ".", StringComparison.Ordinal) ||
                k.StartsWith(nameof(ScreeningInput) + ".", StringComparison.Ordinal) ||
                k.StartsWith(nameof(FillUpAction) + ".", StringComparison.Ordinal) ||
                k.StartsWith(nameof(FormFieldsInput) + "[", StringComparison.Ordinal) ||
                auxiliaryFields.Contains(k)).ToList())
            {
                ModelState.Remove(key);
            }
            ModelState.Remove("VacancyTab");
            ModelState.Remove("FormTab");
            ModelState.Remove("FormFieldsInput");
            ModelState.Remove(nameof(OfferPdfFile));
            ModelState.Remove("offerId");
            ModelState.Remove("signedOfferPdf");
            ModelState.Remove("hrNote");
            ModelState.Remove("confirmSendOffer");

            if(Mode=="convert")ModelState.Remove("Input.Status"); // Conversion uses the stored accepted offer, never a posted status.
            if(Section=="job-offers"&&Mode!="convert")
            {
                ModelState.Remove("Reason");
                ModelState.Remove("Input.Reason");
                ModelState.Remove("Input.Status");
                if(!string.IsNullOrWhiteSpace(offerAction))
                {
                    Input.OfferAction=offerAction;
                    if (string.Equals(offerAction, "submit", StringComparison.OrdinalIgnoreCase))
                    {
                        var hasActiveWf = await db.Set<ApprovalWorkflowDefinition>().AsNoTracking()
                            .AnyAsync(w => w.CompanyId == _company && w.ProcessCode == RecruitmentService.JobOfferProcessCode && w.IsActive && w.DeletedAt == null, ct);
                        if (!hasActiveWf)
                        {
                            throw new EmployeeRuleException(Loc.T("Cannot submit job offer for approval: there is no active job offer approval workflow configured for {0}. Please configure and activate an approval workflow before submitting.", CompanyName));
                        }
                    }
                    Input.Status=string.Equals(offerAction,"submit",StringComparison.OrdinalIgnoreCase)?"PENDING_APPROVAL":"DRAFT";
                }
                else if(string.IsNullOrWhiteSpace(Input.Status))
                {
                    Input.Status="DRAFT";
                }
            }
            // A vacancy's position always comes from its requisition (VacancyAsync overwrites it),
            // so a blank Position select must not block the save with "The value '' is invalid."
            if(Section=="job-vacancies"&&Input.RequisitionId.HasValue)ModelState.Remove("Input.PositionId");
            ModelState.Remove("VacancyTab");
            ModelState.Remove(nameof(RecordView)); // List visibility is optional UI state, not a business-form field.

            if(Section=="interviews"&&scheduleAction=="invite")
            {
                ModelState.Remove("Input.ScheduledStart");
                ModelState.Remove("Input.ScheduledEnd");
                if(Input.ApplicationId <= 0)
                    throw new EmployeeRuleException(Loc.T("Select a candidate application."));
                if(!Input.LeadInterviewerId.HasValue||Input.LeadInterviewerId==0)
                    throw new EmployeeRuleException(Loc.T("Select an assigned interviewer."));
                Input.InterviewerIds=[Input.LeadInterviewerId.Value];
                Input.Status="PENDING_SLOT_SELECTION";
                if(Input.RoundNo<1)Input.RoundNo=1;
                var zone=await companyTime.GetTimeZoneAsync(ct);
                var localNow=TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,zone);
                Input.ScheduledStart=localNow.AddDays(7);
                Input.ScheduledEnd=Input.ScheduledStart.AddMinutes(30);

                _ = settings?.PublicUrl("/Recruitment/InterviewSchedule");
                var savedId=await service.SaveAsync(Section,Input,ct);
                var token=await service.CreateInterviewBookingTokenAsync(savedId,protection,ct);
                var bookingUrl=BuildBookingUrl(token);
                await service.ResendInterviewBookingInvitationAsync(savedId,bookingUrl,ct);
                BookingUrl=bookingUrl;
                Message=Loc.T("Interview self-scheduling invitation sent to candidate. Booking link generated.");
                return RedirectToPage(new{roleDashboard=Definition.Slug,Section="interviews",Mode=(string?)null});
            }

            if(Section=="interviews"&&!Input.Id.HasValue)
            {
                ModelState.Remove("Input.Status");
                Input.Status="SCHEDULED";
            }
            if(!ModelState.IsValid)throw new EmployeeRuleException(Loc.T("Review the highlighted fields."));
            if(Section=="interviews")
            {
                if(Input.LeadInterviewerId.HasValue&&(Input.InterviewerIds==null||Input.InterviewerIds.Count==0))
                    Input.InterviewerIds=[Input.LeadInterviewerId.Value];
                var zone=await companyTime.GetTimeZoneAsync(ct);
                var start=DateTime.SpecifyKind(Input.ScheduledStart.DateTime,DateTimeKind.Unspecified);
                var end=DateTime.SpecifyKind(Input.ScheduledEnd.DateTime,DateTimeKind.Unspecified);
                if(zone.IsInvalidTime(start)||zone.IsInvalidTime(end)||zone.IsAmbiguousTime(start)||zone.IsAmbiguousTime(end))throw new EmployeeRuleException(Loc.T("Choose an unambiguous company-local interview time."));
                Input.ScheduledStart=new DateTimeOffset(start,zone.GetUtcOffset(start));Input.ScheduledEnd=new DateTimeOffset(end,zone.GetUtcOffset(end));
            }
            if (Mode == "convert")
            {
                var offerForConvert = await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.Id == Input.Id && o.DeletedAt == null, ct);
                if (offerForConvert != null)
                {
                    var appForConvert = await db.Set<JobApplication>().SingleOrDefaultAsync(a => a.Id == offerForConvert.ApplicationId && a.DeletedAt == null, ct);
                    var vacForConvert = appForConvert != null ? await db.Set<JobVacancy>().SingleOrDefaultAsync(v => v.Id == appForConvert.VacancyId && v.DeletedAt == null, ct) : null;
                    if (vacForConvert?.BranchId != null) Input.BranchId = vacForConvert.BranchId.Value;
                    if (offerForConvert.EmploymentTypeId.HasValue) Input.EmploymentTypeId = offerForConvert.EmploymentTypeId.Value;
                    else if (vacForConvert?.EmploymentTypeId != null) Input.EmploymentTypeId = vacForConvert.EmploymentTypeId.Value;
                    Input.ProbationMonths = offerForConvert.ProbationMonths;
                }

                if (string.IsNullOrWhiteSpace(Input.LoginEmail))
                    throw new EmployeeRuleException(Loc.T("Enter a company email address for the employee."));
                var trimmedEmail = Input.LoginEmail.Trim();
                if (!System.Text.RegularExpressions.Regex.IsMatch(trimmedEmail, @"^[^@\s]+@[^@\s]+\.[^@\s]+$") || trimmedEmail.Length > 320)
                    throw new EmployeeRuleException(Loc.T("Enter a valid company email address (at most 320 characters)."));
                var normalizedEmail = trimmedEmail.ToLowerInvariant();
                if (await db.Users.AnyAsync(u => u.Email == normalizedEmail, ct))
                    throw new EmployeeRuleException(Loc.T("The company email '{0}' is already in use by another user in HRMS. Please enter a different email address.", trimmedEmail));
                if (!Input.UserGroupId.HasValue || Input.UserGroupId <= 0)
                    throw new EmployeeRuleException(Loc.T("Select an HRMS User Group for the employee."));

                ProcessedPicture? processedPhoto = null;
                if (ProfilePhoto is { Length: > 0 })
                {
                    try
                    {
                        processedPhoto = await PictureProcessor.ProcessAsync(
                            ProfilePhoto,
                            new PictureCrop(PhotoRotation, PhotoZoom, PhotoPanX, PhotoPanY),
                            company: false,
                            ct);
                    }
                    catch (PictureRuleException ex)
                    {
                        throw new EmployeeRuleException(Loc.T(ex.Message));
                    }
                    catch (PictureBusyException)
                    {
                        throw new EmployeeRuleException(Loc.T("Image processing is busy. Please try again shortly."));
                    }
                }

                Input.LoginEmail = normalizedEmail;
                var result = await service.ConvertAsync(Input, ct, processedPhoto);
                TempData["SuccessMessage"] = Loc.T("Employee {0} created. Company email ({1}) instructions were sent to their personal email, and the HRMS setup link was sent to {2}.", result.EmployeeNo, result.LoginEmail, result.LoginEmail);
                TempData["WarningMessage"] = result.Warning;
                return RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard = Definition.Slug, mode = "details", id = result.EmployeeId });
            }
            StoredRecruitmentFile? storedOfferPdf = null;
            if (Section == "job-offers" && Mode != "convert" && OfferPdfFile is { Length: > 0 })
            {
                if (files == null)
                    throw new EmployeeRuleException(Loc.T("Document storage is unavailable. Contact the administrator."));
                storedOfferPdf = await files.StoreOfferPdfAsync(OfferPdfFile, ct);
                Input.OfferPdfFileKey = storedOfferPdf.Key;
                Input.OfferPdfFileName = storedOfferPdf.Name;
                Input.OfferPdfChecksum = storedOfferPdf.Checksum;
            }

            long saved;
            try
            {
                saved = await service.SaveAsync(Section, Input, ct);
            }
            catch
            {
                if (storedOfferPdf != null) files?.RemoveUncommitted(storedOfferPdf.Key);
                throw;
            }
            Message=Section=="job-offers"&&Input.Status=="PENDING_APPROVAL"
                ?Loc.T("Job offer submitted for approval and routed through the company approval workflow.")
                :Section=="job-offers"&&Input.Status=="DRAFT"
                    ?Loc.T("Job offer draft saved without sending.")
                    :Loc.T("Changes saved.");
            if(Section=="interviews"&&Uri.TryCreate(Input.MeetingUrl,UriKind.Absolute,out var meeting)&&!meeting.Host.Equals("zoom.us",StringComparison.OrdinalIgnoreCase)&&!meeting.Host.EndsWith(".zoom.us",StringComparison.OrdinalIgnoreCase))
                Message+=" "+Loc.T("This is not a Zoom link. Confirm the meeting provider and joining instructions with all participants.");
            if(Section=="interviews"&&Mode=="add")
                return RedirectToPage("/Dashboard/RecruitmentInterviews",new{roleDashboard=Definition.Slug});
            if(Section=="job-vacancies")
            {
                var careerCache = HttpContext?.RequestServices.GetService<Microsoft.AspNetCore.OutputCaching.IOutputCacheStore>();
                if (careerCache is not null) await careerCache.EvictByTagAsync("careers-cache", ct);
                TempData["Message"] = Loc.T("Vacancy updated successfully.");
                return RedirectToPage("/Dashboard/RecruitmentVacancies",new{roleDashboard=Definition.Slug});
            }
            return RedirectToPage(new{roleDashboard=Definition.Slug,Section,Mode="view",id=saved});
        }
        catch(Exception ex) when(ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if(ex is DuplicateIdentityException duplicate)
            {
                Input.DuplicateAcknowledgementToken=duplicate.AcknowledgementToken;
                Input.AcknowledgeDuplicate=false;
                ModelState.Remove("Input.DuplicateAcknowledgementToken");
                ModelState.Remove("Input.AcknowledgeDuplicate");
            }
            ModelState.AddModelError("",ex is EmployeeRuleException?ex.Message:Loc.T("This record changed or conflicts with another record. Refresh and try again."));
            if(!Input.Id.HasValue)Mode="add";
            await LoadAsync(ct);
            if (Input.Id.HasValue)
            {
                var posted = Input;
                Input = new RecruitmentInput();
                await LoadInputAsync(posted.Id.Value, ct);
                if (Mode == "convert")
                {
                    Input.SuperiorId = posted.SuperiorId;
                    Input.LoginEmail = posted.LoginEmail;
                    Input.UserGroupId = posted.UserGroupId;
                    Input.AcknowledgeDuplicate = posted.AcknowledgeDuplicate;
                    Input.DuplicateAcknowledgementToken = posted.DuplicateAcknowledgementToken;
                }
                else
                {
                    var preservedPdfKey = Input.OfferPdfFileKey;
                    var preservedPdfName = Input.OfferPdfFileName;
                    var preservedPdfChecksum = Input.OfferPdfChecksum;
                    Input = posted;
                    if (string.IsNullOrWhiteSpace(Input.OfferPdfFileKey))
                    {
                        Input.OfferPdfFileKey = preservedPdfKey;
                        Input.OfferPdfFileName = preservedPdfName;
                        Input.OfferPdfChecksum = preservedPdfChecksum;
                    }
                }
            }
            return Page();
        }
    }

    private IQueryable<JobApplication> Apps => db.Set<JobApplication>().AsNoTracking().Where(a=>a.AppliedCompanyId==_company&&a.DeletedAt==null);
    private IQueryable<Row> Query() => Section switch
    {
        "form-fields" => Enumerable.Empty<Row>().AsQueryable(),
        "job-vacancies"=>from v in service.ApprovedVacancies().AsNoTracking()
            join p in db.Positions on v.PositionId equals p.Id
            join req in db.Set<JobRequisition>().AsNoTracking() on v.RequisitionId equals req.Id into reqs
            from req in reqs.DefaultIfEmpty()
            where v.CompanyId==_company&&v.DeletedAt==null
            select new Row{Id=v.Id,ArchivedAt=v.ArchivedAt,Version=v.RowVersion,Finished=db.ReferenceValues.Any(s=>s.Id==v.StatusId&&(s.ValueCode=="CLOSED"||s.ValueCode=="CANCELLED")),Code=v.VacancyCode,Name=v.Title,Detail=p.PositionTitle,StatusId=v.StatusId,Openings=v.Openings,RequisitionNo=req!=null?req.RequisitionNo:null,BranchId=v.BranchId},
        "candidates-applicants"=>from a in Apps join p in db.Set<ApplicantPersonalDetail>() on a.Id equals p.ApplicationId join v in db.Set<JobVacancy>() on a.VacancyId equals v.Id join position in db.Positions on a.AppliedPositionId equals position.Id where p.DeletedAt==null&&v.DeletedAt==null select new Row{Id=a.Id,ArchivedAt=a.ArchivedAt,Version=a.RowVersion,Finished=db.ReferenceValues.Any(s=>s.Id==a.StatusId&&(s.ValueCode=="REJECTED"||s.ValueCode=="WITHDRAWN"||s.ValueCode=="HIRED")),Code=a.ApplicationNo,Name=p.FullName,Email=p.PersonalEmail,Mobile=p.MobileNo,Detail=v.Title,VacancyTitle=v.Title,VacancyId=v.Id,BranchId=v.BranchId,DepartmentId=position.DepartmentId,SourceId=a.SourceId,ApplicationDate=a.ApplicationDate,SiteName=db.BranchSites.Where(b=>b.Id==v.BranchId).Select(b=>b.SiteName).FirstOrDefault(),SourceName=db.ReferenceValues.Where(r=>r.Id==a.SourceId).Select(r=>r.ValueName).FirstOrDefault(),StatusId=a.StatusId,Locked=a.ConvertedEmployeeId!=null,EmployeeId=a.ConvertedEmployeeId},
        "employee-fill-up-forms"=>from f in db.Set<ApplicantFillUpForm>().AsNoTracking() join a in Apps on f.ApplicationId equals a.Id join p in db.Set<ApplicantPersonalDetail>() on a.Id equals p.ApplicationId join v in db.Set<JobVacancy>() on a.VacancyId equals v.Id where f.DeletedAt==null&&p.DeletedAt==null&&v.DeletedAt==null select new Row{Id=f.Id,ArchivedAt=f.ArchivedAt,Version=f.RowVersion,Finished=f.Status=="READY_FOR_INTERVIEW"||db.ReferenceValues.Any(s=>s.Id==a.StatusId&&(s.ValueCode=="REJECTED"||s.ValueCode=="WITHDRAWN"||s.ValueCode=="HIRED")),Code=a.ApplicationNo,Name=p.FullName,Email=p.PersonalEmail,Mobile=p.MobileNo,Detail=v.Title,VacancyTitle=v.Title,VacancyId=v.Id,ApplicationDate=a.ApplicationDate,WorkflowStatus=f.Status,ProgressPercent=f.ProgressPercent,SubmittedAt=f.SubmittedAt,ReviewedAt=f.ReviewedAt,InvitationExpiry=db.Set<ApplicationInvitation>().Where(i=>i.Id==f.LatestInvitationId&&i.DeletedAt==null).Select(i=>(DateTimeOffset?)i.ExpiresAt).FirstOrDefault(),Recruiter=db.Users.Where(u=>u.Id==f.AssignedRecruiterUserId&&u.DeletedAt==null).Select(u=>u.Email).FirstOrDefault(),Locked=f.Status=="READY_FOR_INTERVIEW"},
        "interviews"=>from i in db.Set<ApplicationInterview>().AsNoTracking()
            join a in Apps on i.ApplicationId equals a.Id
            join p in db.Set<ApplicantPersonalDetail>() on a.Id equals p.ApplicationId
            join v in db.Set<JobVacancy>() on a.VacancyId equals v.Id into vacs from v in vacs.DefaultIfEmpty()
            join pos in db.Positions on a.AppliedPositionId equals pos.Id into poss from pos in poss.DefaultIfEmpty()
            join st in db.ReferenceValues on i.StatusId equals st.Id into sts from st in sts.DefaultIfEmpty()
            join emp in db.Employees on i.InterviewerEmployeeId equals emp.Id into emps from emp in emps.DefaultIfEmpty()
            join dept in db.Departments on emp.DepartmentId equals dept.Id into depts from dept in depts.DefaultIfEmpty()
            where i.DeletedAt==null&&p.DeletedAt==null
            select new Row{
                Id=i.Id,
                ArchivedAt=i.ArchivedAt,
                Version=i.RowVersion,
                Finished=i.FeedbackLockedAt!=null||(st!=null&&(st.ValueCode=="CANCELLED"||st.ValueCode=="NO_SHOW"||st.ValueCode=="COMPLETED")),
                Code=a.ApplicationNo,
                Name=p.FullName,
                Email=p.PersonalEmail,
                Mobile=p.MobileNo,
                Detail=v!=null?v.Title:Loc.T("Interview round"),
                VacancyTitle=v!=null?v.Title:null,
                VacancyId=a.VacancyId,
                PositionTitle=pos!=null?pos.PositionTitle:null,
                RoundNo=i.RoundNo,
                InterviewerName=emp!=null?emp.FullName:null,
                InterviewerDepartment=dept!=null?dept.DepartmentName:null,
                ScheduledStart=i.ScheduledStart,
                ScheduledEnd=i.ScheduledEnd,
                StatusCode=st!=null?st.ValueCode:"",
                StatusName=st!=null?st.ValueName:"",
                StatusId=i.StatusId,
                InterviewMode=i.InterviewMode,
                Location=i.Location,
                MeetingUrl=i.MeetingUrl,
                Locked=a.ConvertedEmployeeId!=null,
                EmployeeId=a.ConvertedEmployeeId
            },
        "job-offers"=>from o in db.Set<JobOffer>().AsNoTracking()
            join a in Apps on o.ApplicationId equals a.Id
            join p in db.Set<ApplicantPersonalDetail>() on a.Id equals p.ApplicationId
            join pos in db.Positions on o.PositionId equals pos.Id into poss from pos in poss.DefaultIfEmpty()
            join dept in db.Departments on pos.DepartmentId equals dept.Id into depts from dept in depts.DefaultIfEmpty()
            where o.DeletedAt==null&&p.DeletedAt==null
            select new Row{Id=o.Id,ArchivedAt=o.ArchivedAt,Version=o.RowVersion,Finished=db.ReferenceValues.Any(s=>s.Id==o.StatusId&&(s.ValueCode=="REJECTED"||s.ValueCode=="DECLINED"||s.ValueCode=="EXPIRED"||(s.ValueCode=="ACCEPTED"&&a.ConvertedEmployeeId!=null)||s.ValueCode=="COMPLETED"||s.ValueCode=="CANCELLED")),Code=o.OfferNo,Name=p.FullName,Detail=(pos!=null?pos.PositionTitle:"Offer")+(dept!=null?" · "+dept.DepartmentName:""),StatusId=o.StatusId,Locked=o.AcceptedAt!=null,EmployeeId=a.ConvertedEmployeeId},
        _ => from v in db.Set<JobVacancy>().AsNoTracking().Where(v => false) select new Row()
    };

    private async Task LoadAsync(CancellationToken ct)
    {
        if (Section == "form-fields")
        {
            if (formConfigService != null)
            {
                AllFormConfigs = await formConfigService.GetAllFormConfigsAsync(_company, ct);
            }
            if (string.IsNullOrWhiteSpace(FormTab) || !RecruitmentFormConfigService.FormCodes.Contains(FormTab.ToLowerInvariant()))
            {
                FormTab = "apply";
            }
            ActiveFormConfig = AllFormConfigs.GetValueOrDefault(FormTab);
            if (ActiveFormConfig != null && (FormFieldsInput == null || FormFieldsInput.Count == 0))
            {
                FormFieldsInput = ActiveFormConfig.Fields.Select(f => new FormFieldDefinition
                {
                    Key = f.Key,
                    DefaultLabel = f.DefaultLabel,
                    CustomLabel = f.CustomLabel,
                    IsVisible = f.IsVisible,
                    IsRequired = f.IsRequired,
                    HelpText = f.HelpText,
                    LockVisible = f.LockVisible,
                    LockRequired = f.LockRequired
                }).ToList();
            }
            return;
        }

        if (Section == "job-vacancies")
        {
            CanEditSalary = await service.CanEditVacancySalaryAsync(ct);
            CanViewSalary = await service.CanViewVacancySalaryAsync(ct);
        }
        CompanyToday=await companyTime.GetTodayAsync(ct);
        References=await db.ReferenceValues.AsNoTracking().Include(r=>r.ReferenceType).Where(r=>(r.CompanyId==null||r.CompanyId==_company)&&r.DeletedAt==null&&r.IsActive).OrderBy(r=>r.SortOrder).ToListAsync(ct);
        var query=Query();
        NormalizeRecordView();
        query = RecordViewQuery(query, RecordView);
        if (!string.IsNullOrWhiteSpace(Search))
        {
            var s = Search.Trim();
            query = Section switch
            {
                "job-vacancies" => query.Where(r => r.Code.Contains(s) || r.Name.Contains(s) || (r.Detail != null && r.Detail.Contains(s)) || (r.RequisitionNo != null && r.RequisitionNo.Contains(s))),
                "candidates-applicants" => query.Where(r => r.Code.Contains(s) || r.Name.Contains(s) || (r.Detail != null && r.Detail.Contains(s)) || (r.VacancyTitle != null && r.VacancyTitle.Contains(s)) || (Access.CanViewSensitive && r.Email != null && r.Email.Contains(s)) || (Access.CanViewSensitive && r.Mobile != null && r.Mobile.Contains(s))),
                "employee-fill-up-forms" => query.Where(r => r.Code.Contains(s) || r.Name.Contains(s) || (r.Detail != null && r.Detail.Contains(s)) || (r.VacancyTitle != null && r.VacancyTitle.Contains(s)) || (Access.CanViewSensitive && r.Email != null && r.Email.Contains(s)) || (Access.CanViewSensitive && r.Mobile != null && r.Mobile.Contains(s))),
                "interviews" => query.Where(r => r.Code.Contains(s) || r.Name.Contains(s) || (r.Detail != null && r.Detail.Contains(s)) || (r.VacancyTitle != null && r.VacancyTitle.Contains(s)) || (r.InterviewerName != null && r.InterviewerName.Contains(s)) || (Access.CanViewSensitive && r.Email != null && r.Email.Contains(s)) || (Access.CanViewSensitive && r.Mobile != null && r.Mobile.Contains(s))),
                "job-offers" => query.Where(r => r.Code.Contains(s) || r.Name.Contains(s) || (r.Detail != null && r.Detail.Contains(s))),
                _ => query.Where(r => r.Code.Contains(s) || r.Name.Contains(s))
            };
        }
        if(Section=="job-vacancies")
        {
            var vacancyBase=service.ApprovedVacancies().AsNoTracking().Where(v=>v.CompanyId==_company&&v.DeletedAt==null);
            var vacancyStatuses=References.Where(r=>r.ReferenceType.TypeCode=="VACANCY_STATUS").ToDictionary(r=>r.ValueCode,r=>r.Id);
            var openId=vacancyStatuses.GetValueOrDefault("OPEN");
            var draftId=vacancyStatuses.GetValueOrDefault("DRAFT");
            var closedId=vacancyStatuses.GetValueOrDefault("CLOSED");
            var cancelledId=vacancyStatuses.GetValueOrDefault("CANCELLED");

            OpenVacancyCount=await vacancyBase.CountAsync(v=>v.StatusId==openId||v.StatusId==draftId,ct);
            ClosedVacancyCount=await vacancyBase.CountAsync(v=>v.StatusId==closedId||v.StatusId==cancelledId,ct);
            AllVacancyCount=await vacancyBase.CountAsync(ct);

            if(RecordView=="active"&&string.Equals(VacancyTab,"active",StringComparison.OrdinalIgnoreCase))
                query=query.Where(r=>r.StatusId==openId||r.StatusId==draftId);
            else if(RecordView=="history"&&string.Equals(VacancyTab,"closed",StringComparison.OrdinalIgnoreCase))
                query=query.Where(r=>r.StatusId==closedId||r.StatusId==cancelledId);

            if(!string.IsNullOrWhiteSpace(StatusFilter))
            {
                var targetStatusId=vacancyStatuses.GetValueOrDefault(StatusFilter);
                if(targetStatusId!=0)
                    query=query.Where(r=>r.StatusId==targetStatusId);
            }
            if(BranchFilter.HasValue)query=query.Where(r=>r.BranchId==BranchFilter);
            Branches=await db.BranchSites.AsNoTracking().Where(b=>b.CompanyId==_company&&b.IsActive&&b.DeletedAt==null).OrderBy(b=>b.SiteName).Select(b=>new Choice(b.Id,b.SiteName)).ToListAsync(ct);
        }
        if(Section=="candidates-applicants")
        {
            if(VacancyFilter.HasValue)query=query.Where(r=>r.VacancyId==VacancyFilter);
            if(BranchFilter.HasValue)query=query.Where(r=>r.BranchId==BranchFilter);
            if(DepartmentFilter.HasValue)query=query.Where(r=>r.DepartmentId==DepartmentFilter);
            if(SourceFilter.HasValue)query=query.Where(r=>r.SourceId==SourceFilter);
            if(!string.IsNullOrWhiteSpace(StatusFilter))
            {var statusId=References.Where(r=>r.ReferenceType.TypeCode=="APPLICATION_STATUS"&&r.ValueCode==StatusFilter).Select(r=>(long?)r.Id).FirstOrDefault();query=query.Where(r=>r.StatusId==statusId);}
            var zone=await companyTime.GetTimeZoneAsync(ct);
            if(AppliedFrom.HasValue){var local=AppliedFrom.Value.ToDateTime(TimeOnly.MinValue);var start=new DateTimeOffset(local,zone.GetUtcOffset(local)).ToUniversalTime();query=query.Where(r=>r.ApplicationDate>=start);}
            if(AppliedTo.HasValue){var local=AppliedTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue);var end=new DateTimeOffset(local,zone.GetUtcOffset(local)).ToUniversalTime();query=query.Where(r=>r.ApplicationDate<end);}
            var statusCounts=await(from a in Apps join reference in db.ReferenceValues on a.StatusId equals reference.Id group a by reference.ValueCode into values select new{values.Key,Count=values.Count()}).ToListAsync(ct);
            CandidateCounts=statusCounts.ToDictionary(x=>x.Key,x=>x.Count,StringComparer.OrdinalIgnoreCase);
            Vacancies=await db.Set<JobVacancy>().AsNoTracking().Where(v=>v.CompanyId==_company&&v.DeletedAt==null).OrderByDescending(v=>v.Id).Select(v=>new Choice(v.Id,v.VacancyCode+" · "+v.Title)).ToListAsync(ct);
            Branches=await db.BranchSites.AsNoTracking().Where(b=>b.CompanyId==_company&&b.IsActive&&b.DeletedAt==null).OrderBy(b=>b.SiteName).Select(b=>new Choice(b.Id,b.SiteName)).ToListAsync(ct);
            Departments=await db.Departments.AsNoTracking().Where(d=>d.CompanyId==_company&&d.IsActive&&d.DeletedAt==null).OrderBy(d=>d.DepartmentName).Select(d=>new Choice(d.Id,d.DepartmentName)).ToListAsync(ct);
        }
        if(Section=="employee-fill-up-forms")
        {
            if(VacancyFilter.HasValue)query=query.Where(r=>r.VacancyId==VacancyFilter);
            if(!string.IsNullOrWhiteSpace(StatusFilter))query=query.Where(r=>r.WorkflowStatus==StatusFilter);
            if(AppliedFrom.HasValue){var zone=await companyTime.GetTimeZoneAsync(ct);var local=AppliedFrom.Value.ToDateTime(TimeOnly.MinValue);var start=new DateTimeOffset(local,zone.GetUtcOffset(local)).ToUniversalTime();query=query.Where(r=>r.SubmittedAt>=start);}
            if(AppliedTo.HasValue){var zone=await companyTime.GetTimeZoneAsync(ct);var local=AppliedTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue);var end=new DateTimeOffset(local,zone.GetUtcOffset(local)).ToUniversalTime();query=query.Where(r=>r.SubmittedAt<end);}
            Vacancies=await db.Set<JobVacancy>().AsNoTracking().Where(v=>v.CompanyId==_company&&v.DeletedAt==null).OrderByDescending(v=>v.Id).Select(v=>new Choice(v.Id,v.VacancyCode+" · "+v.Title)).ToListAsync(ct);
        }
        if(Section=="interviews")
        {
            if(VacancyFilter.HasValue)query=query.Where(r=>r.VacancyId==VacancyFilter);
            if(!string.IsNullOrWhiteSpace(StatusFilter))
            {
                var statusId=References.Where(r=>r.ReferenceType.TypeCode=="INTERVIEW_STATUS"&&r.ValueCode==StatusFilter).Select(r=>(long?)r.Id).FirstOrDefault();
                if(statusId.HasValue) query=query.Where(r=>r.StatusId==statusId);
            }
            Vacancies=await db.Set<JobVacancy>().AsNoTracking().Where(v=>v.CompanyId==_company&&v.DeletedAt==null).OrderByDescending(v=>v.Id).Select(v=>new Choice(v.Id,v.VacancyCode+" · "+v.Title)).ToListAsync(ct);
            await LoadInterviewerEmployeesAsync(ct);
            ScorecardTemplates=await db.Set<InterviewScorecardTemplate>().AsNoTracking().Where(t=>t.CompanyId==_company&&t.DeletedAt==null&&t.IsActive).OrderBy(t=>t.Name).ToListAsync(ct);
        }
        Count = await query.CountAsync(ct);
        PageNumber = Math.Clamp(PageNumber, 1, Math.Max(1, (Count + 19) / 20));
        Rows = await query.OrderByDescending(r => r.Id).Skip((PageNumber - 1) * 20).Take(20).ToListAsync(ct);
        if(CanManageArchives && archive!=null)
        {
            var eligibility=await archive.EligibilityBatchAsync(Section,Rows.Where(x=>x.ArchivedAt==null).Select(x=>x.Id).ToArray(),ct);
            foreach(var row in Rows)if(eligibility.TryGetValue(row.Id,out var result)){row.CanArchive=result.Allowed;row.ArchiveBlockedReason=result.Reason;}
        }
        if(Section=="candidates-applicants")
        {
            var zone=await companyTime.GetTimeZoneAsync(ct);
            foreach(var row in Rows.Where(r=>r.ApplicationDate.HasValue))
                row.ApplicationDateDisplay=TimeZoneInfo.ConvertTime(row.ApplicationDate!.Value,zone).ToString("dd MMM yyyy HH:mm");
        }
        if(!Access.CanViewSensitive)foreach(var row in Rows){row.Email=null;row.Mobile=null;}
        if(Section is "interviews" or "candidates-applicants")
        {
            var ids=Rows.Select(r=>r.Id).ToArray();var today=await companyTime.GetTodayAsync(ct);
            var pending=await db.Set<ApplicationInterview>().AsNoTracking().Where(i=>i.DeletedAt==null&&i.DecisionDueDate!=null&&i.FeedbackLockedAt==null&&(Section=="interviews"?ids.Contains(i.Id):ids.Contains(i.ApplicationId))&&Apps.Any(a=>a.Id==i.ApplicationId)).ToListAsync(ct);
            foreach(var row in Rows){var interview=pending.Where(i=>Section=="interviews"?i.Id==row.Id:i.ApplicationId==row.Id).OrderByDescending(i=>i.RoundNo).FirstOrDefault();if(interview!=null)row.DecisionNotice=(interview.DecisionDueDate<today?Loc.T("Overdue"):Loc.T("Awaiting decision"))+" · "+interview.DecisionDueDate?.ToString("dd MMM yyyy");}
        }
        if(Section=="interviews")
        {
            var zone=await companyTime.GetTimeZoneAsync(ct);
            foreach(var row in Rows)
            {
                if(row.StatusCode=="PENDING_SLOT_SELECTION")
                {
                    try
                    {
                        var token=await service.CreateInterviewBookingTokenAsync(row.Id,protection,ct);
                        row.BookingToken=token;
                        row.BookingUrl=BuildBookingUrl(token, allowRelativeFallback: true);
                    }
                    catch{}
                }
                else if(row.ScheduledStart.HasValue&&row.ScheduledEnd.HasValue)
                {
                    var startLocal=TimeZoneInfo.ConvertTime(row.ScheduledStart.Value,zone);
                    var endLocal=TimeZoneInfo.ConvertTime(row.ScheduledEnd.Value,zone);
                    row.ScheduledTimeDisplay=$"{startLocal:dd MMM yyyy, HH:mm} - {endLocal:HH:mm}";
                }
            }
        }
        if(Section=="job-offers")await LoadJobOffersWorkflowSetupAsync(ct);
        if(Mode==null)return;
        Positions = await (from p in db.Positions.AsNoTracking()
                           join d in db.Departments.AsNoTracking() on p.DepartmentId equals d.Id
                           join j in db.JobGrades.AsNoTracking() on p.JobGradeId equals j.Id
                           join g in db.CompanyJobGrades.AsNoTracking() on new { Company = _company, Grade = p.JobGradeId } equals new { Company = g.CompanyId, Grade = g.JobGradeId } into grs
                           from g in grs.Where(x => x.DeletedAt == null).DefaultIfEmpty()
                           where p.CompanyId == _company && p.IsActive && p.DeletedAt == null
                           select new Choice(p.Id, p.PositionTitle + " · " + d.DepartmentName + " · " + j.GradeCode, g != null ? (decimal?)g.MinimumSalary : null, g != null ? (decimal?)g.MaximumSalary : null)).ToListAsync(ct);
        if(Vacancies.Count==0)Vacancies=await db.Set<JobVacancy>().AsNoTracking().Where(v=>v.CompanyId==_company&&v.DeletedAt==null).Select(v=>new Choice(v.Id,v.VacancyCode+" · "+v.Title)).ToListAsync(ct);
        var allowedApplicationStages = Section == "interviews" ? new[] { "READY_FOR_INTERVIEW", "INTERVIEW" } : Section == "job-offers" ? new[] { "INTERVIEW", "OFFER" } : Array.Empty<string>();
        var appsData = await (from a in Apps join p in db.Set<ApplicantPersonalDetail>() on a.Id equals p.ApplicationId
            join st in db.ReferenceValues on a.StatusId equals st.Id into sts from st in sts.DefaultIfEmpty()
            join pos in db.Positions on a.AppliedPositionId equals pos.Id into poss from pos in poss.DefaultIfEmpty()
            join v in db.Set<JobVacancy>() on a.VacancyId equals v.Id into vacs from v in vacs.DefaultIfEmpty()
            where p.DeletedAt == null && (allowedApplicationStages.Length == 0 || (st != null && allowedApplicationStages.Contains(st.ValueCode)))
            orderby st != null && st.ValueCode == "READY_FOR_INTERVIEW" ? 0 : 1, pos != null ? pos.PositionTitle : (v != null ? v.Title : ""), p.FullName
            select new {
                a.Id,
                a.ApplicationNo,
                p.FullName,
                StatusCode = st != null ? st.ValueCode : "",
                StatusLabel = st != null && st.ValueCode == "READY_FOR_INTERVIEW" ? Loc.T("Ready for Interview") : (st != null && st.ValueCode == "INTERVIEW" ? Loc.T("Interview (In Progress)") : (st != null ? st.ValueName : "")),
                PositionTitle = pos != null && !string.IsNullOrWhiteSpace(pos.PositionTitle)
                    ? pos.PositionTitle
                    : (v != null && !string.IsNullOrWhiteSpace(v.Title) ? v.Title : "Unspecified Position")
            }).ToListAsync(ct);
        Applications = appsData.Select(x => new Choice(x.Id, $"{x.ApplicationNo} · {x.FullName} · {x.PositionTitle}")).ToList();
        CandidateApplications = appsData.Select(x => new CandidateApplicationItem(
            x.Id,
            $"{x.ApplicationNo} · {x.FullName} · {x.PositionTitle}",
            x.PositionTitle,
            x.StatusCode,
            x.StatusLabel,
            !string.IsNullOrWhiteSpace(x.StatusLabel) ? $"{x.StatusLabel} — {x.PositionTitle}" : x.PositionTitle
        )).ToList();
        CandidatePositions = CandidateApplications
            .Select(c => c.PositionTitle)
            .Where(p => !string.IsNullOrWhiteSpace(p) && p != "Unspecified Position")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p)
            .ToList();
        if(Branches.Count==0)Branches=await db.BranchSites.AsNoTracking().Where(b=>b.CompanyId==_company&&b.IsActive&&b.DeletedAt==null).Select(b=>new Choice(b.Id,b.SiteName)).ToListAsync(ct);
        await LoadInterviewerEmployeesAsync(ct);
        var requests=await(from r in db.Set<JobRequisition>().AsNoTracking()
            join p in db.Positions.AsNoTracking() on r.PositionId equals p.Id
            join d in db.Departments.AsNoTracking() on p.DepartmentId equals d.Id
            join g in db.CompanyJobGrades.AsNoTracking() on new { Company = _company, Grade = p.JobGradeId } equals new { Company = g.CompanyId, Grade = g.JobGradeId } into grs
            from g in grs.Where(x => x.DeletedAt == null).DefaultIfEmpty()
            where r.CompanyId==_company&&r.DeletedAt==null&&r.ArchivedAt==null&&db.ReferenceValues.Any(v=>v.Id==r.StatusId&&(v.ValueCode=="APPROVED"||v.ValueCode=="FULFILLED"))
            orderby r.Id descending select new{r,p.PositionTitle,d.DepartmentName,MinSalary=g!=null?(decimal?)g.MinimumSalary:null,MaxSalary=g!=null?(decimal?)g.MaximumSalary:null}).ToListAsync(ct);
        foreach(var item in requests)
        {
            var allocated=await db.Set<JobVacancy>().Where(v=>v.RequisitionId==item.r.Id&&v.DeletedAt==null
                &&!db.ReferenceValues.Any(s=>s.Id==v.StatusId&&s.ValueCode=="CANCELLED")).SumAsync(v=>(int?)v.Openings,ct)??0;
            var remaining=Math.Max(0,item.r.Headcount-allocated);
            if(remaining>0||Input.RequisitionId==item.r.Id)
                Requisitions.Add(new(item.r.Id,$"{item.r.RequisitionNo} · {item.PositionTitle} · {remaining} remaining",item.r.PositionId??0,item.PositionTitle,item.DepartmentName,item.r.Headcount,allocated,remaining,item.r.TargetStartDate,item.r.RequestedByEmployeeId,item.MinSalary,item.MaxSalary));
        }
        if(Section=="job-vacancies"&&Input.RequisitionId.HasValue)await LoadVacancySummaryAsync(Input.RequisitionId.Value,Input.Id,ct);
        if(Input.Id.HasValue && Section=="candidates-applicants")PreHireAllowed=await db.Set<JobOffer>().AnyAsync(o=>o.ApplicationId==Input.Id&&o.AcceptedAt!=null&&o.DeletedAt==null,ct);
        if(Mode=="convert")UserGroups=await userGroups.GetRecruitmentAssignableAsync(ct);
        if(Section=="job-offers")await LoadJobOffersContextAsync(ct);
    }

    private void Copy(object source)
    {
        foreach(var target in typeof(RecruitmentInput).GetProperties())
        {
            var prop=source.GetType().GetProperty(target.Name);
            if(prop!=null&&prop.PropertyType==target.PropertyType)target.SetValue(Input,prop.GetValue(source));
        }
    }
    private async Task<bool> LoadInputAsync(long id,CancellationToken ct)
    {
        if(Section is "candidates-applicants" or "employee-fill-up-forms")
        {
            var candidateId=Section=="candidates-applicants"?id:await db.Set<ApplicantFillUpForm>().Where(f=>f.Id==id&&f.DeletedAt==null).Select(f=>f.ApplicationId).SingleOrDefaultAsync(ct);
            if(await service.BlindInterviewAsync(candidateId,ct)!=null)return false;
        }
        var row=await Query().SingleOrDefaultAsync(r=>r.Id==id,ct);
        if(row==null)return false;
        SelectedArchivedAt=row.ArchivedAt;
        if(row.ArchivedAt!=null&&Mode is "edit" or "convert")Mode="view";
        if(row.Locked&&Mode=="edit")Mode="view";
        object? entity=Section switch
        {
            "job-vacancies"=>await db.Set<JobVacancy>().AsNoTracking().SingleAsync(e=>e.Id==id,ct),
            "candidates-applicants"=>await Apps.SingleAsync(e=>e.Id==id,ct),
            "employee-fill-up-forms"=>await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleAsync(e=>e.Id==id,ct),
            "interviews"=>await db.Set<ApplicationInterview>().AsNoTracking().SingleAsync(e=>e.Id==id,ct),
            "job-offers"=>await db.Set<JobOffer>().AsNoTracking().SingleAsync(e=>e.Id==id,ct),_=>null
        };
        if(entity==null)return false;
        Copy(entity);Input.Id=id;
        if(Section=="job-offers"&&!Access.CanViewSensitive)Input.BasicSalary=0;
        Input.RowVersion=Convert.ToBase64String((byte[])entity.GetType().GetProperty("RowVersion")!.GetValue(entity)!);
        var statusProperty=entity.GetType().GetProperty("StatusId");
        var status=statusProperty==null?null:(long?)statusProperty.GetValue(entity);
        Input.Status=entity is ApplicantFillUpForm fillStatus?fillStatus.Status:References.FirstOrDefault(r=>r.Id==status)?.ValueCode??"";
        if(Section=="job-offers"&&entity is JobOffer loadedOffer)
        {
            IsOfferConverted=await Apps.AnyAsync(a=>a.Id==loadedOffer.ApplicationId&&a.ConvertedEmployeeId!=null,ct);
            OfferContext=await service.GetOfferContextSummaryAsync(loadedOffer.ApplicationId,loadedOffer.PositionId,ct);
            if(OfferContext!=null)SelectedDepartmentName=OfferContext.DepartmentName;
            Input.EmploymentTypeId=loadedOffer.EmploymentTypeId??OfferContext?.EmploymentTypeId??0;
            Input.ProbationMonths=loadedOffer.ProbationMonths;
            Input.SalaryFrequency=loadedOffer.SalaryFrequency;
            Input.ContractEndDate=loadedOffer.ContractEndDate;
            Input.OfferTemplateCode=loadedOffer.OfferTemplateCode;
            Input.SpecialTerms=loadedOffer.SpecialTerms;
            Input.OfferPdfFileKey=loadedOffer.OfferPdfFileKey;
            Input.OfferPdfFileName=loadedOffer.OfferPdfFileName;
            Input.OfferPdfChecksum=loadedOffer.OfferPdfChecksum;
            OfferApprovalState=await service.GetOfferApprovalStateAsync(loadedOffer.Id,ct);
            OfferDecisionInput.OfferId=loadedOffer.Id;
            OfferDecisionInput.RowVersion=Input.RowVersion;
            OfferReassignInput.OfferId=loadedOffer.Id;
            if(OfferApprovalState?.LatestDocumentVersion!=null)
            {
                OfferPreviewHtml=OfferApprovalState.LatestDocumentVersion.DocumentHtml;
            }
            else if(Access.CanViewSensitive)
            {
                var appEntity=await Apps.SingleOrDefaultAsync(a=>a.Id==loadedOffer.ApplicationId,ct);
                if(appEntity!=null)
                {
                    var rendered=await service.RenderOfferLetterAsync(appEntity,loadedOffer,ct);
                    OfferPreviewHtml=rendered.Html;
                }
            }
            History=await db.Set<RecruitmentStatusHistory>().AsNoTracking()
                .Where(h=>h.ApplicationId==loadedOffer.ApplicationId&&(h.OfferId==loadedOffer.Id||h.OfferId==null)&&h.DeletedAt==null)
                .OrderByDescending(h=>h.CreatedAt).ToListAsync(ct);
            if(Mode=="convert")
            {
                var applicationId=loadedOffer.ApplicationId;
                var personal=await db.Set<ApplicantPersonalDetail>().AsNoTracking()
                    .SingleOrDefaultAsync(value=>value.ApplicationId==applicationId&&value.DeletedAt==null, ct);
                var companyEntity = await db.Companies.AsNoTracking()
                    .Where(c => c.Id == _company)
                    .Select(c => new { c.CompanyName, c.Website, c.Email, c.CompanyCode })
                    .FirstOrDefaultAsync(ct);

                var domain = "company.com";
                if (!string.IsNullOrWhiteSpace(companyEntity?.Website))
                {
                    var site = companyEntity.Website.Trim();
                    if (!site.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !site.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        site = "https://" + site;
                    if (Uri.TryCreate(site, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
                    {
                        domain = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(companyEntity?.Email) && companyEntity.Email.Contains('@'))
                {
                    domain = companyEntity.Email.Split('@').Last().Trim().ToLowerInvariant();
                }
                else if (!string.IsNullOrWhiteSpace(companyEntity?.CompanyCode))
                {
                    var cleanCode = System.Text.RegularExpressions.Regex.Replace(companyEntity.CompanyCode, @"[^a-zA-Z0-9]", "").ToLowerInvariant();
                    if (!string.IsNullOrWhiteSpace(cleanCode)) domain = cleanCode + ".com";
                }

                var candidateName = personal?.FullName ?? personal?.PreferredName ?? "employee";
                var nameParts = System.Text.RegularExpressions.Regex.Split(candidateName.Trim(), @"[\s\-_.]+")
                    .Select(p => System.Text.RegularExpressions.Regex.Replace(p, @"[^a-zA-Z0-9]", "").ToLowerInvariant())
                    .Where(p => !string.IsNullOrEmpty(p))
                    .ToList();

                var emailUsername = nameParts.Count switch
                {
                    0 => "employee",
                    1 => nameParts[0],
                    _ => string.Join(".", nameParts)
                };

                var candidateEmail = $"{emailUsername}@{domain}";
                if (await db.Users.AnyAsync(u => u.Email == candidateEmail, ct))
                {
                    var counter = 2;
                    while (await db.Users.AnyAsync(u => u.Email == $"{emailUsername}{counter}@{domain}", ct) && counter < 100)
                    {
                        counter++;
                    }
                    candidateEmail = $"{emailUsername}{counter}@{domain}";
                }

                if (string.IsNullOrWhiteSpace(Input.LoginEmail))
                {
                    Input.LoginEmail = candidateEmail;
                }
                var offerVacancy=await(from a in Apps join v in db.Set<JobVacancy>() on a.VacancyId equals v.Id where a.Id==applicationId select v).SingleAsync(ct);
                Input.BranchId=offerVacancy.BranchId??0;
                Input.EmploymentTypeId=loadedOffer.EmploymentTypeId??offerVacancy.EmploymentTypeId??0;
                Input.ProbationMonths=loadedOffer.ProbationMonths;

                var offerPos = await db.Positions.AsNoTracking()
                    .Include(p => p.JobGrade)
                    .FirstOrDefaultAsync(p => p.Id == loadedOffer.PositionId && p.CompanyId == _company && p.DeletedAt == null, ct);

                var currentGradeLevel = offerPos?.JobGrade?.GradeLevel ?? 0;
                var targetReportPosId = offerPos?.ReportsToPositionId;

                var currentLeader = await db.Employees.AsNoTracking()
                    .Where(e => e.CompanyId == _company && e.IsActive && e.DeletedAt == null && e.SuperiorId == null)
                    .OrderByDescending(e => e.JobGrade != null ? e.JobGrade.GradeLevel : 0)
                    .ThenBy(e => e.Id)
                    .Select(e => new
                    {
                        Label = e.EmployeeNo + " · " + (e.FullName ?? "Employee"),
                        GradeLevel = e.JobGrade != null ? e.JobGrade.GradeLevel : 0
                    })
                    .FirstOrDefaultAsync(ct);

                CurrentCompanyLeaderLabel = currentLeader?.Label;
                CanBeCompanyLeader = !targetReportPosId.HasValue
                    && (currentLeader == null || currentGradeLevel >= currentLeader.GradeLevel);

                var querySupervisors = from e in db.Employees.AsNoTracking()
                                       join p in db.Positions.AsNoTracking() on e.PositionId equals p.Id
                                       join g in db.JobGrades.AsNoTracking() on p.JobGradeId equals g.Id
                                       where e.CompanyId == _company && e.IsActive && e.DeletedAt == null
                                             && p.CompanyId == _company && p.IsActive && p.DeletedAt == null
                                       select new {
                                           e.Id,
                                           e.EmployeeNo,
                                           FullName = e.FullName ?? "Employee",
                                           PositionId = p.Id,
                                           PositionTitle = p.PositionTitle,
                                           GradeName = g.GradeName,
                                           GradeLevel = g.GradeLevel
                                       };

                var allActiveSupervisors = await querySupervisors
                    .OrderByDescending(x => x.GradeLevel)
                    .ThenBy(x => x.PositionTitle)
                    .ThenBy(x => x.FullName)
                    .ToListAsync(ct);
                var highestActiveGrade = allActiveSupervisors.Count > 0
                    ? allActiveSupervisors.Max(x => x.GradeLevel)
                    : 0;

                var supervisorList = allActiveSupervisors
                    .Where(x => EmployeeLifecycleService.IsEligibleSupervisorGrade(x.GradeLevel, currentGradeLevel, highestActiveGrade)
                        && (!targetReportPosId.HasValue || x.PositionId == targetReportPosId.Value))
                    .ToList();

                if (targetReportPosId.HasValue && supervisorList.Count == 0)
                {
                    supervisorList = allActiveSupervisors
                        .Where(x => EmployeeLifecycleService.IsEligibleSupervisorGrade(x.GradeLevel, currentGradeLevel, highestActiveGrade))
                        .ToList();
                }

                SupervisorGroups = supervisorList
                    .GroupBy(x => new { x.PositionId, x.PositionTitle, x.GradeName, x.GradeLevel })
                    .Select(grp => new SupervisorPositionGroup(
                        grp.Key.PositionId,
                        grp.Key.PositionTitle,
                        grp.Key.GradeName,
                        grp.Key.GradeLevel,
                        grp.Select(x => new SupervisorOption(x.Id, $"{x.EmployeeNo} · {x.FullName}", x.GradeLevel, x.GradeName)).ToList()
                    ))
                    .ToList();

                var statutory = await db.Set<ApplicantStatutoryInfo>().AsNoTracking()
                    .SingleOrDefaultAsync(s => s.ApplicationId == applicationId && s.DeletedAt == null, ct);
                var emergencies = await db.Set<ApplicantEmergencyContact>().AsNoTracking()
                    .Where(e => e.ApplicationId == applicationId && e.DeletedAt == null)
                    .OrderByDescending(e => e.IsPrimary)
                    .ToListAsync(ct);
                var deps = await db.Set<ApplicantDependent>().AsNoTracking()
                    .Where(d => d.ApplicationId == applicationId && d.DeletedAt == null)
                    .ToListAsync(ct);

                var isSubmitted = (statutory != null && statutory.PrehireSubmittedAt != null)
                    || (personal != null && (personal.EncryptedNricOrPassport != null || personal.EncryptedPassportNo != null) && personal.DateOfBirth.HasValue);

                string? decryptedId = null;
                string? decryptedPassport = null;
                string? decryptedBank = null;
                string? decryptedEpf = null;
                string? decryptedSocso = null;
                string? decryptedTax = null;

                if (personal?.EncryptedNricOrPassport != null)
                {
                    try {
                        var plain = protection.CreateProtector("HRMS.PersonalData.v1").Unprotect(personal.EncryptedNricOrPassport);
                        decryptedId = System.Text.Encoding.UTF8.GetString(plain);
                    } catch { }
                }
                if (personal?.EncryptedPassportNo != null)
                {
                    try {
                        var plain = protection.CreateProtector("HRMS.PersonalData.v1").Unprotect(personal.EncryptedPassportNo);
                        decryptedPassport = System.Text.Encoding.UTF8.GetString(plain);
                    } catch { }
                }
                if (statutory?.EncryptedBankAccountNo != null)
                {
                    try {
                        var plain = protection.CreateProtector("HRMS.PersonalData.v1").Unprotect(statutory.EncryptedBankAccountNo);
                        decryptedBank = System.Text.Encoding.UTF8.GetString(plain);
                    } catch { }
                }
                if (statutory?.EncryptedEpfNo != null)
                {
                    try {
                        var plain = protection.CreateProtector("HRMS.PersonalData.v1").Unprotect(statutory.EncryptedEpfNo);
                        decryptedEpf = System.Text.Encoding.UTF8.GetString(plain);
                    } catch { }
                }
                if (statutory?.EncryptedSocsoNo != null)
                {
                    try {
                        var plain = protection.CreateProtector("HRMS.PersonalData.v1").Unprotect(statutory.EncryptedSocsoNo);
                        decryptedSocso = System.Text.Encoding.UTF8.GetString(plain);
                    } catch { }
                }
                if (statutory?.EncryptedIncomeTaxNo != null)
                {
                    try {
                        var plain = protection.CreateProtector("HRMS.PersonalData.v1").Unprotect(statutory.EncryptedIncomeTaxNo);
                        decryptedTax = System.Text.Encoding.UTF8.GetString(plain);
                    } catch { }
                }

                var bankName = statutory?.BankId != null
                    ? await db.ReferenceValues.AsNoTracking().Where(r => r.Id == statutory.BankId.Value).Select(r => r.ValueName).FirstOrDefaultAsync(ct)
                    : null;
                var taxResidencyName = statutory?.TaxResidencyId != null
                    ? await db.ReferenceValues.AsNoTracking().Where(r => r.Id == statutory.TaxResidencyId.Value).Select(r => r.ValueName).FirstOrDefaultAsync(ct)
                    : null;

                var genderName = personal?.GenderId != null ? await db.ReferenceValues.AsNoTracking().Where(r => r.Id == personal.GenderId.Value).Select(r => r.ValueName).FirstOrDefaultAsync(ct) : null;
                var raceName = personal?.RaceId != null ? await db.ReferenceValues.AsNoTracking().Where(r => r.Id == personal.RaceId.Value).Select(r => r.ValueName).FirstOrDefaultAsync(ct) : null;
                var religionName = personal?.ReligionId != null ? await db.ReferenceValues.AsNoTracking().Where(r => r.Id == personal.ReligionId.Value).Select(r => r.ValueName).FirstOrDefaultAsync(ct) : null;
                var nationalityName = personal?.NationalityId != null ? await db.ReferenceValues.AsNoTracking().Where(r => r.Id == personal.NationalityId.Value).Select(r => r.ValueName).FirstOrDefaultAsync(ct) : null;
                var maritalName = personal?.MaritalStatusId != null ? await db.ReferenceValues.AsNoTracking().Where(r => r.Id == personal.MaritalStatusId.Value).Select(r => r.ValueName).FirstOrDefaultAsync(ct) : null;

                var fullBankNo = !string.IsNullOrWhiteSpace(decryptedBank)
                    ? decryptedBank
                    : (!string.IsNullOrWhiteSpace(statutory?.BankAccountNoLast4) ? statutory.BankAccountNoLast4 : "—");

                var depList = new List<PreHireDependant>();
                foreach (var d in deps)
                {
                    string? depIc = null;
                    if (d.EncryptedIcOrPassport != null)
                    {
                        try {
                            var plain = protection.CreateProtector("HRMS.PersonalData.v1").Unprotect(d.EncryptedIcOrPassport);
                            depIc = System.Text.Encoding.UTF8.GetString(plain);
                        } catch { }
                    }
                    var relName = await db.ReferenceValues.Where(r => r.Id == d.RelationshipId).Select(r => r.ValueName).FirstOrDefaultAsync(ct);
                    depList.Add(new PreHireDependant(d.FullName, relName, d.DateOfBirth, depIc));
                }

                var convertApp = await Apps.SingleOrDefaultAsync(a => a.Id == applicationId, ct);
                ConvertApplicationNo = convertApp?.ApplicationNo;
                ConvertCandidateReview = convertApp != null
                    ? await service.LoadCandidateReviewAsync(convertApp, References, Access.CanViewSensitive || CanConvert, protection, ct)
                    : null;

                PreHireSummary = new CandidatePreHireSummary
                {
                    IsSubmitted = isSubmitted,
                    SubmittedAt = statutory?.PrehireSubmittedAt ?? ConvertCandidateReview?.FillUpForm?.SubmittedAt ?? ConvertCandidateReview?.Submissions.FirstOrDefault()?.SubmittedAt,
                    FullName = personal?.FullName ?? "—",
                    PreferredName = personal?.PreferredName,
                    PersonalEmail = personal?.PersonalEmail,
                    MobileNo = personal?.MobileNo,
                    IdentityNumber = !string.IsNullOrWhiteSpace(decryptedId) ? decryptedId : "—",
                    PassportNumber = !string.IsNullOrWhiteSpace(decryptedPassport) ? decryptedPassport : "—",
                    DateOfBirth = personal?.DateOfBirth,
                    Gender = genderName,
                    Race = raceName,
                    Religion = religionName,
                    Nationality = nationalityName,
                    MaritalStatus = maritalName,
                    Address = personal?.Address,
                    PermanentAddress = personal?.PermanentAddress,
                    BankName = bankName,
                    AccountHolderName = statutory?.AccountHolderName ?? personal?.FullName,
                    BankAccountNo = fullBankNo,
                    BankAccountNoMasked = !string.IsNullOrWhiteSpace(statutory?.BankAccountNoLast4) ? $"•••• •••• •••• {statutory.BankAccountNoLast4}" : (fullBankNo != "—" && fullBankNo.Length >= 4 ? $"•••• •••• •••• {fullBankNo[^4..]}" : (fullBankNo != "—" ? "••••••••" : "—")),
                    EpfNo = decryptedEpf,
                    SocsoNo = decryptedSocso,
                    IncomeTaxNo = decryptedTax,
                    TaxResidency = taxResidencyName,
                    EmergencyContacts = emergencies.Select(e => new PreHireEmergencyContact(e.ContactName, e.Relationship, e.ContactNo, e.Email, e.IsPrimary)).ToList(),
                    Dependants = depList
                };
            }
        }
        if(Section=="candidates-applicants")
        {
            PreHireAllowed=await db.Set<JobOffer>().AnyAsync(o=>o.ApplicationId==id&&o.AcceptedAt!=null&&o.DeletedAt==null,ct);
            History=await db.Set<RecruitmentStatusHistory>().AsNoTracking().Where(h=>h.ApplicationId==id&&h.DeletedAt==null).OrderByDescending(h=>h.CreatedAt).ToListAsync(ct);
            ScreeningAssessments=await db.Set<ApplicationScreeningAssessment>().AsNoTracking().Where(a=>a.ApplicationId==id&&a.DeletedAt==null).OrderByDescending(a=>a.AssessedAt).ToListAsync(ct);
            ScreeningInput.ApplicationId=id;ScreeningInput.RowVersion=Convert.ToBase64String(((JobApplication)entity).RowVersion);
            await LoadDecisionAsync(id,ct);
            if(!Access.CanViewSensitive){Mode=null;return true;}
            var personal=await db.Set<ApplicantPersonalDetail>().AsNoTracking().SingleAsync(p=>p.ApplicationId==id&&p.DeletedAt==null,ct);Copy(personal);
            Documents=await db.Set<ApplicantDocument>().AsNoTracking().Where(d=>d.ApplicationId==id&&d.DeletedAt==null).ToListAsync(ct);
            var statutory=await db.Set<ApplicantStatutoryInfo>().AsNoTracking().SingleOrDefaultAsync(p=>p.ApplicationId==id&&p.DeletedAt==null,ct);if(statutory!=null)Copy(statutory);
            var consent=await db.Set<ApplicantDeclaration>().AsNoTracking().SingleOrDefaultAsync(p=>p.ApplicationId==id&&p.DeletedAt==null,ct);if(consent!=null)Copy(consent);
            Input.Education=await db.Set<ApplicantEducation>().AsNoTracking().Where(e=>e.ApplicationId==id&&e.DeletedAt==null).Select(e=>new EducationInput{Id=e.Id,Institution=e.Institution,EducationLevelId=e.EducationLevelId,FieldOfStudy=e.FieldOfStudy,GradeOrCgpa=e.GradeOrCgpa,StartYear=e.StartYear,EndYear=e.EndYear}).ToListAsync(ct);
            Input.Employment=await db.Set<ApplicantEmploymentHistory>().AsNoTracking().Where(e=>e.ApplicationId==id&&e.DeletedAt==null).Select(e=>new EmploymentInput{Id=e.Id,CompanyName=e.CompanyName,Position=e.Position,StartDate=e.StartDate,EndDate=e.EndDate,LastSalary=e.LastSalary,ReasonForLeaving=e.ReasonForLeaving}).ToListAsync(ct);
            Input.References=await db.Set<ApplicantReference>().AsNoTracking().Where(e=>e.ApplicationId==id&&e.DeletedAt==null).Select(e=>new RefereeInput{Id=e.Id,RefereeName=e.RefereeName,Relationship=e.Relationship,ContactNo=e.ContactNo,Email=e.Email,CompanyName=e.CompanyName,ConsentObtained=e.ConsentObtained}).ToListAsync(ct);
            ExistingFillUpFormId=await db.Set<ApplicantFillUpForm>().Where(f=>f.ApplicationId==id&&f.DeletedAt==null).Select(f=>(long?)f.Id).SingleOrDefaultAsync(ct);
            if(Access.CanViewSensitive)
            {
                try
                {
                    var previewToken=await service.CreateFillUpPreviewTokenForApplicationAsync(id,protection,ct);
                    FillUpPreviewUrl=Url.Page("/Recruitment/Candidate",null,new{token=previewToken},Request.Scheme);
                }
                catch(EmployeeRuleException)
                {
                    FillUpPreviewUrl=null;
                }
            }
        }
        if(Section=="employee-fill-up-forms")
        {
            FillUpForm=(ApplicantFillUpForm)entity;
            var application=await Apps.SingleAsync(a=>a.Id==FillUpForm.ApplicationId,ct);
            var review=await service.LoadCandidateReviewAsync(application,References,Access.CanViewSensitive,protection,ct);
            Input=review.Input;
            Input.Id=id;
            Input.Status=FillUpForm.Status;
            EmergencyContacts=review.EmergencyContacts;
            Documents=review.Documents;
            CurrentCvDocumentId=review.CurrentCvDocumentId;
            FillUpSubmissions=review.Submissions;
            History=await db.Set<RecruitmentStatusHistory>().AsNoTracking().Where(h=>h.ApplicationId==application.Id&&h.DeletedAt==null).OrderByDescending(h=>h.CreatedAt).ToListAsync(ct);
            if(review.DecryptionError!=null)ModelState.AddModelError("",review.DecryptionError);
            FillUpInvitationExpiry=await db.Set<ApplicationInvitation>().Where(i=>i.Id==FillUpForm.LatestInvitationId&&i.DeletedAt==null).Select(i=>(DateTimeOffset?)i.ExpiresAt).SingleOrDefaultAsync(ct);
            FillUpRecruiter=await db.Users.Where(u=>u.Id==FillUpForm.AssignedRecruiterUserId&&u.DeletedAt==null).Select(u=>u.Email).SingleOrDefaultAsync(ct);
            var delivery=await db.Set<RecruitmentEmail>().AsNoTracking().Where(m=>m.ApplicationId==application.Id&&m.TemplateCode=="FILLUP"&&m.DeletedAt==null)
                .OrderByDescending(m=>m.Id).Select(m=>new{m.Status,m.LastError,m.SentAt}).FirstOrDefaultAsync(ct);
            if(delivery!=null){FillUpEmailStatus=delivery.Status;FillUpEmailError=delivery.LastError;FillUpEmailSentAt=delivery.SentAt;}
            FillUpAction.FormId=id;FillUpAction.RowVersion=Convert.ToBase64String(FillUpForm.RowVersion);
            try
            {
                var previewToken=await service.CreateFillUpPreviewTokenAsync(FillUpForm.Id,protection,ct);
                FillUpPreviewUrl=Url.Page("/Recruitment/Candidate",null,new{token=previewToken},Request.Scheme);
            }
            catch(EmployeeRuleException)
            {
                FillUpPreviewUrl=null;
            }
        }
        Input.Id=id;
        Input.RowVersion=Convert.ToBase64String((byte[])entity.GetType().GetProperty("RowVersion")!.GetValue(entity)!);
        if(entity is JobVacancy vacancy)
        {
            VacancyDetailsLocked = vacancy.RequisitionId.HasValue && await service.CombinedRequisitionReadyAsync(ct)
                && await db.Set<RequisitionVacancyDraft>().AnyAsync(d => d.RequisitionId == vacancy.RequisitionId && d.CompanyId == _company, ct);
            if (!CanViewSalary) Input.SalaryMinimum = Input.SalaryMaximum = null;
            Input.VacancyBranchId=vacancy.BranchId;Input.VacancyEmploymentTypeId=vacancy.EmploymentTypeId;
            Input.PublicSlug=vacancy.PublicSlug;
            Input.PublicSummary=vacancy.PublicSummary;
            Input.PublicBenefits=vacancy.PublicBenefits;
            Input.ShowSalaryOnCareerPage=vacancy.ShowSalaryOnCareerPage;
            CompanyToday=await companyTime.GetTodayAsync(ct);
            VacancyPostings=await db.Set<JobPosting>().AsNoTracking().Where(p=>p.VacancyId==vacancy.Id&&p.DeletedAt==null).OrderByDescending(p=>p.PostedDate).ToListAsync(ct);
            if(vacancy.RequisitionId.HasValue&&!Requisitions.Any(r=>r.Id==vacancy.RequisitionId))
            {
                var request=await(from r in db.Set<JobRequisition>()
                    join p in db.Positions on r.PositionId equals p.Id
                    join d in db.Departments on p.DepartmentId equals d.Id
                    join g in db.CompanyJobGrades on new { Company = _company, Grade = p.JobGradeId } equals new { Company = g.CompanyId, Grade = g.JobGradeId } into grs
                    from g in grs.Where(x => x.DeletedAt == null).DefaultIfEmpty()
                    where r.Id==vacancy.RequisitionId&&r.CompanyId==_company select new{r,p.PositionTitle,d.DepartmentName,MinSalary=g!=null?(decimal?)g.MinimumSalary:null,MaxSalary=g!=null?(decimal?)g.MaximumSalary:null}).SingleAsync(ct);
                Requisitions.Add(new(request.r.Id,request.r.RequisitionNo,request.r.PositionId??0,request.PositionTitle,request.DepartmentName,request.r.Headcount,0,0,request.r.TargetStartDate,request.r.RequestedByEmployeeId,request.MinSalary,request.MaxSalary));
            }
            if(vacancy.RequisitionId.HasValue)await LoadVacancySummaryAsync(vacancy.RequisitionId.Value,vacancy.Id,ct);
            else if(vacancy.PositionId > 0)
            {
                var grade=await(from p in db.Positions join g in db.CompanyJobGrades on p.JobGradeId equals g.JobGradeId where p.Id==vacancy.PositionId&&g.CompanyId==_company&&g.DeletedAt==null select new{Min=(decimal?)g.MinimumSalary,Max=(decimal?)g.MaximumSalary}).FirstOrDefaultAsync(ct);
                if(grade!=null){SelectedGradeMinSalary=grade.Min;SelectedGradeMaxSalary=grade.Max;}
            }
            ActivePostingCount=VacancyPostings.Count(p=>p.Status=="ACTIVE"&&(p.ExpiryDate==null||p.ExpiryDate>=CompanyToday));
            if(Input.Status=="OPEN")
            {
                try{var token=await service.CreatePublicVacancyTokenAsync(vacancy.Id,protection,ct);PublicApplicationUrl=Url.Page("/Recruitment/Apply",null,new{token},Request.Scheme);
                    var preview=await service.CreatePublicVacancyPreviewTokenAsync(vacancy.Id,protection,ct);PublicApplicationPreviewUrl=Url.Page("/Recruitment/Apply",null,new{token=preview},Request.Scheme);}
                catch(EmployeeRuleException){PublicApplicationUrl=null;}
            }
        }
        if(entity is ApplicationInterview interview)
        {
            var participants=await db.Set<ApplicationInterviewer>().Where(p=>p.InterviewId==id).ToListAsync(ct);
            Input.InterviewerIds=participants.Where(p=>p.InterviewerEmployeeId.HasValue).Select(p=>p.InterviewerEmployeeId!.Value).ToList();
            Input.LeadInterviewerId=participants.FirstOrDefault(p=>p.IsLeadInterviewer)?.InterviewerEmployeeId;
            var zone=await companyTime.GetTimeZoneAsync(ct);
            Input.ScheduledStart=TimeZoneInfo.ConvertTime(interview.ScheduledStart,zone);Input.ScheduledEnd=TimeZoneInfo.ConvertTime(interview.ScheduledEnd,zone);
            await LoadDecisionAsync(interview.ApplicationId,ct);
        }
        if(Section=="candidates-applicants")PreHireAllowed=await db.Set<JobOffer>().AnyAsync(o=>o.ApplicationId==id&&o.AcceptedAt!=null&&o.DeletedAt==null,ct);
        return true;
    }

    private async Task LoadVacancySummaryAsync(long requisitionId,long? currentVacancyId,CancellationToken ct)
    {
        var request=await(from r in db.Set<JobRequisition>().AsNoTracking()
            join p in db.Positions.AsNoTracking() on r.PositionId equals p.Id
            join d in db.Departments.AsNoTracking() on p.DepartmentId equals d.Id
            join g in db.CompanyJobGrades.AsNoTracking() on new { Company = _company, Grade = p.JobGradeId } equals new { Company = g.CompanyId, Grade = g.JobGradeId } into grs
            from g in grs.Where(x => x.DeletedAt == null).DefaultIfEmpty()
            where r.Id==requisitionId&&r.CompanyId==_company&&r.DeletedAt==null select new{r,d.DepartmentName,MinSalary=g!=null?(decimal?)g.MinimumSalary:null,MaxSalary=g!=null?(decimal?)g.MaximumSalary:null}).SingleAsync(ct);
        ApprovedHeadcount=request.r.Headcount;
        AllocatedHeadcount=await db.Set<JobVacancy>().Where(v=>v.RequisitionId==requisitionId&&v.DeletedAt==null&&v.Id!=currentVacancyId
            &&!db.ReferenceValues.Any(s=>s.Id==v.StatusId&&s.ValueCode=="CANCELLED")).SumAsync(v=>(int?)v.Openings,ct)??0;
        RemainingHeadcount=Math.Max(0,ApprovedHeadcount-AllocatedHeadcount);
        SelectedDepartmentName=request.DepartmentName;
        SelectedGradeMinSalary=request.MinSalary;
        SelectedGradeMaxSalary=request.MaxSalary;
    }

    private async Task LoadInterviewerEmployeesAsync(CancellationToken ct)
    {
        var activeEmployees=await(from e in db.Employees.AsNoTracking()
            join p in db.Positions.AsNoTracking() on e.PositionId equals p.Id into poss from p in poss.DefaultIfEmpty()
            where e.CompanyId==_company&&e.IsActive&&e.DeletedAt==null
            orderby p!=null?p.PositionTitle:"",e.FullName
            select new {
                e.Id,
                e.EmployeeNo,
                FullName=e.FullName??"Employee",
                PositionId=p!=null?p.Id:0L,
                PositionTitle=p!=null&&!string.IsNullOrWhiteSpace(p.PositionTitle)?p.PositionTitle:"Unassigned Position"
            }).ToListAsync(ct);
        Employees=activeEmployees.Select(e=>new Choice(e.Id,e.EmployeeNo+" · "+e.FullName)).ToList();
        InterviewerEmployees=activeEmployees.Select(e=>new InterviewerEmployeeItem(e.Id,e.EmployeeNo+" · "+e.FullName,e.PositionId,e.PositionTitle)).ToList();
        InterviewerPositions=InterviewerEmployees
            .GroupBy(e=>new{e.PositionId,e.PositionTitle})
            .OrderBy(g=>g.Key.PositionId==0?1:0)
            .ThenBy(g=>g.Key.PositionTitle)
            .Select(g=>new Choice(g.Key.PositionId,g.Key.PositionTitle))
            .ToList();
    }

    private async Task LoadDecisionAsync(long applicationId,CancellationToken ct)
    {
        if(!Access.CanApprove||!Access.CanViewSensitive)return;
        var application=await Apps.SingleOrDefaultAsync(a=>a.Id==applicationId,ct);
        if(application==null||References.FirstOrDefault(r=>r.Id==application.StatusId)?.ValueCode!="INTERVIEW")return;
        ShowDecisionPanel=true;
        DecisionInput.ApplicationId=application.Id;
        DecisionInput.RowVersion=Convert.ToBase64String(application.RowVersion);
        var interview=await db.Set<ApplicationInterview>().AsNoTracking()
            .Where(i=>i.ApplicationId==application.Id&&i.DeletedAt==null)
            .OrderByDescending(i=>i.RoundNo).ThenByDescending(i=>i.Id).FirstOrDefaultAsync(ct);
        if(interview==null){DecisionReadiness=Loc.T("Schedule an interview before recording a hiring decision.");return;}
        DecisionFeedback=await service.VisibleInterviewFeedbackAsync(interview,ct);
        var interviewStatus=References.FirstOrDefault(r=>r.Id==interview.StatusId)?.ValueCode;
        var allResolved=await service.AllInterviewEvaluationsResolvedAsync(interview.Id,ct);
        var readyForDecision=interviewStatus=="COMPLETED"||(interviewStatus is "SCHEDULED" or "RESCHEDULED"&&interview.ScheduledStart<=DateTimeOffset.UtcNow&&allResolved&&interview.EvaluationsReleasedAt!=null);
        if(!readyForDecision&&interviewStatus!="COMPLETED")DecisionReadiness=Loc.T("Complete the latest interview, resolve required evaluations and release the round before deciding.");
        else if(!allResolved||interview.EvaluationsReleasedAt==null)DecisionReadiness=Loc.T("Open Interviews to resolve required evaluations and release the round before deciding.");
        else if(interview.FeedbackLockedAt!=null||interview.OnHoldAt!=null)DecisionReadiness=Loc.T("Open Interviews to review the recorded decision or resume a hold.");
        else {CanRecordDecision=await service.CanReviewInterviewAsync(interview,ct);DecisionReadiness=Loc.T("All required interview feedback is resolved and released.");}
    }

    private async Task LoadJobOffersWorkflowSetupAsync(CancellationToken ct)
    {
        OfferWorkflows = await db.Set<ApprovalWorkflowDefinition>().AsNoTracking()
            .Where(w => w.CompanyId == _company && w.ProcessCode == RecruitmentService.JobOfferProcessCode && w.DeletedAt == null)
            .OrderByDescending(w => w.IsActive)
            .ThenByDescending(w => w.VersionNo)
            .ToListAsync(ct);

        var activeWf = OfferWorkflows.FirstOrDefault(w => w.IsActive) ?? OfferWorkflows.FirstOrDefault();
        if (activeWf != null)
        {
            ActiveOfferWorkflowSteps = await db.Set<ApprovalWorkflowStep>().AsNoTracking()
                .Where(s => s.WorkflowDefinitionId == activeWf.Id && s.DeletedAt == null)
                .OrderBy(s => s.StepOrder)
                .ToListAsync(ct);

            if (OfferWorkflowInput.Steps.Count == 0)
            {
                OfferWorkflowInput.Id = activeWf.Id;
                OfferWorkflowInput.WorkflowName = activeWf.WorkflowName;
                OfferWorkflowInput.IsActive = activeWf.IsActive;
                OfferWorkflowInput.EffectiveFrom = activeWf.EffectiveFrom;
                OfferWorkflowInput.EffectiveTo = activeWf.EffectiveTo;
                OfferWorkflowInput.Steps = ActiveOfferWorkflowSteps.Select(s => new OfferWorkflowStepInput
                {
                    StepOrder = s.StepOrder,
                    StepName = s.StepName,
                    ApproverSelectionMethod = s.ApproverSelectionMethod,
                    ApproverUserId = s.ApproverUserId,
                    ApproverRoleCode = s.ApproverRoleCode,
                    IsRequired = s.IsRequired,
                    MinSalaryThreshold = null
                }).ToList();
            }
        }
        if (OfferWorkflowInput.Steps.Count == 0)
        {
            OfferWorkflowInput.Steps =
            [
                new OfferWorkflowStepInput { StepOrder = 1, StepName = "HR / Department Approval", ApproverSelectionMethod = "ROLE", ApproverRoleCode = "HR_MANAGER", IsRequired = true },
                new OfferWorkflowStepInput { StepOrder = 2, StepName = "Executive / Director Approval", ApproverSelectionMethod = "ROLE", ApproverRoleCode = "SUPER_ADMIN", IsRequired = false }
            ];
        }

        EligibleOfferApproverUsers = (await service.ResolveEligibleApproversAsync(_company, "ROLE", null, "ANY_APPROVER", [], ct)).ToList();
    }

    private async Task LoadJobOffersContextAsync(CancellationToken ct)
    {
        var offerCandidateIds = Applications.Select(a => a.Id).ToArray();
        OfferCandidates = [];
        foreach (var appId in offerCandidateIds)
        {
            var summary = await service.GetOfferContextSummaryAsync(appId, null, ct);
            if (summary != null)
            {
                OfferCandidates.Add(new OfferCandidateOption(
                    summary.ApplicationId,
                    summary.ApplicationNo,
                    summary.CandidateName,
                    summary.PositionId,
                    summary.PositionTitle,
                    summary.DepartmentName,
                    summary.CompanyName,
                    summary.EmploymentTypeId,
                    summary.EmploymentTypeName,
                    summary.BranchName,
                    summary.HiringManagerName,
                    summary.ExpectedSalary,
                    summary.GradeMinSalary,
                    summary.GradeMaxSalary));
            }
        }
        if (Input.ApplicationId > 0 && OfferContext == null)
        {
            OfferContext = await service.GetOfferContextSummaryAsync(Input.ApplicationId, Input.PositionId > 0 ? Input.PositionId : null, ct);
            if (OfferContext != null) SelectedDepartmentName = OfferContext.DepartmentName;
        }
    }
}
