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
    // Scope is selected exclusively by the Razor page endpoint, never a form/query company id.
    public bool IsCompany=>RouteData.Values["page"]?.ToString()=="/Dashboard/CompanyEmailTemplates";
    public string EditorPage=>IsCompany?"/Dashboard/CompanyEmailTemplates":"/Dashboard/EmailTemplates";
    public string Title=>IsCompany?"Company Email Templates":"Global Email Templates";
    public string CurrentSlug=>IsCompany?EmailTemplateAdminService.CompanySlug:EmailTemplateAdminService.Slug;
    public string? CompanyName {get;private set;}
    public (string Subject,string Body)? GlobalReference {get;private set;}
    private Dictionary<string,string> Sample(EmailTemplateDefinition definition)=>EmailTemplateCatalog.Sample(definition,CompanyName);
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
    {
        Access=await service.AccessAsync(ct,IsCompany);Definition=await navigation.GetDefinitionAsync(User,ct)??throw new UnauthorizedAccessException();
        if(IsCompany)CompanyName=await db.Companies.Where(c=>c.Id==User.GetCompanyId()).Select(c=>c.CompanyName).SingleAsync(ct);
    }
    private async Task LoadAsync(bool editor,CancellationToken ct)
    {
        if(Code!=null)
        {
            Selected=await service.ReadAsync(Code,HistoryPage,ct,IsCompany);HistoryPage=Math.Clamp(HistoryPage,1,Math.Max(1,(Selected.HistoryCount+19)/20));
            if(IsCompany)GlobalReference=await service.GlobalReferenceAsync(Code,ct);
            if(editor)
            {
                var source=Selected.Draft??Selected.Published;
                var user=long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
                Input=new(){Code=Code,Version=Version(Selected.Head?.RowVersion),Subject=source?.Subject??GlobalReference?.Subject??Selected.Definition.Subject,Body=source?.Body??GlobalReference?.Body??Selected.Definition.Body,
                    TestRecipient=await db.Users.AsNoTracking().Where(u=>u.Id==user).Select(u=>u.Email).SingleAsync(ct)};
                Preview=EmailTemplateRenderer.Render(Selected.Definition,Input.Subject,Input.Body,Sample(Selected.Definition));
            }
        }
        else
        {
            Heads=await service.ListAsync(ct,IsCompany);Rows=EmailTemplateCatalog.All.Where(d=>(string.IsNullOrWhiteSpace(Group)||d.Group==Group)&&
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
            if(ModelState.IsValid)Preview=EmailTemplateRenderer.Render(Selected!.Definition,Input.Subject,Input.Body,Sample(Selected.Definition));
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
            await service.SaveAsync(operation,Input,ct,IsCompany);
            Message=operation switch{"publish"=>IsCompany?"Template published for this company. Queued messages are unchanged.":"Global template published. Companies without an override will use this revision.","revert"=>"Using global wording again. History is retained; queued messages are unchanged.","test"=>"Test email queued with sample data. Delivery follows the existing mail outbox.",_=>"Draft saved. Live emails are unchanged until an authorized user publishes it."};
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
