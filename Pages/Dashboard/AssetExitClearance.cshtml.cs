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
    [BindProperty(SupportsGet=true)] public string? Search {get;set;}
    [BindProperty(SupportsGet=true)] public string? Status {get;set;}
    [BindProperty(SupportsGet=true)] public int PageNumber {get;set;}=1;
    [BindProperty] public AssetClearanceInput Input {get;set;}=new();
    public List<ClearanceExit> Rows {get;private set;}=[];
    public ClearanceDetail? Detail {get;private set;}
    public string? SubmittedAction {get;private set;}
    public int Count {get;private set;}
    public int Pages=>Math.Max(1,(Count+19)/20);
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
        if(Status=="NOT_STARTED")query=query.Where(x=>x.Clearance==null);
        else if(Status=="REVIEW_REQUIRED")query=query.Where(x=>x.ReviewRequired);
        else if(Status=="COMPLETED")query=query.Where(x=>x.Clearance!=null && x.Clearance.Status=="COMPLETED" && !x.ReviewRequired);
        else if(Status=="OPEN")query=query.Where(x=>x.Clearance!=null && x.Clearance.Status=="OPEN");
        Count=await query.CountAsync(ct);PageNumber=Math.Clamp(PageNumber,1,Pages);
        Rows=await query.OrderByDescending(x=>x.Exit.CreatedAt).ThenByDescending(x=>x.Exit.Id).Skip((PageNumber-1)*20).Take(20).ToListAsync(ct);
    }
    public async Task<IActionResult> OnGetAsync(string roleDashboard,CancellationToken ct)
    {
        try{await InitializeAsync(ct);if(roleDashboard!=Definition.Slug)return RedirectToPage(new{roleDashboard=Definition.Slug,ExitId,Search,Status,PageNumber});
            await LoadAsync(ct);Input.Date=Today;return Page();}
        catch(UnauthorizedAccessException){return Forbid();}catch(AssetRuleException){return NotFound();}
    }
    public async Task<IActionResult> OnPostAsync(string action,CancellationToken ct)
    {
        SubmittedAction=action;
        ExitId=Input.ExitId;
        try
        {
            await InitializeAsync(ct);
            if(!ModelState.IsValid){if(!await TryLoadAsync(ct))return NotFound();return Page();}
            await service.SaveAsync(action,Input,ct);Message=action=="complete"?Loc.T("Asset exit clearance completed. No payroll changes were made."):Loc.T("Clearance updated.");
            return RedirectToPage(new{roleDashboard=Definition.Slug,ExitId,Search,Status,PageNumber});
        }
        catch(UnauthorizedAccessException){return Forbid();}
        catch(Exception ex) when(ex is AssetRuleException or ValidationException or DbUpdateConcurrencyException)
        {
            ModelState.AddModelError("",ex is DbUpdateConcurrencyException?Loc.T("This record changed. Refresh before trying again."):ex.Message);
            if(!await TryLoadAsync(ct))return NotFound();return Page();
        }
    }
    private async Task<bool> TryLoadAsync(CancellationToken ct)
    {
        try{await LoadAsync(ct);return true;}catch(AssetRuleException){return false;}
    }
}
