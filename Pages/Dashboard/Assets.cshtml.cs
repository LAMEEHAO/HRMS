using HrmsLogin.Services.Localization;
using System.ComponentModel.DataAnnotations;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class AssetsModel(HrmsDbContext db,AssetService service,INavigationPermissionService navigation,ICompanyTimeService time):PageModel
{
    public RoleDashboardDefinition Definition {get;private set;}=null!;
    public ModuleAccess Access {get;private set;}=null!;
    [BindProperty(SupportsGet=true)] public string Section {get;set;}="assets";
    [BindProperty(SupportsGet=true)] public string? Mode {get;set;}
    [BindProperty(SupportsGet=true)] public bool AssetModal { get; set; }
    [BindProperty(SupportsGet=true)] public bool ReturnToDetails { get; set; }
    [BindProperty(SupportsGet = true)] public bool DeactivateCategory { get; set; }
    [BindProperty(SupportsGet=true)] public bool ShowAssignmentHistory { get; set; }
    public bool HasAssetActivity { get; private set; }
    private bool IsRegisterActionModal => AssetModal && (Section == "assets" && Mode is ("view" or "edit" or "status" or "archive")
        || Section == "asset-assignments" && Mode is ("view" or "assign")
        || Section == "asset-maintenance" && Mode == "maintain"
        || Section == "asset-setup" && Mode is ("category" or "delete-category"));
    private bool IsAssetPickerModal => AssetModal && Section is ("asset-assignments" or "asset-maintenance") && ChooseAsset && Mode is null;
    private bool IsCreateModal => AssetModal && Section == "assets" && Mode == "create";
    [BindProperty(SupportsGet=true)] public string? Search {get;set;}
    [BindProperty(SupportsGet=true)] public string? Status {get;set;}
    [BindProperty(SupportsGet=true)] public long? Category {get;set;}
    [BindProperty(SupportsGet=true)] public long? Employee {get;set;}
    [BindProperty(SupportsGet=true)] public string? Sort {get;set;}="code";
    [BindProperty(SupportsGet=true)] public bool ChooseAsset {get;set;}
    [BindProperty(SupportsGet=true)] public string? WorkStatus {get;set;}
    [BindProperty(SupportsGet=true)] public string? Provider {get;set;}
    public bool IsMaintenanceRegister => Section == "asset-maintenance" && Mode is null && !ChooseAsset;
    public DateOnly Today {get;private set;}
    public int AssignmentTotal {get;private set;}
    public int ActiveAssignments {get;private set;}
    public int OverdueAssignments {get;private set;}
    public int ReturnedAssignments { get; private set; }
    public int MaintenanceTotal {get;private set;}
    public int OpenJobs {get;private set;}
    public Dictionary<string, int> MaintenanceCounts { get; private set; } = [];
    public static IReadOnlyList<string> MaintenanceStatuses { get; } = ["REPORTED", "SCHEDULED", "IN_PROGRESS", "COMPLETED", "CANCELLED"];
    private static readonly string[] OpenMaintenanceStatuses = ["REPORTED", "SCHEDULED", "IN_PROGRESS"];
    public int MaintenancePageSize => IsMaintenanceRegister && RegisterPageSizes.Contains(PageSize) ? PageSize : 20;
    [BindProperty(SupportsGet = true)] public string? MaintenanceSort { get; set; }
    public Dictionary<long,CompanyAsset> MaintenanceAssets {get;private set;}=[];
    [BindProperty(SupportsGet=true)] public int PageNumber {get;set;}=1;
    [BindProperty(SupportsGet=true)] public int HistoryPage {get;set;}=1;
    [BindProperty(SupportsGet=true)] public int MaintenancePage {get;set;}=1;
    [BindProperty(SupportsGet=true)] public int ActivityPage {get;set;}=1;
    public int HistoryPages {get;private set;}=1;
    public int MaintenancePages {get;private set;}=1;
    public int ActivityPages {get;private set;}=1;
    [BindProperty] public AssetInput Input {get;set;}=new();
    [TempData] public string? Message {get;set;}
    public string Title=>AssetService.Sections.GetValueOrDefault(Section,"Assets") is var t ? Loc.T(t) : "";
    public string Description=>Section switch
    {
        "asset-dashboard"=>Loc.T("A clear view of company assets and their current condition."),
        "assets"=>Loc.T("Register, locate and manage every company-owned item."),
        "asset-assignments"=>Loc.T("Issue assets to employees and keep every return traceable."),
        "asset-maintenance"=>Loc.T("Track repairs and servicing from report through completion."),
        "asset-setup"=>Loc.T("Maintain the categories used to organise company assets."),
        "my-assets"=>Loc.T("View the company items currently assigned to you."),
        "team-assets"=>Loc.T("View the company items currently held by your reporting team."),
        _=>Loc.T("Track company items, their custodians and their history.")
    };
    public Dictionary<string,ModuleAccess> Rights {get;}=[];
    public List<AssetCategory> Categories {get;private set;}=[];
    public List<Choice> Employees {get;private set;}=[];
    public List<Choice> Branches {get;private set;}=[];
    public List<AssetRow> Rows {get;private set;}=[];
    public List<HistoryRow> History {get;private set;}=[];
    public List<AssetMaintenance> Maintenance {get;private set;}=[];
    public List<TimelineRow> Timeline {get;private set;}=[];
    public Dictionary<string,int> Counts {get;private set;}=[];
    public List<ChoiceCount> CategoryCounts {get;private set;}=[];
    public HashSet<long> CategoriesWithHistory { get; private set; } = [];
    public CompanyAsset? Detail {get;private set;}
    public DetailCustodian? Custodian { get; private set; }
    public int Count {get;private set;}
    public bool IsInventoryRegister => Section == "assets" && Mode is null && !ChooseAsset;
    public bool IsAssignmentRegister => Section == "asset-assignments" && Mode is null && !ChooseAsset;
    public bool CanExportRegister => IsInventoryRegister && !Scoped && Rights.TryGetValue("assets", out var right) && right.CanExport;
    public static IReadOnlyList<int> RegisterPageSizes { get; } = [10, 20, 50, 100];
    [BindProperty(SupportsGet = true)] public int PageSize { get; set; } = 20;
    public int RowsPerPage => IsInventoryRegister && RegisterPageSizes.Contains(PageSize) ? PageSize : 20;
    public int AssignmentPageSize => IsAssignmentRegister && RegisterPageSizes.Contains(PageSize) ? PageSize : 20;
    [BindProperty(SupportsGet = true)] public string? AssignmentSort { get; set; }
    public int Pages => Math.Max(1, (Count + RowsPerPage - 1) / RowsPerPage);
    public bool Scoped {get;private set;}
    public string Currency {get;private set;}="";
    public sealed record Choice(long Id,string Label);
    public sealed record ChoiceCount(long Id,string Label,int Count);
    public sealed record DetailCustodian(string Name, string? PhotoUrl);
    public sealed record TimelineRow(DateTimeOffset At,string Text);
    public sealed class AssetRow
    {
        public long Id {get;set;} public string Code {get;set;}="";public string Name {get;set;}="";
        public string Category {get;set;}="";public string Status {get;set;}="";public string? Employee {get;set;}
        public string? Branch {get;set;}public DateOnly? AssignedDate {get;set;}public DateOnly? ExpectedReturnDate {get;set;}
        public string? SerialNumber {get;set;} public DateOnly? WarrantyExpiryDate {get;set;}
    }
    public sealed record HistoryRow(AssetAssignment Record, string EmployeeNo, string EmployeeName, string? PhotoUrl,
        string AssignedBy, string? ReceivedBy, string AssetCode, string AssetName, string AssetStatus)
    {
        public string Employee => EmployeeNo.Length == 0 ? EmployeeName : EmployeeNo + " · " + EmployeeName;
    }
    private List<long>? _scope;

    private async Task<bool> InitializeAsync(CancellationToken ct)
    {
        if(User.GetCompanyId()==null)return false;
        try{Access=await service.AccessAsync(Section,ct);}catch(UnauthorizedAccessException){return false;}
        Definition=(await navigation.GetDefinitionAsync(User,ct))!;if(Definition==null)return false;
        _scope=await service.EmployeeScopeAsync(Access,ct);Scoped=_scope!=null;
        foreach(var key in AssetService.Sections.Keys)
        {var right=await navigation.GetModuleAccessAsync(User,key,ct);if(right!=null)Rights[key]=right;}
        return true;
    }
    public bool Can(string section,string action)=>Rights.TryGetValue(section,out var right) && !Scoped && action switch
    {"create"=>right.CanCreate,"edit"=>right.CanEdit,"delete"=>right.CanDelete,_=>true};

    public async Task<IActionResult> OnGetAsync(string roleDashboard,long? id,CancellationToken ct)
    {
        if(!await InitializeAsync(ct))return Forbid();
        if(roleDashboard!=Definition.Slug)return RedirectToPage(new{roleDashboard=Definition.Slug,Section,Mode,id,AssetModal,ChooseAsset,Search,PageNumber,ShowAssignmentHistory,HistoryPage,DeactivateCategory,ReturnToDetails});
        if(Mode is not (null or "view" or "create" or "edit" or "category" or "assign" or "return" or "maintain" or "start" or "complete" or "cancel" or "status" or "archive" or "delete-category"))return BadRequest();
        Input.Date=await time.GetTodayAsync(ct);
        if(id.HasValue)
        {
            if(Section=="asset-setup")
            {
                var category=await db.Set<AssetCategory>().AsNoTracking().SingleOrDefaultAsync(c=>c.Id==id && c.CompanyId==service.CompanyId && c.DeletedAt==null,ct);
                if(category==null)return NotFound();
                Input.Id=category.Id;Input.Name=category.Name;Input.IsActive=category.IsActive && !(Mode == "category" && DeactivateCategory);Input.RowVersion=Convert.ToBase64String(category.RowVersion);
            }
            else
            {
                Detail=await service.VisibleAssets(_scope).SingleOrDefaultAsync(a=>a.Id==id,ct);if(Detail==null)return NotFound();
                Input.Id=Detail.Id;Input.RowVersion=Convert.ToBase64String(Detail.RowVersion);
                if(Mode is "edit" or "view")
                {
                    Input.Name=Detail.Name;Input.CategoryId=Detail.CategoryId;Input.BranchId=Detail.BranchId;Input.Brand=Detail.Brand;Input.Model=Detail.Model;
                    Input.SerialNumber=Detail.SerialNumber;Input.PlateNumber=Detail.PlateNumber;Input.PurchaseDate=Detail.PurchaseDate;Input.PurchaseCost=Detail.PurchaseCost;
                    Input.WarrantyExpiryDate=Detail.WarrantyExpiryDate;Input.Notes=Detail.Notes;
                }
                if(Mode is "start" or "complete" or "cancel")
                {
                    var maintenance=await db.Set<AssetMaintenance>().AsNoTracking().SingleOrDefaultAsync(m=>m.AssetId==id && (m.Status=="SCHEDULED" || m.Status=="IN_PROGRESS"),ct);
                    if(maintenance==null)return NotFound();Input.Provider=maintenance.Provider;Input.Cost=maintenance.Cost;
                }
            }
        }
        else if(Mode is not (null or "create" or "category"))return BadRequest();
        if(Mode!=null && Mode!="view" && !CanAction(Mode))return Forbid();
        if (Mode == "create" && !IsCreateModal)
            return Redirect(Link("assets"));
        if (IsCreateModal) return await LoadCreateModalAsync(ct);
        if (IsAssetPickerModal)
        {
            if (!CanAction(PickerAction)) return Forbid();
            Response.Headers.CacheControl = "private, no-store";
            Status = "AVAILABLE";
            await LoadAsync(ct);
            return Partial("_AssetPicker", this);
        }
        if (IsRegisterActionModal) return await LoadRegisterActionModalAsync(ct);
        await LoadAsync(ct);
        return Page();
    }
    private bool CanAction(string action)=>!Scoped && action switch
    {
        "create"=>Section=="assets" && Access.CanCreate,
        "edit" or "status"=>Section=="assets" && Access.CanEdit,
        "archive"=>Section=="assets" && Access.CanDelete,
        "category"=>Section=="asset-setup" && (Input.Id==0?Access.CanCreate:Access.CanEdit),
        "delete-category"=>Section=="asset-setup" && Access.CanDelete,
        "assign"=>Section=="asset-assignments" && Access.CanCreate,
        "return"=>Section=="asset-assignments" && Access.CanEdit,
        "maintain"=>Section=="asset-maintenance" && Access.CanCreate,
        "start" or "complete" or "cancel"=>Section=="asset-maintenance" && Access.CanEdit,
        _=>false
    };
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if(!await InitializeAsync(ct) || !CanAction(Mode??""))return Forbid();
        if (Section == "asset-setup" && Mode == "category" && DeactivateCategory)
        {
            if (Input.Id == 0) return BadRequest();
            Input.IsActive = false;
        }
        if (Mode == "create" && !IsCreateModal) return BadRequest();
        try
        {
            if (Mode == "delete-category" && Input.Id == 0) return BadRequest();
            if(!ModelState.IsValid)throw new AssetRuleException(Loc.T("Review the highlighted fields."));
            var id=await service.SaveAsync(Section,Mode!,Input,ct);Message=Loc.T("Changes saved.");
            if (IsCreateModal || IsRegisterActionModal)
                return new JsonResult(new
                {
                    url = Section == "asset-setup" || Mode == "archive" ? Link(Section) : Link(Section, "view", id),
                    showDetails = AssetModal && Section == "assets" && Mode == "edit" && ReturnToDetails
                });
            return RedirectToPage(new{roleDashboard=Definition.Slug,Section,Mode=Section=="asset-setup" || Mode=="archive"?null:"view",id=Section=="asset-setup" || Mode=="archive"?(long?)null:id});
        }
        catch(UnauthorizedAccessException){return Forbid();}
        catch(Exception ex) when(ex is AssetRuleException or ValidationException or DbUpdateException)
        {
            db.ChangeTracker.Clear();ModelState.AddModelError("",ex is DbUpdateException?Loc.T("This record changed or conflicts with another record. Refresh and try again."):ex.Message);
            if (IsCreateModal) return await LoadCreateModalAsync(ct);
            if(Section!="asset-setup")Detail=await service.VisibleAssets(_scope).SingleOrDefaultAsync(a=>a.Id==Input.Id,ct);
            if (IsRegisterActionModal) return await LoadRegisterActionModalAsync(ct);
            await LoadAsync(ct);
            return Page();
        }
    }
    private async Task<PartialViewResult> LoadRegisterActionModalAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        if (Mode == "archive" || Section == "asset-setup" && Mode is ("category" or "delete-category"))
            return Partial("_AssetCategoryDialog", this);
        if (Mode == "view" && ShowAssignmentHistory && Detail != null)
        {
            await LoadAssignmentHistoryAsync(null, ct);
            return Partial("_AssetCustodyHistoryDialog", this);
        }
        if (Mode is "view" or "edit") await LoadAssetRecordOptionsAsync(ct);
        if (Mode == "view" && Detail is { } viewedAsset)
        {
            Today = Input.Date;
            var staff = db.Employees.AsNoTracking().Where(employee => employee.CompanyId == service.CompanyId);
            if (_scope != null) staff = staff.Where(employee => _scope.Contains(employee.Id));
            var unknownEmployee = Loc.T("Unknown employee");
            Custodian = await (from assignment in db.Set<AssetAssignment>().AsNoTracking()
                join employee in staff on assignment.EmployeeId equals employee.Id
                where assignment.AssetId == viewedAsset.Id && assignment.ReturnDate == null
                select new DetailCustodian(employee.FullName ?? employee.EmployeeNo ?? unknownEmployee, employee.PhotoUrl))
                .FirstOrDefaultAsync(ct);
            return Partial("_AssetDetailsDialog", this);
        }
        if (Mode == "assign")
        {
            Employees = await db.Employees.AsNoTracking()
                .Where(e => e.CompanyId == service.CompanyId && e.DeletedAt == null && e.IsActive)
                .OrderBy(e => e.FullName).Select(e => new Choice(e.Id, e.EmployeeNo + " · " + e.FullName))
                .ToListAsync(ct);
        }
        if (Mode == "edit" && Detail is { } asset && Can("assets", "delete"))
        {
            HasAssetActivity = await service.CompanyAssets.Where(a => a.Id == asset.Id)
                .AnyAsync(a => db.Set<AssetAssignment>().Any(x => x.AssetId == a.Id
                    && db.Employees.Any(e => e.Id == x.EmployeeId && e.CompanyId == service.CompanyId))
                    || db.Set<AssetMaintenance>().Any(x => x.AssetId == a.Id), ct);
        }
        return Partial("_AssetActionPanels", this);
    }

    private async Task<PartialViewResult> LoadCreateModalAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        await LoadAssetRecordOptionsAsync(ct);
        return Partial("_AssetCreateForm", this);
    }

    private async Task LoadAssetRecordOptionsAsync(CancellationToken ct)
    {
        Currency=await db.Companies.Where(c=>c.Id==service.CompanyId).Select(c=>c.DefaultCurrencyCode).SingleAsync(ct);
        Categories=await db.Set<AssetCategory>().AsNoTracking().Where(c=>c.CompanyId==service.CompanyId && c.DeletedAt==null).OrderBy(c=>c.Name).ToListAsync(ct);
        Branches=await db.BranchSites.AsNoTracking().Where(b=>b.CompanyId==service.CompanyId && b.DeletedAt==null && b.IsActive).OrderBy(b=>b.SiteName).Select(b=>new Choice(b.Id,b.SiteName)).ToListAsync(ct);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        var assets=service.VisibleAssets(_scope);
        if (!IsAssetPickerModal)
        {
            Today=await time.GetTodayAsync(ct);
            await LoadAssetRecordOptionsAsync(ct);
            var staff=db.Employees.AsNoTracking().Where(e=>e.CompanyId==service.CompanyId && e.DeletedAt==null);
            if(_scope!=null)staff=staff.Where(e=>_scope.Contains(e.Id));
            Employees=await staff.Where(e=>Mode!="assign" || e.IsActive).OrderBy(e=>e.FullName).Select(e=>new Choice(e.Id,e.EmployeeNo+" · "+e.FullName)).ToListAsync(ct);
            Counts=await assets.GroupBy(a=>a.Status).Select(g=>new {Status=g.Key,Count=g.Count()}).ToDictionaryAsync(g=>g.Status,g=>g.Count,ct);
            CategoryCounts=await (from a in assets join c in db.Set<AssetCategory>() on a.CategoryId equals c.Id group a by new { c.Id, c.Name } into g select new ChoiceCount(g.Key.Id,g.Key.Name,g.Count())).ToListAsync(ct);
            if (Section == "asset-setup" && Can(Section, "delete"))
            {
                var categoryIds = Categories.Select(category => category.Id).ToArray();
                CategoriesWithHistory = (await db.Set<CompanyAsset>().AsNoTracking()
                    .Where(asset => categoryIds.Contains(asset.CategoryId)).Select(asset => asset.CategoryId)
                    .Distinct().ToListAsync(ct)).ToHashSet();
            }
        }
        if(!string.IsNullOrWhiteSpace(Search))assets=assets.Where(a=>a.Code.Contains(Search) || a.Name.Contains(Search) || (a.SerialNumber!=null && a.SerialNumber.Contains(Search)) || (a.PlateNumber!=null && a.PlateNumber.Contains(Search)));
        if(!string.IsNullOrWhiteSpace(Status))assets=assets.Where(a=>a.Status==Status);
        if(Category.HasValue)assets=assets.Where(a=>a.CategoryId==Category);
        var historyAssets=assets;
        if(Employee.HasValue)assets=assets.Where(a=>db.Set<AssetAssignment>().Any(x=>x.AssetId==a.Id && x.EmployeeId==Employee && x.ReturnDate==null));
        if(Section=="asset-maintenance" && Status==null)assets=assets.Where(a=>a.Status=="UNDER_MAINTENANCE" || a.Status=="AVAILABLE" || a.Status=="DAMAGED");
        Count=await assets.CountAsync(ct);PageNumber=Math.Clamp(PageNumber,1,Pages);
        assets=Sort=="name"?assets.OrderBy(a=>a.Name).ThenBy(a=>a.Id):Sort=="newest"?assets.OrderByDescending(a=>a.Id):assets.OrderBy(a=>a.Code);
        Rows=await (from a in assets.Skip((PageNumber-1)*RowsPerPage).Take(RowsPerPage)
            join c in db.Set<AssetCategory>() on a.CategoryId equals c.Id
            select new AssetRow{Id=a.Id,Code=a.Code,Name=a.Name,Category=c.Name,Status=a.Status,SerialNumber=a.SerialNumber,WarrantyExpiryDate=a.WarrantyExpiryDate,
                Employee=(from x in db.Set<AssetAssignment>() join e in db.Employees on x.EmployeeId equals e.Id where x.AssetId==a.Id && x.ReturnDate==null select e.EmployeeNo+" · "+e.FullName).FirstOrDefault(),
                Branch=db.BranchSites.Where(b=>b.Id==a.BranchId).Select(b=>b.SiteName).FirstOrDefault(),
                AssignedDate=db.Set<AssetAssignment>().Where(x=>x.AssetId==a.Id && x.ReturnDate==null).Select(x=>(DateOnly?)x.AssignedDate).FirstOrDefault(),
                ExpectedReturnDate=db.Set<AssetAssignment>().Where(x=>x.AssetId==a.Id && x.ReturnDate==null).Select(x=>x.ExpectedReturnDate).FirstOrDefault()}).ToListAsync(ct);
        var detailId = Detail?.Id;
        await LoadAssignmentHistoryAsync(historyAssets, ct);
        if(!Scoped)
        {
            var maintenanceQuery=db.Set<AssetMaintenance>().AsNoTracking().Where(m=>service.CompanyAssets.Select(a=>a.Id).Contains(m.AssetId) && (detailId==null || m.AssetId==detailId));
            if (IsMaintenanceRegister)
            {
                // Workflow status is separate from the asset's condition/status.
                maintenanceQuery=maintenanceQuery.Where(m=>historyAssets.Select(a=>a.Id).Contains(m.AssetId));
                if(!string.IsNullOrWhiteSpace(Provider))maintenanceQuery=maintenanceQuery.Where(m=>m.Provider!=null && m.Provider.Contains(Provider));
                MaintenanceCounts = await maintenanceQuery.GroupBy(job => job.Status)
                    .Select(group => new { Status = group.Key, Count = group.Count() })
                    .ToDictionaryAsync(group => group.Status, group => group.Count, ct);
                OpenJobs = OpenMaintenanceStatuses.Sum(status => MaintenanceCounts.GetValueOrDefault(status));
                if (WorkStatus == "OPEN")
                    maintenanceQuery = maintenanceQuery.Where(job => OpenMaintenanceStatuses.Contains(job.Status));
                else if (WorkStatus is not null && MaintenanceStatuses.Contains(WorkStatus))
                    maintenanceQuery = maintenanceQuery.Where(job => job.Status == WorkStatus);
                MaintenanceTotal = WorkStatus == "OPEN" ? OpenJobs
                    : WorkStatus is not null && MaintenanceStatuses.Contains(WorkStatus) ? MaintenanceCounts.GetValueOrDefault(WorkStatus)
                    : MaintenanceCounts.Values.Sum();
            }
            else MaintenanceTotal = await maintenanceQuery.CountAsync(ct);
            MaintenancePages = Math.Max(1, (MaintenanceTotal + MaintenancePageSize - 1) / MaintenancePageSize);
            MaintenancePage = Math.Clamp(MaintenancePage, 1, MaintenancePages);
            var sortedMaintenance = (IsMaintenanceRegister ? MaintenanceSort : null) switch
            {
                "type" => maintenanceQuery.OrderBy(job => job.Type).ThenByDescending(job => job.Id),
                "type-desc" => maintenanceQuery.OrderByDescending(job => job.Type).ThenByDescending(job => job.Id),
                "date" => maintenanceQuery.OrderBy(job => job.ServiceDate ?? job.ReportedDate).ThenByDescending(job => job.Id),
                "date-desc" => maintenanceQuery.OrderByDescending(job => job.ServiceDate ?? job.ReportedDate).ThenByDescending(job => job.Id),
                _ => maintenanceQuery.OrderByDescending(job => job.Id)
            };
            Maintenance = await sortedMaintenance.Skip((MaintenancePage - 1) * MaintenancePageSize).Take(MaintenancePageSize).ToListAsync(ct);
            var jobAssets=Maintenance.Select(m=>m.AssetId).Distinct().ToArray();
            MaintenanceAssets=await service.CompanyAssets.AsNoTracking().Where(a=>jobAssets.Contains(a.Id)).ToDictionaryAsync(a=>a.Id,ct);
            if(Detail!=null)
            {
                var auditQuery=db.AuditLogs.AsNoTracking().Where(a=>a.CompanyId==service.CompanyId && a.EntityType=="Asset" && a.EntityId==detailId);
                ActivityPages=Math.Max(1,((await auditQuery.CountAsync(ct))+19)/20);ActivityPage=Math.Clamp(ActivityPage,1,ActivityPages);
                var audit=await auditQuery.OrderByDescending(a=>a.CreatedAt).ThenByDescending(a=>a.Id).Skip((ActivityPage-1)*20).Take(20).ToListAsync(ct);
                var zone=await time.GetTimeZoneAsync(ct);
                Timeline=audit.Select(a=>new TimelineRow(TimeZoneInfo.ConvertTime(a.CreatedAt,zone),ActivityText(a))).ToList();
            }
        }
    }
    private async Task LoadAssignmentHistoryAsync(IQueryable<CompanyAsset>? historyAssets, CancellationToken ct)
    {
        // Scoped users see only their own/team assignment records, never another custodian's history.
        if (IsAssetPickerModal) return;
        var detailId=Detail?.Id;
        var assignmentQuery=from x in db.Set<AssetAssignment>().AsNoTracking() join a in service.CompanyAssets on x.AssetId equals a.Id select x;
        assignmentQuery=assignmentQuery.Where(x=>db.Employees.Any(e=>e.Id==x.EmployeeId && e.CompanyId==service.CompanyId));
        if(_scope!=null)assignmentQuery=assignmentQuery.Where(x=>_scope.Contains(x.EmployeeId));
        if(detailId.HasValue)assignmentQuery=assignmentQuery.Where(x=>x.AssetId==detailId);
        if(Employee.HasValue)assignmentQuery=assignmentQuery.Where(x=>x.EmployeeId==Employee);
        if(Detail==null && historyAssets!=null)assignmentQuery=assignmentQuery.Where(x=>historyAssets.Select(a=>a.Id).Contains(x.AssetId));
        if (IsAssignmentRegister)
        {
            var counts = await assignmentQuery.GroupBy(x => x.ReturnDate != null ? "RETURNED"
                : x.ExpectedReturnDate < Today ? "OVERDUE" : "ISSUED")
                .Select(group => new { Status = group.Key, Count = group.Count() })
                .ToDictionaryAsync(group => group.Status, group => group.Count, ct);
            ReturnedAssignments = counts.GetValueOrDefault("RETURNED");
            OverdueAssignments = counts.GetValueOrDefault("OVERDUE");
            ActiveAssignments = counts.GetValueOrDefault("ISSUED") + OverdueAssignments;
            (assignmentQuery, AssignmentTotal) = WorkStatus switch
            {
                "ACTIVE" => (assignmentQuery.Where(x => x.ReturnDate == null), ActiveAssignments),
                "OVERDUE" => (assignmentQuery.Where(x => x.ReturnDate == null && x.ExpectedReturnDate < Today), OverdueAssignments),
                "RETURNED" => (assignmentQuery.Where(x => x.ReturnDate != null), ReturnedAssignments),
                _ => (assignmentQuery, ActiveAssignments + ReturnedAssignments)
            };
        }
        else AssignmentTotal = await assignmentQuery.CountAsync(ct);
        HistoryPages = Math.Max(1, (AssignmentTotal + AssignmentPageSize - 1) / AssignmentPageSize);
        HistoryPage=Math.Clamp(HistoryPage,1,HistoryPages);
        var historyRows = from x in assignmentQuery
            join e in db.Employees.Where(e=>e.CompanyId==service.CompanyId) on x.EmployeeId equals e.Id
            join a in service.CompanyAssets on x.AssetId equals a.Id
            select new { Record = x, Employee = e, Asset = a };
        var sortedHistory = (IsAssignmentRegister ? AssignmentSort : null) switch
        {
            "asset" => historyRows.OrderBy(row => row.Asset.Name).ThenByDescending(row => row.Record.Id),
            "asset-desc" => historyRows.OrderByDescending(row => row.Asset.Name).ThenByDescending(row => row.Record.Id),
            "issued" => historyRows.OrderBy(row => row.Record.AssignedDate).ThenByDescending(row => row.Record.Id),
            "issued-desc" => historyRows.OrderByDescending(row => row.Record.AssignedDate).ThenByDescending(row => row.Record.Id),
            _ => historyRows.OrderByDescending(row => row.Record.Id)
        };
        var historicalUser = Loc.T("Historical user");
        var unknownEmployee = Loc.T("Unknown employee");
        History = await sortedHistory.Skip((HistoryPage - 1) * AssignmentPageSize).Take(AssignmentPageSize)
            .Select(row => new HistoryRow(row.Record, row.Employee.EmployeeNo ?? "", row.Employee.FullName ?? unknownEmployee,
                IsAssignmentRegister ? row.Employee.PhotoUrl : null,
                db.Users.Where(user => user.Id == row.Record.AssignedBy).Select(user => user.Email).FirstOrDefault() ?? historicalUser,
                db.Users.Where(user => user.Id == row.Record.ReceivedBy).Select(user => user.Email).FirstOrDefault(),
                row.Asset.Code, row.Asset.Name, row.Asset.Status)).ToListAsync(ct);
    }

    public string Link(string section,string? mode=null,long? id=null,string? status=null,long? category=null,bool? returnToDetails=null)=>Url.Page("/Dashboard/Assets",new{roleDashboard=Definition.Slug,section,mode,id,status,category,returnToDetails})!;
    public string DeactivateCategoryLink(long id) => Url.Page("/Dashboard/Assets", new
    {
        roleDashboard = Definition.Slug, Section, Mode = "category", id, deactivateCategory = true
    })!;
    public string RegisterLink(string? filter = null, string? value = null, int page = 1)
    {
        var values = new Microsoft.AspNetCore.Routing.RouteValueDictionary(new
        {
            roleDashboard = Definition.Slug, section = Section, Search, Status, Category, Employee,
            Sort = Sort == "code" ? null : Sort,
            PageSize = RowsPerPage == 20 ? (int?)null : RowsPerPage,
            PageNumber = page == 1 ? (int?)null : page
        });
        if (filter is not null) values[filter] = value;
        return Url.Page("/Dashboard/Assets", values)!;
    }

    public string AssignmentLink(string? filter = null, string? value = null, int page = 1)
    {
        var values = new Microsoft.AspNetCore.Routing.RouteValueDictionary(new
        {
            roleDashboard = Definition.Slug, Section, Search, Status, Category, Employee, Sort,
            WorkStatus, AssignmentSort, PageSize = AssignmentPageSize == 20 ? (int?)null : AssignmentPageSize,
            HistoryPage = page == 1 ? (int?)null : page
        });
        if (filter is not null) values[filter] = value;
        return Url.Page("/Dashboard/Assets", values)!;
    }

    public string ChooseLink()=>Url.Page("/Dashboard/Assets",new{roleDashboard=Definition.Slug,Section,ChooseAsset=true,status="AVAILABLE"})!;
    public string MaintenanceLink(string? filter = null, string? value = null, int page = 1)
    {
        var values = new Microsoft.AspNetCore.Routing.RouteValueDictionary(new
        {
            roleDashboard = Definition.Slug, Section, Search, Status, Category, Employee, Sort, WorkStatus, Provider, MaintenanceSort,
            PageSize = MaintenancePageSize == 20 ? (int?)null : MaintenancePageSize,
            MaintenancePage = page == 1 ? (int?)null : page
        });
        if (filter is not null) values[filter] = value;
        return Url.Page("/Dashboard/Assets", values)!;
    }
    public string PickerAction => Section == "asset-maintenance" ? "maintain" : "assign";
    public string AssetPickerLink(int page) => Url.Page("/Dashboard/Assets", new
    {
        roleDashboard = Definition.Slug, Section, ChooseAsset = true, Status = "AVAILABLE", Search, PageNumber = page
    })!;
    public string AssignmentHistoryLink() => Url.Page("/Dashboard/Assets", new
    {
        roleDashboard = Definition.Slug, Section, Mode = "view", id = Detail?.Id, ShowAssignmentHistory = true
    })!;
    public string HistoryLink(string kind,int number)=>Url.Page("/Dashboard/Assets",new{roleDashboard=Definition.Slug,Section,Mode,id=Detail?.Id,Search,Status,Category,Employee,Sort,PageNumber,WorkStatus,Provider,ChooseAsset,ShowAssignmentHistory=ShowAssignmentHistory?(bool?)true:null,historyPage=kind=="history"?number:HistoryPage,maintenancePage=kind=="maintenance"?number:MaintenancePage,activityPage=kind=="activity"?number:ActivityPage})!;
    private static string ActivityText(AuditLog log)
    {
        var action=log.ActionDescription?.Replace("Asset management: ","")??"edit";
        var label=action switch{"create"=>Loc.T("Asset registered"),"edit"=>Loc.T("Asset details updated"),"assign"=>Loc.T("Asset assigned"),"return"=>Loc.T("Asset returned"),"maintain"=>Loc.T("Maintenance scheduled"),"start"=>Loc.T("Maintenance started"),"complete"=>Loc.T("Maintenance completed"),"cancel"=>Loc.T("Maintenance cancelled"),"status"=>Loc.T("Asset condition changed"),_=>Loc.T("Asset updated")};
        if(action=="status" && log.MetadataJson!=null)
        {
            using var json=System.Text.Json.JsonDocument.Parse(log.MetadataJson);
            if(json.RootElement.TryGetProperty("After",out var after) && after.TryGetProperty("Status",out var status))label=Loc.T("{0} to {1}",label,Label(status.GetString()??""));
            if(json.RootElement.TryGetProperty("Reason",out var reason) && reason.ValueKind==System.Text.Json.JsonValueKind.String)label+=" — "+reason.GetString();
        }
        return label;
    }
    public static string Label(string value) => value == "UNDER_MAINTENANCE" ? Loc.T("Under maintenance")
        : Loc.T(System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.Replace('_',' ').ToLowerInvariant()));
    public static string StatusClass(string value)=>value switch
    {
        "AVAILABLE" or "COMPLETED"=>"is-positive",
        "ASSIGNED" or "IN_PROGRESS"=>"is-info",
        "UNDER_MAINTENANCE" or "SCHEDULED"=>"is-warning",
        "DAMAGED" or "LOST"=>"is-danger",
        "RETIRED" or "DISPOSED" or "CANCELLED"=>"is-neutral",
        _=>"is-neutral"
    };
    public static string ModeTitle(string value)=>value switch
    {
        "create"=>Loc.T("Add asset"),
        "edit"=>Loc.T("Edit asset"),
        "assign"=>Loc.T("Assign asset"),
        "return"=>Loc.T("Return asset"),
        "maintain"=>Loc.T("Record maintenance"),
        "start"=>Loc.T("Start maintenance"),
        "complete"=>Loc.T("Complete maintenance"),
        "cancel"=>Loc.T("Cancel maintenance"),
        "status"=>Loc.T("Change asset status"),
        "archive"=>Loc.T("Remove asset"),
        "category"=>Loc.T("Asset category"),
        "delete-category"=>Loc.T("Remove category"),
        _=>Label(value)
    };
}
