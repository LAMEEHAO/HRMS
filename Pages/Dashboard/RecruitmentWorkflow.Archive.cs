using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;
namespace HrmsLogin.Pages.Dashboard;
public sealed partial class RecruitmentWorkflowModel
{
    private string? _recordView;
    [BindProperty(SupportsGet=true),ValidateNever] public string? RecordView {get=>string.IsNullOrWhiteSpace(_recordView)?"active":_recordView;set=>_recordView=value;}
    [TempData] public string? ArchiveError {get;set;}
    public int ArchiveActiveCount {get;private set;}
    public int ArchiveHistoryCount {get;private set;}
    public int ArchiveArchivedCount {get;private set;}
    public int ArchiveAllCount {get;private set;}
    public Dictionary<long,DateTimeOffset?> RequestArchives {get;}=[];
    public Dictionary<long,RecruitmentArchiveEligibility> RequestArchiveEligibility {get;}=[];
    private void NormalizeArchiveView()
    {
        if(!Request.Query.ContainsKey("RecordView")&&Request.Query.ContainsKey("Tab"))RecordView=Tab switch{"fulfilled"=>"history","all"=>"all",_=>"active"};
        if(RecordView is not ("active" or "history" or "archived" or "all"))RecordView="active";
    }
    public async Task<IActionResult> OnPostArchiveAsync(string roleDashboard,string[] selections,bool restore,string reason,CancellationToken ct)
    {
        try {await AuthorizeAsync(ct);}catch(EmployeeRuleException){return Forbid();}
        if(Section!="requisitions"||!Access.CanDelete||archive==null)return Forbid();
        try {var count=await archive.ChangeAsync("requisitions",RecruitmentModel.ParseArchiveSelections(selections),restore,reason??"",ct);Message=restore?Loc.T("{0} requisition(s) restored. No linked records were removed.", count):Loc.T("{0} requisition(s) archived. No linked records were removed.", count);}
        catch(Exception e)when(e is EmployeeRuleException or DbUpdateException){ArchiveError=e is EmployeeRuleException?e.Message:"A record changed. Refresh and retry; no partial archive was applied.";}
        return RedirectToPage(new{roleDashboard=Definition.Slug,section=Section,RecordView=restore?"all":"archived",Tab="all"});
    }
}
