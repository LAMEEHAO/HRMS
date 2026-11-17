using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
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
    public string Title=>IsCompany?Loc.T("Company Email Templates"):Loc.T("Global Email Templates");
    public string CurrentSlug=>IsCompany?EmailTemplateAdminService.CompanySlug:EmailTemplateAdminService.Slug;
    public string? CompanyName {get;private set;}
    public (string Subject,string Body)? GlobalReference {get;private set;}
    private Dictionary<string,string> Sample(EmailTemplateDefinition definition)=>EmailTemplateCatalog.Sample(definition,CompanyName);
    [BindProperty(SupportsGet=true)]public string? Code {get;set;}
    [BindProperty(SupportsGet=true)]public string? Search {get;set;}
    [BindProperty(SupportsGet=true)]public string? Group {get;set;}
    [BindProperty(SupportsGet=true)]public int HistoryPage {get;set;}=1;
    // Language version being edited (en = default wording, zh-CN, ms). Taken from the query string or the posted Input.Culture.
    [BindProperty(SupportsGet=true)]public string? Lang {get;set;}
    public string? Culture=>EmailLanguage.NonDefault(Lang);
    public string LanguageCode=>Culture??AppCultures.English;
    public (string Subject,string Body)? BuiltIn {get;private set;}
    [BindProperty]public EmailTemplateInput Input {get;set;}=new();
    public IReadOnlyList<EmailTemplateDefinition> Rows {get;private set;}=[];
    public IReadOnlyList<SystemEmailTemplate> Heads {get;private set;}=[];
    public EmailTemplateState? Selected {get;private set;}
    public RenderedTemplate? Preview {get;private set;}
    [TempData]public string? Message {get;set;}
    // Template rule messages are English sentences (some name a {{Placeholder}}); show them in the admin's language.
    private static string RuleMessage(string message)
    {
        var token=System.Text.RegularExpressions.Regex.Match(message,@"\{\{[A-Za-z][A-Za-z0-9]*\}\}");
        if(!token.Success)return Loc.T(message);
        return Loc.T(message.Replace(token.Value,"{0}"),token.Value);
    }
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
            Selected=await service.ReadAsync(Code,HistoryPage,ct,IsCompany,Culture);HistoryPage=Math.Clamp(HistoryPage,1,Math.Max(1,(Selected.HistoryCount+19)/20));
            if(IsCompany)GlobalReference=await service.GlobalReferenceAsync(Code,ct,Culture);
            BuiltIn=await service.BuiltInAsync(Code,Culture,ct);
            if(editor)
            {
                var source=Selected.Draft??Selected.Published;
                var user=long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
                Input=new(){Code=Code,Culture=Culture,Version=Version(Selected.Head?.RowVersion),Subject=source?.Subject??GlobalReference?.Subject??BuiltIn?.Subject??Selected.Definition.Subject,Body=source?.Body??GlobalReference?.Body??BuiltIn?.Body??Selected.Definition.Body,
                    TestRecipient=await db.Users.AsNoTracking().Where(u=>u.Id==user).Select(u=>u.Email).SingleAsync(ct)};
                Preview=EmailTemplateRenderer.Render(Selected.Definition,Input.Subject,Input.Body,Sample(Selected.Definition),culture:Culture);
            }
        }
        else
        {
            Heads=await service.ListAsync(ct,IsCompany);Rows=EmailTemplateCatalog.All.Where(d=>(string.IsNullOrWhiteSpace(Group)||d.Group==Group)&&
                (string.IsNullOrWhiteSpace(Search)||(d.Name+" "+d.Code+" "+Loc.T(d.Name)).Contains(Search.Trim(),StringComparison.OrdinalIgnoreCase))).ToList();
        }
    }
    public async Task<IActionResult> OnGetAsync(string roleDashboard,CancellationToken ct)
    {
        try{await InitializeAsync(ct);if(roleDashboard!=Definition.Slug)return RedirectToPage(new{roleDashboard=Definition.Slug,Code,Search,Group,HistoryPage,Lang=Culture});await LoadAsync(true,ct);return Page();}
        catch(UnauthorizedAccessException){return Forbid();}catch(ArgumentException){return NotFound();}
    }
    public async Task<IActionResult> OnPostPreviewAsync(CancellationToken ct)
    {
        Code=Input.Code;Lang=Input.Culture;
        try
        {
            await InitializeAsync(ct);await LoadAsync(false,ct);
            if(ModelState.IsValid)Preview=EmailTemplateRenderer.Render(Selected!.Definition,Input.Subject,Input.Body,Sample(Selected.Definition),culture:Culture);
            return Page();
        }
        catch(UnauthorizedAccessException){return Forbid();}catch(ArgumentException){return NotFound();}
        catch(EmailTemplateRuleException ex){ModelState.AddModelError("",RuleMessage(ex.Message));return Page();}
    }
    public async Task<IActionResult> OnPostAsync(string operation,CancellationToken ct)
    {
        Code=Input.Code;Lang=Input.Culture;Input.Culture=Culture;
        try
        {
            await InitializeAsync(ct);
            if(!ModelState.IsValid){await LoadAsync(false,ct);return Page();}
            await service.SaveAsync(operation,Input,ct,IsCompany);
            Message=operation switch{"publish"=>IsCompany?Loc.T("Template published for this company. Queued messages are unchanged."):Loc.T("Global template published. Companies without an override will use this revision."),"revert"=>Loc.T("Using global wording again. History is retained; queued messages are unchanged."),"test"=>Loc.T("Test email queued with sample data. Delivery follows the existing mail outbox."),_=>Loc.T("Draft saved. Live emails are unchanged until an authorized user publishes it.")};
            return RedirectToPage(new{roleDashboard=Definition.Slug,Code,Search,Group,HistoryPage,Lang=Culture});
        }
        catch(UnauthorizedAccessException){return Forbid();}catch(ArgumentException){return NotFound();}
        catch(Exception ex) when(ex is EmailTemplateRuleException or ValidationException or DbUpdateConcurrencyException)
        {
            ModelState.AddModelError("",ex is DbUpdateConcurrencyException?Loc.T("Another user changed this template. Refresh before saving."):RuleMessage(ex.Message));
            await LoadAsync(false,ct);return Page();
        }
    }
}
