using HrmsLogin.Services.Localization;
using System.ComponentModel.DataAnnotations;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class AssetExitClearanceModel(AssetExitClearanceService service, INavigationPermissionService navigation,ICompanyTimeService time):PageModel
{
    public RoleDashboardDefinition Definition {get;private set;}=null!;
    public ModuleAccess Access {get;private set;}=null!;
    [BindProperty(SupportsGet=true)] public long? ExitId {get;set;}
    [BindProperty(SupportsGet = true)] public bool AssetModal { get; set; }
    public bool SavedInModal { get; private set; }
    [BindProperty(SupportsGet=true)] public string? Search {get;set;}
    [BindProperty(SupportsGet=true)] public string? Status {get;set;}
    [BindProperty(SupportsGet=true)] public int PageNumber {get;set;}=1;
    [BindProperty(SupportsGet=true)] public int PageSize { get; set; } = 20;
    [BindProperty(SupportsGet=true)] public string? Sort { get; set; }
    [BindProperty] public AssetClearanceInput Input {get;set;}=new();
    public List<ClearanceExit> Rows {get;private set;}=[];
    public ClearanceDetail? Detail {get;private set;}
    public string? SubmittedAction {get;private set;}
    public int Count {get;private set;}
    public int RowsPerPage => AssetsModel.RegisterPageSizes.Contains(PageSize) ? PageSize : 20;
    public int Pages => Math.Max(1, (Count + RowsPerPage - 1) / RowsPerPage);
    public Dictionary<string, int> StatusCounts { get; private set; } = [];
    public Dictionary<long, ClearanceReturnProgress> Progress { get; private set; } = [];
    public DateOnly Today {get;private set;}
    public TimeZoneInfo Zone {get;private set;}=TimeZoneInfo.Utc;
    public string Timestamp(DateTimeOffset? at)=>at.HasValue?TimeZoneInfo.ConvertTime(at.Value,Zone).ToString("dd MMM yyyy HH:mm"):Loc.T("Not yet");
    [TempData] public string? Message {get;set;}
    public static string Label(string state)=>state switch {"NOT_STARTED"=>Loc.T("Not started"),"OPEN"=>Loc.T("In progress"),"COMPLETED"=>Loc.T("Completed"),"REVIEW_REQUIRED"=>Loc.T("Review required"),"PENDING"=>Loc.T("Awaiting return"),"RETURNED"=>Loc.T("Returned"),"MISSING"=>Loc.T("Missing · approval needed"),"DAMAGED"=>Loc.T("Damaged · review needed"),"RESOLVED"=>Loc.T("Damage acknowledged"),"WAIVED"=>Loc.T("Missing · exception approved"),_=>state};
    public static string Version(byte[]? version)=>version==null?"":Convert.ToBase64String(version);
    public static string Tone(string state)=>state is "COMPLETED" or "RETURNED" or "RESOLVED"?"is-positive":state is "MISSING" or "DAMAGED" or "REVIEW_REQUIRED"?"is-danger":"is-info";

    private async Task InitializeAsync(CancellationToken ct)
    {
        Access=await service.AccessAsync(ct);Definition=(await navigation.GetDefinitionAsync(User,ct))??throw new UnauthorizedAccessException();
        Today=await time.GetTodayAsync(ct);Zone=await time.GetTimeZoneAsync(ct);
    }
    private async Task LoadAsync(CancellationToken ct)
    {
        if(ExitId.HasValue){Detail=await service.DetailAsync(ExitId.Value,ct);return;}
        var query=service.Exits;
        if(!string.IsNullOrWhiteSpace(Search)){var text=Search.Trim();query=query.Where(x=>x.Employee.FullName!.Contains(text)||x.Employee.EmployeeNo!.Contains(text));}
        StatusCounts = await query.GroupBy(row => row.Clearance == null ? "NOT_STARTED" : row.Clearance.Status)
            .Select(group => new { State = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.State, group => group.Count, ct);
        if (StatusCounts.TryGetValue("COMPLETED", out var completed))
        {
            var reviewRequired = await query.CountAsync(row => row.ReviewRequired, ct);
            StatusCounts["COMPLETED"] = Math.Max(0, completed - reviewRequired);
            StatusCounts["REVIEW_REQUIRED"] = reviewRequired;
        }
        (query, Count) = Status switch
        {
            "NOT_STARTED" => (query.Where(row => row.Clearance == null), StatusCounts.GetValueOrDefault("NOT_STARTED")),
            "REVIEW_REQUIRED" => (query.Where(row => row.ReviewRequired), StatusCounts.GetValueOrDefault("REVIEW_REQUIRED")),
            "COMPLETED" => (query.Where(row => row.Clearance != null && row.Clearance.Status == "COMPLETED" && !row.ReviewRequired), StatusCounts.GetValueOrDefault("COMPLETED")),
            "OPEN" => (query.Where(row => row.Clearance != null && row.Clearance.Status == "OPEN"), StatusCounts.GetValueOrDefault("OPEN")),
            _ => (query, StatusCounts.Values.Sum())
        };
        PageNumber = Math.Clamp(PageNumber, 1, Pages);
        var sorted = Sort switch
        {
            "notice" => query.OrderByDescending(row => row.Exit.NoticeDate.HasValue).ThenBy(row => row.Exit.NoticeDate),
            "notice-desc" => query.OrderByDescending(row => row.Exit.NoticeDate.HasValue).ThenByDescending(row => row.Exit.NoticeDate),
            "last" => query.OrderByDescending(row => row.Exit.LastWorkingDate.HasValue).ThenBy(row => row.Exit.LastWorkingDate),
            "last-desc" => query.OrderByDescending(row => row.Exit.LastWorkingDate.HasValue).ThenByDescending(row => row.Exit.LastWorkingDate),
            _ => query.OrderByDescending(row => row.Exit.CreatedAt)
        };
        Rows = await sorted.ThenByDescending(row => row.Exit.Id).Skip((PageNumber - 1) * RowsPerPage).Take(RowsPerPage).ToListAsync(ct);
        Progress = await service.ReturnProgressAsync(Rows, ct);
    }
    public string RegisterLink(string? filter = null, string? value = null, int? page = null, long? exitId = null)
    {
        var values = new Microsoft.AspNetCore.Routing.RouteValueDictionary(new
        {
            roleDashboard = Definition.Slug, Search, Status, Sort, PageNumber = page, ExitId = exitId,
            PageSize = RowsPerPage == 20 ? (int?)null : RowsPerPage
        });
        if (filter != null) values[filter] = value;
        return Url.Page("/Dashboard/AssetExitClearance", values)!;
    }
    public string ReviewLink() => Url.Page("/Dashboard/AssetExitClearance", new
    {
        roleDashboard = Definition.Slug, ExitId, Search, Status, Sort, PageNumber, PageSize,
        AssetModal = AssetModal ? (bool?)true : null
    })!;
    private IActionResult ReviewResult() => AssetModal && Detail != null ? Partial("_AssetClearanceReview", this) : Page();

    public async Task<IActionResult> OnGetAsync(string roleDashboard,CancellationToken ct)
    {
        try{await InitializeAsync(ct);if(roleDashboard!=Definition.Slug)return RedirectToPage(new{roleDashboard=Definition.Slug,ExitId,Search,Status,PageNumber,PageSize,Sort,AssetModal});
            await LoadAsync(ct);Input.Date=Today;return ReviewResult();}
        catch(UnauthorizedAccessException){return Forbid();}catch(AssetRuleException){return NotFound();}
    }
    public async Task<IActionResult> OnPostAsync(string action,CancellationToken ct)
    {
        SubmittedAction=action;
        ExitId=Input.ExitId;
        try
        {
            await InitializeAsync(ct);
            if(!ModelState.IsValid){if(!await TryLoadAsync(ct))return NotFound();return ReviewResult();}
            await service.SaveAsync(action,Input,ct);Message=action=="complete"?Loc.T("Asset exit clearance completed. No payroll changes were made."):Loc.T("Clearance updated.");
            if (AssetModal)
            {
                ModelState.Clear();
                SubmittedAction = null;
                Input = new() { Date = Today };
                SavedInModal = true;
                if (!await TryLoadAsync(ct)) return NotFound();
                return ReviewResult();
            }
            return RedirectToPage(new{roleDashboard=Definition.Slug,ExitId,Search,Status,PageNumber,PageSize,Sort});
        }
        catch(UnauthorizedAccessException){return Forbid();}
        catch(Exception ex) when(ex is AssetRuleException or ValidationException or DbUpdateConcurrencyException)
        {
            ModelState.AddModelError("",ex is DbUpdateConcurrencyException?Loc.T("This record changed. Refresh before trying again."):ex.Message);
            if(!await TryLoadAsync(ct))return NotFound();return ReviewResult();
        }
    }
    private async Task<bool> TryLoadAsync(CancellationToken ct)
    {
        try{await LoadAsync(ct);return true;}catch(AssetRuleException){return false;}
    }
}
