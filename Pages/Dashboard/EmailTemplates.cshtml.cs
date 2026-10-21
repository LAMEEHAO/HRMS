using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize,ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class EmailTemplatesModel(EmailTemplateAdminService service,INavigationPermissionService navigation,HrmsDbContext db):PageModel
{
    public RoleDashboardDefinition Definition {get;private set;}=null!;
    public ModuleAccess Access {get;private set;}=null!;
    [BindProperty(SupportsGet=true)]public string? Code {get;set;}
    [BindProperty(SupportsGet=true)]public string? Search {get;set;}
    [BindProperty(SupportsGet=true)]public string? Group {get;set;}
    [BindProperty(SupportsGet=true)]public int HistoryPage {get;set;}=1;
    [BindProperty]public EmailTemplateInput Input {get;set;}=new();
    public IReadOnlyList<EmailTemplateDefinition> Rows {get;private set;}=[];
    public IReadOnlyList<SystemEmailTemplate> Heads {get;private set;}=[];
    public EmailTemplateState? Selected {get;private set;}
    public RenderedTemplate? Preview {get;private set;}
    [TempData]public string? Message {get;set;}
    public static string Version(byte[]? value)=>value==null?"":Convert.ToBase64String(value);
    private async Task InitializeAsync(CancellationToken ct)
    {Access=await service.AccessAsync(ct);Definition=await navigation.GetDefinitionAsync(User,ct)??throw new UnauthorizedAccessException();}
    private async Task LoadAsync(bool editor,CancellationToken ct)
    {
        if(Code!=null)
        {
            Selected=await service.ReadAsync(Code,HistoryPage,ct);HistoryPage=Math.Clamp(HistoryPage,1,Math.Max(1,(Selected.HistoryCount+19)/20));
            if(editor)
            {
                var source=Selected.Draft??Selected.Published;
                var user=long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
                Input=new(){Code=Code,Version=Version(Selected.Head?.RowVersion),Subject=source?.Subject??Selected.Definition.Subject,Body=source?.Body??Selected.Definition.Body,
                    TestRecipient=await db.Users.AsNoTracking().Where(u=>u.Id==user).Select(u=>u.Email).SingleAsync(ct)};
                Preview=EmailTemplateRenderer.Render(Selected.Definition,Input.Subject,Input.Body,EmailTemplateCatalog.Sample(Selected.Definition));
            }
        }
        else
        {
            Heads=await service.ListAsync(ct);Rows=EmailTemplateCatalog.All.Where(d=>(string.IsNullOrWhiteSpace(Group)||d.Group==Group)&&
                (string.IsNullOrWhiteSpace(Search)||(d.Name+" "+d.Code).Contains(Search.Trim(),StringComparison.OrdinalIgnoreCase))).ToList();
        }
    }
    public async Task<IActionResult> OnGetAsync(string roleDashboard,CancellationToken ct)
    {
        try{await InitializeAsync(ct);if(roleDashboard!=Definition.Slug)return RedirectToPage(new{roleDashboard=Definition.Slug,Code,Search,Group,HistoryPage});await LoadAsync(true,ct);return Page();}
        catch(UnauthorizedAccessException){return Forbid();}catch(ArgumentException){return NotFound();}
    }
    public async Task<IActionResult> OnPostPreviewAsync(CancellationToken ct)
    {
        Code=Input.Code;
        try
        {
            await InitializeAsync(ct);await LoadAsync(false,ct);
            if(ModelState.IsValid)Preview=EmailTemplateRenderer.Render(Selected!.Definition,Input.Subject,Input.Body,EmailTemplateCatalog.Sample(Selected.Definition));
            return Page();
        }
        catch(UnauthorizedAccessException){return Forbid();}catch(ArgumentException){return NotFound();}
        catch(EmailTemplateRuleException ex){ModelState.AddModelError("",ex.Message);return Page();}
    }
    public async Task<IActionResult> OnPostAsync(string operation,CancellationToken ct)
    {
        Code=Input.Code;
        try
        {
            await InitializeAsync(ct);
            if(!ModelState.IsValid){await LoadAsync(false,ct);return Page();}
            await service.SaveAsync(operation,Input,ct);
            Message=operation switch{"publish"=>"Template published system-wide. New messages will use this revision.","test"=>"Test email queued with fictional data. Delivery follows the existing mail outbox.",_=>"Draft saved. Live emails are unchanged until an authorized user publishes it."};
            return RedirectToPage(new{roleDashboard=Definition.Slug,Code,Search,Group,HistoryPage});
        }
        catch(UnauthorizedAccessException){return Forbid();}catch(ArgumentException){return NotFound();}
        catch(Exception ex) when(ex is EmailTemplateRuleException or ValidationException or DbUpdateConcurrencyException)
        {
            ModelState.AddModelError("",ex is DbUpdateConcurrencyException?"Another user changed this template. Refresh before saving.":ex.Message);
            await LoadAsync(false,ct);return Page();
        }
    }
}
