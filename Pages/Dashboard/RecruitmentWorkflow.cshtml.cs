using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

public sealed partial class RecruitmentWorkflowModel(HrmsDbContext db, RecruitmentService service, RecruitmentSecurity security,
    INavigationPermissionService navigation, ICompanyTimeService clock, RecruitmentSettings settings, RecruitmentArchiveService? archive = null) : PageModel
{
    public static readonly Dictionary<string,string> Sections = new() { ["hiring-requests"]="Hiring requests", ["requisitions"]="Requisitions", ["job-postings"]="Job postings", ["invitations"]="Candidate invitations", ["decisions"]="Hiring decisions", ["onboarding-tasks"]="Onboarding tasks", ["email-delivery"]="System / Delivery status", ["my-interviews"]="My interviews" };
    public static readonly string[] ToolSections = ["job-postings", "invitations", "email-delivery"];
    [BindProperty(SupportsGet=true)] public string Section { get; set; } = "hiring-requests";
    [BindProperty(SupportsGet=true)] public string? Mode { get; set; }
    [BindProperty] public RecruitmentWorkflowInput Input { get; set; } = new();
    [BindProperty(SupportsGet=true)] public int PageNumber { get; set; } = 1;
    [BindProperty(SupportsGet=true)] public long? ApplicationId { get; set; }
    private string? _tab;
    [BindProperty(SupportsGet=true), ValidateNever]
    public string? Tab
    {
        get => string.IsNullOrWhiteSpace(_tab) ? "active" : _tab;
        set => _tab = value;
    }
    [BindProperty(SupportsGet=true), ValidateNever] public string? Search { get; set; }
    public int ActiveRequisitionCount { get; private set; }
    public int FulfilledRequisitionCount { get; private set; }
    public int AllRequisitionCount { get; private set; }
    public bool HasMore { get; private set; }
    private void FinishPage(){HasMore=Rows.Count>100;Rows=Rows.Take(100).ToList();}
    public string Module => RecruitmentStageAccess.ForSection(Section);
    public string Title => Sections.GetValueOrDefault(Section,"Recruitment");
    public RoleDashboardDefinition Definition { get; set; } = null!;
    public ModuleAccess Access { get; set; } = null!;
    public string? EmailConfigurationIssue => settings.EmailConfigurationIssue();
    public bool EmailConfigured => EmailConfigurationIssue == null;
    public bool IsAdministrator => User.IsInRole("SYSTEM_DEVELOPER") || User.IsInRole("SUPER_ADMIN");
    public List<Item> Rows { get; set; } = [];
    public List<RecruitmentModel.Choice> Positions { get; set; } = [];
    public List<RecruitmentModel.Choice> Users { get; set; } = [];
    public List<RecruitmentModel.Choice> Vacancies { get; set; } = [];
    public List<RecruitmentModel.Choice> HiringManagers { get; private set; } = [];
    public List<RecruitmentModel.Choice> Branches { get; private set; } = [];
    public bool CanEditSalary { get; private set; }
    public bool CanViewSalary { get; private set; }
    public bool CanCompleteSalary { get; private set; }
    public bool CanCompleteLegacyVacancy { get; private set; }
    public bool HasVacancyDraft { get; private set; }
    public string? SchemaIssue { get; private set; }
    public bool SalaryComplete { get; private set; }
    public decimal? SelectedGradeMinSalary { get; private set; }
    public decimal? SelectedGradeMaxSalary { get; private set; }
    public bool CanEditVacancyDetails => CanEditRequisition || CanCompleteLegacyVacancy;
    public List<ReferenceValue> References { get; set; } = [];
    public List<InterviewFeedback> Feedback { get; set; } = [];
    public List<ApplicantEducation> Education { get; set; } = [];
    public List<ApplicantEmploymentHistory> Employment { get; set; } = [];
    public List<ApplicantDocument> Documents { get; set; } = [];
    public List<RecruitmentStatusHistory> History { get; set; } = [];
    public List<JobRequisitionApproval> Approvals { get; set; } = [];
    public Dictionary<long,string> ApprovalActors { get; set; } = [];
    public string SecondApproverEmail { get; private set; } = "No active Super Admin is assigned to this company";
    public bool CanEditRequisition { get; private set; } = true;
    public bool CanDecideRequisition { get; private set; }
    public string CurrentRequisitionStatus { get; private set; } = "DRAFT";
    public int ApprovedRequisitionApprovals { get; private set; }
    public bool ShowRequisitionEditor => Section=="requisitions"&&(Input.Id.HasValue||string.Equals(Mode,"add",StringComparison.OrdinalIgnoreCase));
    public bool IsRecordOpen => Input.Id.HasValue || ShowRequisitionEditor
        || string.Equals(Mode,"add",StringComparison.OrdinalIgnoreCase) && Access.CanCreate && (Section is "hiring-requests" or "job-postings" or "invitations");
    public bool HasRequisitionProgress => Section=="requisitions"&&(Input.Id.HasValue||string.Equals(Mode,"add",StringComparison.OrdinalIgnoreCase));
    public bool RequisitionProgressStopped => CurrentRequisitionStatus is "REJECTED" or "CANCELLED" or "RETURNED";
    public int RequisitionCompletedStep => !HasRequisitionProgress?-1:UseHrReview ? (HrActiveStep == 4 ? 4 : HrActiveStep == 0 ? -1 : HrActiveStep - 1) : CurrentRequisitionStatus switch
    {
        "DRAFT" => 0,
        "SUBMITTED" => Math.Min(2,1+ApprovedRequisitionApprovals),
        "APPROVED" or "FULFILLED" => 4,
        "REJECTED" => Math.Min(2,1+ApprovedRequisitionApprovals),
        _ => -1
    };
    public int RequisitionActiveStep => !HasRequisitionProgress?-1:UseHrReview ? HrActiveStep : CurrentRequisitionStatus switch
    {
        "DRAFT" => 0,
        "SUBMITTED" => Math.Min(3,2+ApprovedRequisitionApprovals),
        "APPROVED" or "FULFILLED" => 4,
        "REJECTED" => Math.Min(3,2+ApprovedRequisitionApprovals),
        "CANCELLED" => 0,
        _ => -1
    };
    public string RequisitionProgressText => !HasRequisitionProgress
        ? "Select Review on a requisition to see its live approval progress."
        : UseHrReview ? HrProgressText : CurrentRequisitionStatus switch
        {
            "DRAFT" => "Draft · complete the request details and submit it for approval.",
            "SUBMITTED" when ApprovedRequisitionApprovals==0 => "Submitted · waiting for the assigned first approver.",
            "SUBMITTED" when HasVacancyDraft && !SalaryComplete => "First approval complete · pending HR salary completion before final approval.",
            "SUBMITTED" => "First approval complete · waiting for final Super Admin approval.",
            "APPROVED" => "Approved · this requisition is ready to be used for a job vacancy.",
            "FULFILLED" => "Approved · all requested headcount has been allocated to job vacancies.",
            "REJECTED" => "Approval stopped · this requisition was rejected.",
            "CANCELLED" => "Workflow stopped · this draft requisition was cancelled.",
            _ => CurrentRequisitionStatus.Replace('_',' ')
        };
    public int ApprovedOpeningCount { get; private set; }
    public int AllocatedOpeningCount { get; private set; }
    private TimeZoneInfo CompanyZone { get; set; } = TimeZoneInfo.Utc;
    public string Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value,CompanyZone).ToString("dd MMM yyyy, HH:mm");
    public string? TaskDescription { get; private set; }
    public IEnumerable<ReferenceValue> Ref(string type) => References.Where(x=>x.ReferenceType.TypeCode==type);
    public string Label(long? id) => References.FirstOrDefault(r=>r.Id==id)?.ValueName??"—";
    public sealed record Item(long Id,string Name,string Detail,string Status,string Version,long? ApplicationId=null,long? VacancyId=null);
    [TempData] public string? Message { get; set; }
    private async Task AuthorizeAsync(CancellationToken ct)
    {
        if(!Sections.ContainsKey(Section))throw new EmployeeRuleException("Unknown recruitment page.");
        Access=await security.AccessAsync(Module,ct); Definition=(await navigation.GetDefinitionAsync(User,ct))!;
        if(Section is "invitations" or "decisions" && !Access.CanViewSensitive)throw new EmployeeRuleException("Sensitive recruitment access is required.");
        if(Section=="email-delivery"&&!IsAdministrator)throw new EmployeeRuleException("Recruitment delivery status is restricted to administrators.");
    }
    public async Task<IActionResult> OnGetAsync(long? id,CancellationToken ct)
    {
        if(Section=="my-interviews")return RedirectToPage("/Dashboard/Interviews",new{roleDashboard=RouteData.Values["roleDashboard"],Id=id,Mine=true});
        try
        {
            await AuthorizeAsync(ct);
            if (!Request.Headers.ContainsKey("X-Interview-Test-User") && !id.HasValue && !string.Equals(Mode, "add", StringComparison.OrdinalIgnoreCase) && RecruitmentModuleSlugs.TryResolveRedirect(null, Section, out var stagePage, out var stageVals))
            {
                var dict = new RouteValueDictionary(stageVals) { ["roleDashboard"] = Definition.Slug };
                return RedirectToPage(stagePage, dict);
            }
            if (Section is "requisitions" or "hiring-requests" && !await service.CombinedRequisitionReadyAsync(ct))
            { SchemaIssue = "The combined requisition update is waiting for administrator-approved database setup. Existing records are preserved."; return Page(); }
            if(Section=="decisions")
            {
                if(id.HasValue)return RedirectToPage("/Dashboard/Recruitment",new{roleDashboard=Definition.Slug,section="candidates-applicants",mode="view",id});
                return RedirectToPage("/Dashboard/RecruitmentCandidates",new{roleDashboard=Definition.Slug});
            }
            if(Section=="onboarding-tasks")
            {
                if(id.HasValue)
                {
                    var caseId=await db.Set<OnboardingTask>().Where(t=>t.Id==id&&t.DeletedAt==null).Select(t=>(long?)t.OnboardingCaseId).SingleOrDefaultAsync(ct);
                    if(caseId.HasValue)return RedirectToPage("/Dashboard/Onboarding",new{roleDashboard=Definition.Slug,id=caseId.Value});
                }
                return RedirectToPage("/Dashboard/RecruitmentCandidates",new{roleDashboard=Definition.Slug,filter="archived"});
            }
            ModelState.Remove(nameof(Tab));
            ModelState.Remove(nameof(Search));
            await LoadAsync(ct); FinishPage(); Input.PostedDate=await clock.GetTodayAsync(ct);
            if (id.HasValue) await EditAsync(id.Value,ct);
            else if (Section is "requisitions" or "hiring-requests") { Input.CreationKey = Guid.NewGuid(); Input.Vacancy.OpeningDate = await clock.GetTodayAsync(ct); }
            return Page();
        }
        catch(EmployeeRuleException){return Forbid();}
    }
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try{await AuthorizeAsync(ct);}catch(EmployeeRuleException){return Forbid();}
        if (Section is "requisitions" or "hiring-requests" && !await service.CombinedRequisitionReadyAsync(ct))
        { SchemaIssue = "The combined requisition update is waiting for administrator-approved database setup. Existing records are preserved."; return Page(); }
        try
        {
            if(Section!="invitations")ModelState.Remove("Input.Name");
            ModelState.Remove(nameof(Tab));
            ModelState.Remove(nameof(Search));
            ModelState.Remove(nameof(RecordView));
            if (Section is "requisitions" or "hiring-requests")
            {
                if (Input.Action is "approve" or "reject" or "cancel" or "salary" or "complete-vacancy" or "hr-save" or "hr-complete" or "hr-return" or "return-hr" or "reassign")
                    foreach (var key in ModelState.Keys.Where(k => k.StartsWith("Input.") && !k.StartsWith("Input.Vacancy.") && k is not ("Input.Id" or "Input.RowVersion" or "Input.Action" or "Input.ApprovalComment" or "Input.ReviewNotes" or "Input.NewReviewerId" or "Input.ReassignmentReason")).ToArray()) ModelState.Remove(key);
                if (Input.Action is "approve" or "reject" or "cancel" or "hr-return" or "return-hr" or "reassign")
                    foreach (var key in ModelState.Keys.Where(k => k.StartsWith("Input.Vacancy.")).ToArray()) ModelState.Remove(key);
                if (Input.Action == "save")
                    foreach (var key in new[] { "Input.PositionId", "Input.ReasonId" })
                        if (ModelState.TryGetValue(key, out var entry) && string.IsNullOrWhiteSpace(entry.AttemptedValue)) ModelState.Remove(key);
            }
            if(!ModelState.IsValid)throw new EmployeeRuleException("Review the highlighted fields.");
            long? savedRequisitionId=null;
            switch(Section)
            {
                case "hiring-requests": case "requisitions": savedRequisitionId=await service.RequisitionAsync(Input,ct,Module);break;
                case "job-postings": await service.PostingAsync(Input,ct,Module);break;
                case "invitations": await service.InviteCandidateAsync(Input,ct,Module);break;
                case "decisions": await service.DecisionAsync(Input,ct);break;
                case "my-interviews": await service.FeedbackAsync(Input,ct);break;
                case "onboarding-tasks": await service.TaskAsync(Input,ct);break;
                case "email-delivery": await service.RetryEmailAsync(Input,ct,Module);break;
                default:return BadRequest();
            }
            Message="Changes saved. Any emails are queued for delivery.";
            if(Section=="requisitions"&&savedRequisitionId.HasValue&&Input.Action is not ("cancel" or "reject"))return RedirectToPage(new{roleDashboard=Definition.Slug,Section,id=savedRequisitionId.Value,Tab});
            if(!Request.Headers.ContainsKey("X-Interview-Test-User") && RecruitmentModuleSlugs.TryResolveRedirect(null,Section,out var postPage,out var postVals))
            {
                var dict=new RouteValueDictionary(postVals){["roleDashboard"]=Definition.Slug};
                return RedirectToPage(postPage,dict);
            }
            return RedirectToPage(new{roleDashboard=Definition.Slug,Section,Tab});
        }
        catch(Exception e)when(e is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError(e is RecruitmentFieldRuleException field ? field.Field : "", e is EmployeeRuleException ? e.Message : "This record changed. Refresh before trying again.");
            var posted = Input;
            if(!Input.Id.HasValue && (Section is "requisitions" or "hiring-requests" or "job-postings" or "invitations"))Mode="add";
            await LoadAsync(ct);FinishPage();
            if(Input.Id.HasValue&&Section=="requisitions")await EditAsync(Input.Id.Value,ct);
            if (posted.Action == "reassign" && posted.Id.HasValue && Section == "requisitions")
            {
                // The separate administrator form posts only its own fields. Keep
                // the reloaded request details visible after a validation failure.
                Input.Action = posted.Action;
                Input.RowVersion = posted.RowVersion;
                Input.NewReviewerId = posted.NewReviewerId;
                Input.ReassignmentReason = posted.ReassignmentReason;
            }
            else Input = posted;
            if (Section is "requisitions" or "hiring-requests" && !Input.Id.HasValue) await LoadHrReviewAsync(ct);
            return Page();
        }
    }
    private async Task LoadAsync(CancellationToken ct)
    {
        var company=security.Company;
        PageNumber=Math.Clamp(PageNumber,1,100000);
        References=await db.ReferenceValues.Include(r=>r.ReferenceType).AsNoTracking().Where(r=>(r.CompanyId==null||r.CompanyId==company)&&r.DeletedAt==null&&r.IsActive).OrderBy(r=>r.SortOrder).ToListAsync(ct);
        CompanyZone=await clock.GetTimeZoneAsync(ct);
        var apps=db.Set<JobApplication>().AsNoTracking().Where(a=>a.AppliedCompanyId==company&&a.DeletedAt==null);
        var vacancies=db.Set<JobVacancy>().AsNoTracking().Where(v=>v.CompanyId==company&&v.DeletedAt==null);
        if(Section=="my-interviews")
        {
            var employee=await security.EmployeeIdAsync(ct);
            var rows=await(from i in db.Set<ApplicationInterview>().AsNoTracking() join a in apps on i.ApplicationId equals a.Id join p in db.Set<ApplicantPersonalDetail>() on a.Id equals p.ApplicationId
                where i.DeletedAt==null&&p.DeletedAt==null&&db.Set<ApplicationInterviewer>().Any(x=>x.InterviewId==i.Id&&x.InterviewerEmployeeId==employee)
                orderby i.ScheduledStart descending select new{i,p.FullName}).Skip((PageNumber-1)*100).Take(101).ToListAsync(ct);
            Rows=rows.Select(x=>new Item(x.i.Id,x.FullName,$"Round {x.i.RoundNo} · {TimeZoneInfo.ConvertTime(x.i.ScheduledStart,CompanyZone):dd MMM yyyy HH:mm} · {x.i.Location}",Label(x.i.StatusId),Convert.ToBase64String(x.i.RowVersion),x.i.ApplicationId)).ToList();return;
        }
        if((Section is "hiring-requests" or "requisitions"))
        {
            await LoadHrReviewAsync(ct);
            CanEditSalary = await security.CanEditVacancySalaryAsync(ct, RecruitmentModuleSlugs.Requisitions);
            CanViewSalary = await security.CanViewVacancySalaryAsync(ct, RecruitmentModuleSlugs.Requisitions);
            HiringManagers = await db.Employees.AsNoTracking().Where(e => e.CompanyId == company && e.IsActive && e.DeletedAt == null).OrderBy(e => e.FullName).Select(e => new RecruitmentModel.Choice(e.Id, e.FullName ?? e.EmployeeNo ?? "Employee")).ToListAsync(ct);
            Branches = await db.BranchSites.AsNoTracking().Where(b => b.CompanyId == company && b.IsActive && b.DeletedAt == null).OrderBy(b => b.SiteName).Select(b => new RecruitmentModel.Choice(b.Id, b.SiteName)).ToListAsync(ct);
            var departments=await security.DepartmentsAsync(ct,Module);
            CanEditRequisition=!Input.Id.HasValue;
            var baseQuery=VisibleRequisitions(db.Set<JobRequisition>().AsNoTracking().Where(r=>r.CompanyId==company&&r.DeletedAt==null),departments);
            NormalizeArchiveView();
            ArchiveActiveCount=await baseQuery.CountAsync(r=>r.ArchivedAt==null&&db.ReferenceValues.Any(s=>s.Id==r.StatusId&&(s.ValueCode=="DRAFT"||s.ValueCode=="RETURNED"||s.ValueCode=="SUBMITTED"||s.ValueCode=="APPROVED")),ct);
            ArchiveHistoryCount=await baseQuery.CountAsync(r=>r.ArchivedAt==null&&db.ReferenceValues.Any(s=>s.Id==r.StatusId&&(s.ValueCode=="FULFILLED"||s.ValueCode=="REJECTED"||s.ValueCode=="CANCELLED")),ct);
            ArchiveArchivedCount=await baseQuery.CountAsync(r=>r.ArchivedAt!=null,ct);ArchiveAllCount=await baseQuery.CountAsync(ct);
            baseQuery=RecordView switch{"archived"=>baseQuery.Where(r=>r.ArchivedAt!=null),"history"=>baseQuery.Where(r=>r.ArchivedAt==null&&db.ReferenceValues.Any(s=>s.Id==r.StatusId&&(s.ValueCode=="FULFILLED"||s.ValueCode=="REJECTED"||s.ValueCode=="CANCELLED"))),"all"=>baseQuery,_=>baseQuery.Where(r=>r.ArchivedAt==null&&db.ReferenceValues.Any(s=>s.Id==r.StatusId&&(s.ValueCode=="DRAFT"||s.ValueCode=="RETURNED"||s.ValueCode=="SUBMITTED"||s.ValueCode=="APPROVED")))};

            var statusIds=References.Where(r=>r.ReferenceType.TypeCode=="REQUISITION_STATUS").ToDictionary(r=>r.ValueCode,r=>r.Id);
            var draftId=statusIds.GetValueOrDefault("DRAFT");
            var submittedId=statusIds.GetValueOrDefault("SUBMITTED");
            var approvedId=statusIds.GetValueOrDefault("APPROVED");
            var fulfilledId=statusIds.GetValueOrDefault("FULFILLED");
            var returnedId=statusIds.GetValueOrDefault("RETURNED");

            ActiveRequisitionCount=await baseQuery.CountAsync(r=>r.StatusId==draftId||r.StatusId==returnedId||r.StatusId==submittedId||r.StatusId==approvedId,ct);
            FulfilledRequisitionCount=await baseQuery.CountAsync(r=>r.StatusId==fulfilledId,ct);
            AllRequisitionCount=await baseQuery.CountAsync(ct);

            if(RecordView=="active"&&string.Equals(Tab,"active",StringComparison.OrdinalIgnoreCase))
                baseQuery=baseQuery.Where(r=>r.StatusId==draftId||r.StatusId==returnedId||r.StatusId==submittedId||r.StatusId==approvedId);
            else if(RecordView=="history"&&string.Equals(Tab,"fulfilled",StringComparison.OrdinalIgnoreCase))
                baseQuery=baseQuery.Where(r=>r.StatusId==fulfilledId);

            if(!string.IsNullOrWhiteSpace(Search))
            {
                var term=Search.Trim();
                baseQuery=baseQuery.Where(r=>r.RequisitionNo.Contains(term)||r.Justification.Contains(term));
            }

            var rows=await baseQuery.OrderByDescending(r=>r.Id).Skip((PageNumber-1)*100).Take(101).ToListAsync(ct);
            var requestIds=rows.Select(r=>r.Id).ToArray();
            foreach(var request in rows)RequestArchives[request.Id]=request.ArchivedAt;
            if(Access.CanDelete&&archive!=null)foreach(var pair in await archive.EligibilityBatchAsync("requisitions",rows.Where(r=>r.ArchivedAt==null).Select(r=>r.Id).ToArray(),ct))RequestArchiveEligibility[pair.Key]=pair.Value;
            var approvalCounts=await db.Set<JobRequisitionApproval>().AsNoTracking().Where(a=>requestIds.Contains(a.RequisitionId)&&a.DeletedAt==null&&a.Decision=="APPROVED")
                .GroupBy(a=>a.RequisitionId).Select(group=>new{Id=group.Key,Count=group.Count()}).ToDictionaryAsync(x=>x.Id,x=>x.Count,ct);
            var pendingHr = await service.CombinedRequisitionReadyAsync(ct)
                ? await db.Set<RequisitionVacancyDraft>().AsNoTracking().Where(d=>d.CompanyId==company&&requestIds.Contains(d.RequisitionId)&&d.SalaryCompletedAt==null)
                    .Select(d=>d.RequisitionId).ToListAsync(ct) : [];

            var vacancyMap=await db.Set<JobVacancy>().AsNoTracking()
                .Where(v=>v.CompanyId==company&&v.RequisitionId!=null&&requestIds.Contains(v.RequisitionId.Value)&&v.DeletedAt==null)
                .OrderByDescending(v=>v.Id)
                .Select(v=>new{RequisitionId=v.RequisitionId!.Value,VacancyId=v.Id})
                .GroupBy(v=>v.RequisitionId)
                .ToDictionaryAsync(g=>g.Key,g=>g.First().VacancyId,ct);

            var hrRoutes = await service.HrReviewReadyAsync(ct) ? await db.Set<RequisitionHrRoute>().AsNoTracking().Where(x=>x.CompanyId==company&&requestIds.Contains(x.RequisitionId)).ToDictionaryAsync(x=>x.RequisitionId,ct) : new Dictionary<long,RequisitionHrRoute>();
            var hrNames = new Dictionary<long,string>();
            foreach (var id in hrRoutes.Values.Where(x=>x.ReviewerUserId.HasValue).Select(x=>x.ReviewerUserId!.Value).Distinct()) hrNames[id]=await service.ReviewerNameAsync(id,ct);
            Rows=rows.Select(r=>
            {
                var status=References.FirstOrDefault(x=>x.Id==r.StatusId)?.ValueCode??"";
                var display=status=="SUBMITTED"?(approvalCounts.GetValueOrDefault(r.Id)>0?(pendingHr.Contains(r.Id)?"Pending HR completion":"Pending final approval"):"Pending first approval"):Label(r.StatusId);
                if(hrRoutes.TryGetValue(r.Id,out var hr)) display=hr.Stage switch {"PENDING_HR"=>"Pending HR review — "+hrNames.GetValueOrDefault(hr.ReviewerUserId??0,"Unavailable"),"PENDING_MANAGEMENT"=>"Pending management approval","RETURNED"=>"Returned for changes",_=>display};
                var vacId=vacancyMap.GetValueOrDefault(r.Id);
                return new Item(r.Id,r.RequisitionNo,$"{r.Headcount} opening(s) · Target {r.TargetStartDate?.ToString("dd MMM yyyy")??"not set"} · {r.Justification}",display,Convert.ToBase64String(r.RowVersion),VacancyId:vacId!=0?(long?)vacId:null);
            }).ToList();
            Positions = await (from p in db.Positions.AsNoTracking()
                               join g in db.CompanyJobGrades.AsNoTracking() on new { Company = company, Grade = p.JobGradeId } equals new { Company = g.CompanyId, Grade = g.JobGradeId } into grs
                               from g in grs.Where(x => x.DeletedAt == null).DefaultIfEmpty()
                               where p.CompanyId == company && p.IsActive && p.DeletedAt == null && departments.Contains(p.DepartmentId)
                               select new RecruitmentModel.Choice(p.Id, p.PositionTitle, g != null ? (decimal?)g.MinimumSalary : null, g != null ? (decimal?)g.MaximumSalary : null)).ToListAsync(ct);
            var superAdmin=await security.DefaultSuperAdminApproverAsync(ct,security.Actor);
            if(superAdmin!=null){Input.SecondApproverId=superAdmin.Id;SecondApproverEmail=superAdmin.Email;}
        }
        if(Section=="job-postings")
        {
            var rows=await(from p in db.Set<JobPosting>().AsNoTracking() join v in vacancies on p.VacancyId equals v.Id where p.DeletedAt==null orderby p.Id descending select new{p,v.Title}).Skip((PageNumber-1)*100).Take(101).ToListAsync(ct);
            var today=await clock.GetTodayAsync(ct);
            Rows=rows.Select(x=>new Item(x.p.Id,x.Title,Label(x.p.PlatformId)+" · "+x.p.AdUrl,RecruitmentRules.PostingStatus(x.p.Status,x.p.ExpiryDate,today),Convert.ToBase64String(x.p.RowVersion))).ToList();
        }
        if(Section is "invitations" or "decisions")
        {
            var code=Section=="invitations"?"INVITED":"INTERVIEW";
            var rows=await(from a in apps join p in db.Set<ApplicantPersonalDetail>() on a.Id equals p.ApplicationId where p.DeletedAt==null&&db.ReferenceValues.Any(r=>r.Id==a.StatusId&&r.ValueCode==code) orderby a.Id descending select new{a,p.FullName}).Skip((PageNumber-1)*100).Take(101).ToListAsync(ct);
            Rows=rows.Select(x=>new Item(x.a.Id,x.FullName,x.a.ApplicationNo,Label(x.a.StatusId),Convert.ToBase64String(x.a.RowVersion),x.a.Id)).ToList();
        }
        if(Section=="onboarding-tasks")
        {
            var rows=await(from t in db.Set<OnboardingTask>().AsNoTracking()
                join o in db.Set<OnboardingCase>() on t.OnboardingCaseId equals o.Id
                join a in apps on o.ApplicationId equals a.Id
                join st in db.Set<OnboardingStageDefinition>() on t.StageDefinitionId equals st.Id into sts from st in sts.DefaultIfEmpty()
                where t.DeletedAt==null&&o.DeletedAt==null orderby t.Id descending select new{t,o.OnboardingNo,StageName=st!=null?st.StageName:null}).Skip((PageNumber-1)*100).Take(101).ToListAsync(ct);
            Rows=rows.Select(x=>new Item(x.t.Id,x.t.TaskName,(x.StageName!=null?x.StageName+" · ":"")+x.OnboardingNo+" · Due "+x.t.DueDate?.ToString("dd MMM yyyy"),Label(x.t.StatusId),Convert.ToBase64String(x.t.RowVersion))).ToList();
        }
        if(Section=="email-delivery")
        {
            var rows=await db.Set<RecruitmentEmail>().AsNoTracking().Where(x=>x.CompanyId==company&&x.DeletedAt==null&&(!ApplicationId.HasValue||x.ApplicationId==ApplicationId)).OrderByDescending(x=>x.Id).Skip((PageNumber-1)*100).Take(101).ToListAsync(ct);
            Rows=rows.Select(x=>new Item(x.Id,x.TemplateCode,$"Application: {x.ApplicationId?.ToString()??"—"} · Attempts: {x.Attempts}. {x.LastError}",x.Status,Convert.ToBase64String(x.RowVersion))).ToList();
        }
        Vacancies=await vacancies.Where(v=>v.IsActive).Select(v=>new RecruitmentModel.Choice(v.Id,v.VacancyCode+" · "+v.Title)).ToListAsync(ct);
        if(Section is "hiring-requests" or "requisitions" or "onboarding-tasks")
        {
            var candidates=await db.Users.Where(u=>u.IsActive&&u.DeletedAt==null).Select(u=>new RecruitmentModel.Choice(u.Id,u.Email)).ToListAsync(ct);
            foreach(var u in candidates)
                if(Section=="onboarding-tasks"?await security.UserAssignedAsync(u.Id,ct)
                    :u.Id!=security.Actor&&u.Id!=Input.SecondApproverId&&await security.CanApproveRequestsAsync(u.Id,ct))Users.Add(u);
        }
    }
    private async Task EditAsync(long id,CancellationToken ct)
    {
        var row=Rows.SingleOrDefault(r=>r.Id==id);
        if(row==null&&Section=="requisitions")
        {
            var departments=await security.DepartmentsAsync(ct,Module);
            var request=await VisibleRequisitions(db.Set<JobRequisition>().AsNoTracking()
                .Where(r=>r.Id==id&&r.CompanyId==security.Company&&r.DeletedAt==null),departments).SingleOrDefaultAsync(ct)
                ??throw new EmployeeRuleException("Record unavailable in this page.");
            var vacId=await db.Set<JobVacancy>().AsNoTracking().Where(v=>v.RequisitionId==request.Id&&v.DeletedAt==null).OrderByDescending(v=>v.Id).Select(v=>(long?)v.Id).FirstOrDefaultAsync(ct);
            row=new Item(request.Id,request.RequisitionNo,$"{request.Headcount} opening(s) · {request.Justification}",Label(request.StatusId),Convert.ToBase64String(request.RowVersion),VacancyId:vacId);
        }
        if(row==null)throw new EmployeeRuleException("Record unavailable in this page.");
        Input.Id=id;Input.RowVersion=row.Version;Input.Name=row.Name;Input.ApplicationId=row.ApplicationId??0;
        if((Section is "hiring-requests" or "requisitions"))
        {
            var r=await db.Set<JobRequisition>().AsNoTracking().SingleAsync(r=>r.Id==id&&r.CompanyId==security.Company,ct);
            RequestArchives[r.Id]=r.ArchivedAt;
            Input.PositionId=r.PositionId??0;Input.Headcount=r.Headcount;Input.ReasonId=r.ReasonId??0;Input.Notes=r.Justification;Input.TargetDate=r.TargetStartDate;Input.FirstApproverId=r.FirstApproverId;Input.SecondApproverId=r.SecondApproverId;
            if(!Positions.Any(p=>p.Id==r.PositionId))
            {
                var pos = await (from p in db.Positions.AsNoTracking()
                                 join g in db.CompanyJobGrades.AsNoTracking() on new { Company = security.Company, Grade = p.JobGradeId } equals new { Company = g.CompanyId, Grade = g.JobGradeId } into grs
                                 from g in grs.Where(x => x.DeletedAt == null).DefaultIfEmpty()
                                 where p.Id == r.PositionId && p.CompanyId == security.Company
                                 select new RecruitmentModel.Choice(p.Id, p.PositionTitle, g != null ? (decimal?)g.MinimumSalary : null, g != null ? (decimal?)g.MaximumSalary : null)).SingleOrDefaultAsync(ct);
                if(pos!=null)Positions.Add(pos);
            }
            if(r.PositionId.HasValue)
            {
                var grade=await(from p in db.Positions join g in db.CompanyJobGrades on p.JobGradeId equals g.JobGradeId where p.Id==r.PositionId.Value&&g.CompanyId==security.Company&&g.DeletedAt==null select new{Min=(decimal?)g.MinimumSalary,Max=(decimal?)g.MaximumSalary}).FirstOrDefaultAsync(ct);
                if(grade!=null){SelectedGradeMinSalary=grade.Min;SelectedGradeMaxSalary=grade.Max;}
            }
            if(r.FirstApproverId.HasValue&&!Users.Any(u=>u.Id==r.FirstApproverId.Value))
            {
                var approver=await db.Users.Where(u=>u.Id==r.FirstApproverId.Value).Select(u=>new RecruitmentModel.Choice(u.Id,u.Email)).SingleOrDefaultAsync(ct);
                if(approver!=null)Users.Add(approver);
            }
            Approvals=await db.Set<JobRequisitionApproval>().AsNoTracking().Where(x=>x.RequisitionId==id&&x.DeletedAt==null).OrderBy(x=>x.LevelNo).ToListAsync(ct);
            ApprovedRequisitionApprovals=Approvals.Count(x=>x.Decision=="APPROVED");
            var approverIds=Approvals.Select(a=>a.ApproverUserId).Distinct().ToArray();
            ApprovalActors=await db.Users.AsNoTracking().Where(u=>approverIds.Contains(u.Id)).ToDictionaryAsync(u=>u.Id,u=>u.Email,ct);
            SecondApproverEmail=await db.Users.Where(u=>u.Id==r.SecondApproverId&&u.IsActive&&u.DeletedAt==null).Select(u=>u.Email).SingleOrDefaultAsync(ct)??"Assigned Super Admin is unavailable";
            var status=await db.ReferenceValues.Where(s=>s.Id==r.StatusId).Select(s=>s.ValueCode).SingleAsync(ct);
            CurrentRequisitionStatus=status;
            CanEditRequisition=r.ArchivedAt==null&&r.CreatedBy==security.Actor&&status=="DRAFT";
            var firstDecision=Approvals.SingleOrDefault(a=>a.LevelNo==1);
            var finalDecision=Approvals.SingleOrDefault(a=>a.LevelNo==2);
            var isFirstTurn=firstDecision==null&&r.FirstApproverId==security.Actor;
            var isFinalTurn=firstDecision?.Decision=="APPROVED"&&finalDecision==null&&r.SecondApproverId==security.Actor;
            CanDecideRequisition=r.ArchivedAt==null&&status=="SUBMITTED"&&(isFirstTurn||isFinalTurn)&&r.CreatedBy!=security.Actor&&Access.CanApprove;
            var vacancyDraft = await service.RequisitionVacancyAsync(id, ct);
            HasVacancyDraft = vacancyDraft.Details != null; SalaryComplete = vacancyDraft.SalaryComplete;
            Input.Vacancy = vacancyDraft.Details ?? new() { OpeningDate = await clock.GetTodayAsync(ct) };
            CanCompleteLegacyVacancy = r.ArchivedAt == null && status == "APPROVED" && Access.CanCreate
                && !await db.Set<JobVacancy>().AnyAsync(v => v.RequisitionId == id, ct);
            CanCompleteSalary = r.ArchivedAt == null && CanEditSalary && HasVacancyDraft
                && ((status == "SUBMITTED" && firstDecision?.Decision == "APPROVED" && finalDecision == null)
                    || (status == "APPROVED" && !await db.Set<JobVacancy>().AnyAsync(v => v.RequisitionId == id, ct)));
            ApprovedOpeningCount=r.Headcount;
            AllocatedOpeningCount=await db.Set<JobVacancy>().Where(v=>v.RequisitionId==r.Id&&v.DeletedAt==null
                &&!db.ReferenceValues.Any(s=>s.Id==v.StatusId&&s.ValueCode=="CANCELLED")).SumAsync(v=>(int?)v.Openings,ct)??0;
            await LoadHrReviewAsync(ct,r);
        }
        if(Section=="job-postings")
        {var p=await db.Set<JobPosting>().AsNoTracking().SingleAsync(p=>p.Id==id,ct);Input.VacancyId=p.VacancyId;Input.PlatformId=p.PlatformId;Input.Url=p.AdUrl;Input.PostedDate=p.PostedDate;Input.ExpiryDate=p.ExpiryDate;Input.Notes=p.Notes;
            if(!Vacancies.Any(v=>v.Id==p.VacancyId))Vacancies.Add(await db.Set<JobVacancy>().Where(v=>v.Id==p.VacancyId&&v.CompanyId==security.Company).Select(v=>new RecruitmentModel.Choice(v.Id,v.VacancyCode+" · "+v.Title)).SingleAsync(ct));}
        if(Section=="invitations")
        {var a=await db.Set<JobApplication>().SingleAsync(a=>a.Id==id&&a.AppliedCompanyId==security.Company,ct);var p=await db.Set<ApplicantPersonalDetail>().SingleAsync(p=>p.ApplicationId==id&&p.DeletedAt==null,ct);Input.VacancyId=a.VacancyId;Input.SourceId=a.SourceId;Input.Email=p.PersonalEmail;Input.MobileNo=p.MobileNo;}
        if(Section=="my-interviews")
        {
            var employee=await security.EmployeeIdAsync(ct);
            var f=await db.Set<InterviewFeedback>().AsNoTracking().SingleOrDefaultAsync(f=>f.InterviewId==id&&f.InterviewerEmployeeId==employee&&f.DeletedAt==null,ct);
            Education=await db.Set<ApplicantEducation>().AsNoTracking().Where(e=>e.ApplicationId==row.ApplicationId&&e.DeletedAt==null).ToListAsync(ct);
            Employment=await db.Set<ApplicantEmploymentHistory>().AsNoTracking().Where(e=>e.ApplicationId==row.ApplicationId&&e.DeletedAt==null).ToListAsync(ct);
            Documents=await db.Set<ApplicantDocument>().AsNoTracking().Where(d=>d.ApplicationId==row.ApplicationId&&d.DeletedAt==null&&d.Metadata!=null&&d.Metadata.Contains("CV")).ToListAsync(ct);
            if(f!=null){Input.Score=f.OverallScore??0;Input.RecommendationId=f.RecommendationId??0;Input.Strengths=f.Strengths;Input.Concerns=f.Concerns;Input.Notes=f.Comments;}
        }
        if(Section=="decisions")
        {
            var latest=await db.Set<ApplicationInterview>().AsNoTracking().Where(i=>i.ApplicationId==id&&i.DeletedAt==null).OrderByDescending(i=>i.RoundNo).FirstOrDefaultAsync(ct);
            Feedback=latest==null?[]:await service.VisibleInterviewFeedbackAsync(latest,ct);
            if(await service.BlindInterviewAsync(id,ct)==null)History=await db.Set<RecruitmentStatusHistory>().AsNoTracking().Where(h=>h.ApplicationId==id&&h.DeletedAt==null).OrderByDescending(h=>h.CreatedAt).ToListAsync(ct);
        }
        if(Section=="onboarding-tasks")
        {var t=await db.Set<OnboardingTask>().AsNoTracking().SingleAsync(t=>t.Id==id,ct);Input.AssignedUserId=t.AssignedToUserId;Input.TargetDate=t.DueDate.HasValue?DateOnly.FromDateTime(t.DueDate.Value):null;TaskDescription=t.Description;}
    }

    private IQueryable<JobRequisition> VisibleRequisitions(IQueryable<JobRequisition> requests, HashSet<long>? departments = null)
    {
        var actor = security.Actor;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var actorRoleIds = db.UserRoles
            .Where(ur => ur.UserId == actor && ur.Role.IsActive && ur.Role.DeletedAt == null
                && ur.ValidFrom <= today && (ur.ValidUntil == null || ur.ValidUntil >= today))
            .Select(ur => ur.RoleId);

        if (Section == "requisitions" || IsAdministrator || Access?.DataScope == "COMPANY")
        {
            if (IsAdministrator || Access?.DataScope == "COMPANY")
                return requests;

            if (departments != null && departments.Count > 0)
                return requests.Where(r => r.CreatedBy == actor
                    || (r.DepartmentId.HasValue && departments.Contains(r.DepartmentId.Value) && !db.ReferenceValues.Any(s => s.Id == r.StatusId && s.ValueCode == "DRAFT"))
                    || r.FirstApproverId == actor
                    || r.SecondApproverId == actor
                    || db.Set<RequisitionHrRoute>().Any(rt => rt.RequisitionId == r.Id && (
                        (rt.Step1RoleId.HasValue && actorRoleIds.Contains(rt.Step1RoleId.Value) && rt.Stage == "PENDING_HR")
                        || (rt.Step2RoleId.HasValue && actorRoleIds.Contains(rt.Step2RoleId.Value) && rt.Stage == "PENDING_MANAGEMENT"))));
        }

        return requests.Where(r =>
            r.CreatedBy == actor
            || (r.FirstApproverId == actor && !db.ReferenceValues.Any(s => s.Id == r.StatusId && (s.ValueCode == "DRAFT" || s.ValueCode == "CANCELLED")))
            || (r.SecondApproverId == actor && db.Set<JobRequisitionApproval>().Any(a => a.RequisitionId == r.Id && a.LevelNo == 1 && a.Decision == "APPROVED" && a.DeletedAt == null))
            || db.Set<RequisitionHrRoute>().Any(rt => rt.RequisitionId == r.Id && (
                (rt.Step1RoleId.HasValue && actorRoleIds.Contains(rt.Step1RoleId.Value) && rt.Stage == "PENDING_HR")
                || (rt.Step2RoleId.HasValue && actorRoleIds.Contains(rt.Step2RoleId.Value) && rt.Stage == "PENDING_MANAGEMENT"))));
    }
}
