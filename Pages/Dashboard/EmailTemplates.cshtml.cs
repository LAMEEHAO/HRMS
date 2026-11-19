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
    public IReadOnlyList<EmailTemplateImageItem> Images {get;private set;}=[];
    [TempData]public string? Message {get;set;}
    public string? InlineMessage {get;private set;}
    public bool KeepTestToolsOpen {get;private set;}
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
            Images=await service.ListImagesAsync(ct,IsCompany);
            if(editor)
            {
                var source=Selected.Draft??Selected.Published;
                var user=long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
                Input=new(){Code=Code,Culture=Culture,Version=Version(Selected.Head?.RowVersion),Subject=source?.Subject??GlobalReference?.Subject??BuiltIn?.Subject??Selected.Definition.Subject,Body=source?.Body??GlobalReference?.Body??BuiltIn?.Body??Selected.Definition.Body,
                    TestRecipient=await db.Users.AsNoTracking().Where(u=>u.Id==user).Select(u=>u.Email).SingleAsync(ct)};
                Preview=await service.RenderPreviewAsync(Selected.Definition,Input.Subject,Input.Body,Sample(Selected.Definition),IsCompany,Culture,ct);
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
            if(ModelState.IsValid)Preview=await service.RenderPreviewAsync(Selected!.Definition,Input.Subject,Input.Body,Sample(Selected.Definition),IsCompany,Culture,ct);
            return Page();
        }
        catch(UnauthorizedAccessException){return Forbid();}catch(ArgumentException){return NotFound();}
        catch(EmailTemplateRuleException ex){ModelState.AddModelError("",RuleMessage(ex.Message));return Page();}
    }
    public async Task<IActionResult> OnPostAsync(string operation,CancellationToken ct)
    {
        Code=Input.Code;Lang=Input.Culture;Input.Culture=Culture;
        var isAjax=string.Equals(Request.Headers["X-Requested-With"],"XMLHttpRequest",StringComparison.OrdinalIgnoreCase);
        try
        {
            await InitializeAsync(ct);
            if(!ModelState.IsValid)
            {
                if(isAjax && operation=="test")
                {
                    var firstError=ModelState.Values.SelectMany(v=>v.Errors).Select(e=>e.ErrorMessage).FirstOrDefault(m=>!string.IsNullOrWhiteSpace(m))??Loc.T("Could not queue test email.");
                    return BadRequest(new{error=firstError});
                }
                if(operation=="test")KeepTestToolsOpen=true;
                await LoadAsync(false,ct);return Page();
            }
            await service.SaveAsync(operation,Input,ct,IsCompany);
            if(operation=="test")
            {
                var testMessage=Loc.T("Test email queued with sample data. Delivery follows the existing mail outbox.");
                if(isAjax)return new JsonResult(new{message=testMessage});
                InlineMessage=testMessage;KeepTestToolsOpen=true;
                await LoadAsync(false,ct);
                Preview=await service.RenderPreviewAsync(Selected!.Definition,Input.Subject,Input.Body,Sample(Selected.Definition),IsCompany,Culture,ct);
                return Page();
            }
            Message=operation switch{"publish"=>IsCompany?Loc.T("Template published for this company. Queued messages are unchanged."):Loc.T("Global template published. Companies without an override will use this revision."),"revert"=>Loc.T("Using global wording again. History is retained; queued messages are unchanged."),_=>Loc.T("Draft saved. Live emails are unchanged until an authorized user publishes it.")};
            return RedirectToPage(new{roleDashboard=Definition.Slug,Code,Search,Group,HistoryPage,Lang=Culture});
        }
        catch(UnauthorizedAccessException){return Forbid();}catch(ArgumentException){return NotFound();}
        catch(Exception ex) when(ex is EmailTemplateRuleException or ValidationException or DbUpdateConcurrencyException)
        {
            var errorMessage=ex is DbUpdateConcurrencyException?Loc.T("Another user changed this template. Refresh before saving."):RuleMessage(ex.Message);
            if(isAjax && operation=="test")return BadRequest(new{error=errorMessage});
            if(operation=="test")KeepTestToolsOpen=true;
            ModelState.AddModelError("",errorMessage);
            await LoadAsync(false,ct);return Page();
        }
    }
    public async Task<IActionResult> OnGetImageAsync(string roleDashboard,Guid id,CancellationToken ct)
    {
        try
        {
            await InitializeAsync(ct);if(roleDashboard!=Definition.Slug)return NotFound();
            var image=await service.ReadImageBytesAsync(id,ct,IsCompany);if(image==null)return NotFound();
            Response.Headers.CacheControl="private, max-age=300";Response.Headers.XContentTypeOptions="nosniff";
            return File(image.Value.Bytes,image.Value.ContentType);
        }
        catch(UnauthorizedAccessException){return Forbid();}
    }
    public async Task<IActionResult> OnPostUploadImageAsync(string roleDashboard,IFormFile? file,CancellationToken ct)
    {
        try
        {
            await InitializeAsync(ct);if(roleDashboard!=Definition.Slug)return Forbid();
            if(file==null)return BadRequest(new{error=Loc.T("Choose an image up to 5 MB.")});
            var item=await service.UploadImageAsync(file,ct,IsCompany);
            return new JsonResult(new{id=item.Id.ToString("N"),fileName=item.FileName,width=item.Width,height=item.Height,isGlobal=item.IsGlobal,canDelete=item.CanDelete,token=item.Token,
                url=Url.Page(EditorPage,"Image",new{roleDashboard=Definition.Slug,id=item.Id})});
        }
        catch(UnauthorizedAccessException){return Forbid();}
        catch(EmailTemplateRuleException ex){return BadRequest(new{error=RuleMessage(ex.Message)});}
    }
    public async Task<IActionResult> OnPostDeleteImageAsync(string roleDashboard,Guid id,CancellationToken ct)
    {
        try
        {
            await InitializeAsync(ct);if(roleDashboard!=Definition.Slug)return Forbid();
            await service.DeleteImageAsync(id,ct,IsCompany);
            return new JsonResult(new{deleted=id.ToString("N")});
        }
        catch(UnauthorizedAccessException){return Forbid();}
        catch(EmailTemplateRuleException ex){return BadRequest(new{error=RuleMessage(ex.Message)});}
    }
}
