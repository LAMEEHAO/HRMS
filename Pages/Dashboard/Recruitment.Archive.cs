using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.EntityFrameworkCore;
namespace HrmsLogin.Pages.Dashboard;

public sealed partial class RecruitmentModel
{
    private string? _recordView;
    [BindProperty(SupportsGet=true),ValidateNever] public string? RecordView {get=>string.IsNullOrWhiteSpace(_recordView)?"active":_recordView;set=>_recordView=value;}
    [TempData] public string? ArchiveError {get;set;}
    public DateTimeOffset? SelectedArchivedAt {get;private set;}
    public int ActiveRecordCount {get;private set;}
    public int HistoryRecordCount {get;private set;}
    public int ArchivedRecordCount {get;private set;}
    public int AllRecordCount {get;private set;}
    public bool CanManageArchives => Access.CanDelete && (Section=="job-vacancies" || Access.CanViewSensitive);
    private void NormalizeRecordView()
    {
        if(!Request.Query.ContainsKey("RecordView") && Section=="job-vacancies" && Request.Query.ContainsKey("VacancyTab"))
            RecordView=VacancyTab switch{"closed"=>"history","all"=>"all",_=>"active"};
        if(!string.IsNullOrWhiteSpace(StatusFilter) && RecordView is not ("archived" or "all"))
        {
            var terminal=StatusFilter is "REJECTED" or "WITHDRAWN" or "HIRED" or "CLOSED" or "CANCELLED" or "EXPIRED"
                || Section=="employee-fill-up-forms"&&StatusFilter=="READY_FOR_INTERVIEW";
            RecordView=terminal?"history":"active";VacancyTab="all";
        }
        if(RecordView is not ("active" or "history" or "archived" or "all"))RecordView="active";
    }
    private static IQueryable<Row> RecordViewQuery(IQueryable<Row> q,string? view)=>view switch
    {"archived"=>q.Where(x=>x.ArchivedAt!=null),"history"=>q.Where(x=>x.ArchivedAt==null&&x.Finished),"all"=>q,_=>q.Where(x=>x.ArchivedAt==null&&!x.Finished)};
    private async Task ArchiveCountsAsync(IQueryable<Row> q,CancellationToken ct)
    {ActiveRecordCount=await RecordViewQuery(q,"active").CountAsync(ct);HistoryRecordCount=await RecordViewQuery(q,"history").CountAsync(ct);ArchivedRecordCount=await RecordViewQuery(q,"archived").CountAsync(ct);AllRecordCount=await q.CountAsync(ct);}
    public async Task<IActionResult> OnPostArchiveAsync(string roleDashboard,string[] selections,bool restore,string reason,CancellationToken ct)
    {
        if(!await AuthorizeAsync(ct)||!CanManageArchives||archive==null)return Forbid();
        try
        {
            var rows=ParseArchiveSelections(selections);
            var changed=await archive.ChangeAsync(Section,rows,restore,reason??"",ct);
            Message=$"{changed} record(s) {(restore?"restored":"archived")}. All documents and linked records are retained.";
        }
        catch(Exception e) when(e is EmployeeRuleException or DbUpdateException)
        {ArchiveError=e is EmployeeRuleException?e.Message:"A record changed. Refresh and retry; no partial archive was applied.";}
        return RedirectToPage(new{roleDashboard=Definition.Slug,section=Section,RecordView=restore?"all":"archived"});
    }
    internal static IReadOnlyList<RecruitmentArchiveSelection> ParseArchiveSelections(string[]? selections)
    {
        if(selections==null||selections.Length is <1 or >50)throw new EmployeeRuleException("Select 1–50 records.");
        return selections.Select(value=>{var parts=value.Split(':',2);if(parts.Length!=2||!long.TryParse(parts[0],out var id)||id<=0)throw new EmployeeRuleException("Refresh the selection.");return new RecruitmentArchiveSelection(id,parts[1]);}).ToList();
    }
}
