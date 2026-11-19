using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed class EmailTemplateInput
{
    public string Code {get;set;}="";
    public string? Version {get;set;}
    [StringLength(250)] public string Subject {get;set;}="";
    [StringLength(20000)] public string Body {get;set;}="";
    [StringLength(500)] public string? Reason {get;set;}
    [EmailAddress,StringLength(320)] public string? TestRecipient {get;set;}
    public long? SourceVersionId {get;set;}
    /// <summary>Language version being edited: null/en = the English default, zh-CN or ms.</summary>
    [StringLength(10)] public string? Culture {get;set;}
}
public sealed record EmailTemplateState(EmailTemplateDefinition Definition,SystemEmailTemplate? Head,SystemEmailTemplateVersion? Draft,
    SystemEmailTemplateVersion? Published,IReadOnlyList<SystemEmailTemplateVersion> History,int HistoryCount);

public sealed partial class EmailTemplateAdminService(HrmsDbContext db,INavigationPermissionService navigation,IHttpContextAccessor http,RecruitmentMessaging messaging,EmailTemplateRenderer? templates=null,Microsoft.AspNetCore.DataProtection.IDataProtectionProvider? protection=null)
{
    private EmailTemplateRenderer Templates=>templates??new(db,Microsoft.Extensions.Logging.Abstractions.NullLogger<EmailTemplateRenderer>.Instance,protection);
    public const string Slug="email-templates";
    public const string CompanySlug="company-email-templates";
    private ClaimsPrincipal User=>http.HttpContext?.User??new();
    private long Actor=>long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:throw new UnauthorizedAccessException();
    private long? ScopeCompany(bool companyScope)
    {
        if(!companyScope)return null;
        if(!db.CompanyAuthorizationEnabled || User.GetCompanyId() is not long id || id<=0)throw new UnauthorizedAccessException();
        return id;
    }
    public async Task<ModuleAccess> AccessAsync(CancellationToken ct=default,bool companyScope=false)
    {
        _=ScopeCompany(companyScope);
        if(User.Identity?.IsAuthenticated!=true||!await db.Users.AsNoTracking().AnyAsync(u=>u.Id==Actor&&u.IsActive&&u.DeletedAt==null&&u.LockedAt==null,ct))throw new UnauthorizedAccessException();
        var access=await navigation.GetModuleAccessAsync(User,companyScope?CompanySlug:Slug,ct);
        if(access==null||access.ModuleCode!=(companyScope?"EMAIL_TEMPLATES_COMPANY":"EMAIL_TEMPLATES")||
            (!companyScope&&access.DataScope!="ORGANIZATION")||
            !await db.Modules.AsNoTracking().AnyAsync(m=>m.Id==access.ModuleId&&m.WorkspaceScope==(companyScope?"COMPANY":"SYSTEM")&&m.IsActive&&m.DeletedAt==null,ct))throw new UnauthorizedAccessException();
        return access;
    }
    public async Task<EmailTemplateState> ReadAsync(string code,int historyPage=1,CancellationToken ct=default,bool companyScope=false,string? culture=null)
    {
        await AccessAsync(ct,companyScope);var definition=EmailTemplateCatalog.Find(code);var company=ScopeCompany(companyScope);var headCode=EmailTemplateRenderer.HeadCode(code,culture);
        var head=await db.Set<SystemEmailTemplate>().AsNoTracking().SingleOrDefaultAsync(x=>x.Code==headCode&&x.CompanyId==company,ct);
        if(head==null)return new(definition,null,null,null,[],0);
        var versions=db.Set<SystemEmailTemplateVersion>().AsNoTracking().Where(v=>v.TemplateId==head.Id);
        var count=await versions.CountAsync(ct);historyPage=Math.Clamp(historyPage,1,Math.Max(1,(count+19)/20));
        return new(definition,head,await versions.SingleOrDefaultAsync(v=>v.Id==head.DraftVersionId,ct),await versions.SingleOrDefaultAsync(v=>v.Id==head.PublishedVersionId,ct),
            await versions.OrderByDescending(v=>v.VersionNo).Skip((historyPage-1)*20).Take(20).ToListAsync(ct),count);
    }
    public async Task<IReadOnlyList<SystemEmailTemplate>> ListAsync(CancellationToken ct=default,bool companyScope=false)
    {await AccessAsync(ct,companyScope);var company=ScopeCompany(companyScope);return await db.Set<SystemEmailTemplate>().AsNoTracking().Where(x=>x.CompanyId==company).ToListAsync(ct);}
    public async Task<(string Subject,string Body)> GlobalReferenceAsync(string code,CancellationToken ct=default,string? culture=null)
    {
        await AccessAsync(ct,true);var d=EmailTemplateCatalog.Find(code);
        async Task<SystemEmailTemplateVersion?> Published(string headCode)=>await (from h in db.Set<SystemEmailTemplate>().AsNoTracking() join v in db.Set<SystemEmailTemplateVersion>().AsNoTracking() on h.PublishedVersionId equals v.Id
            where h.Code==headCode&&h.CompanyId==null&&v.TemplateId==h.Id select v).SingleOrDefaultAsync(ct);
        // Same order as delivery: global language version, built-in translation, then the English chain.
        if(EmailLanguage.NonDefault(culture) is {} language)
        {
            if(await Published(EmailTemplateRenderer.HeadCode(code,language)) is {} translated)return (translated.Subject,translated.Body);
            if(await Templates.BuiltInAsync(code,language,ct) is {} builtIn)return builtIn;
        }
        var version=await Published(code);
        return (version?.Subject??d.Subject,version?.Body??d.Body);
    }
    /// <summary>Built-in wording for a language version (the built-in translation, or English when none is installed).</summary>
    public async Task<(string Subject,string Body)> BuiltInAsync(string code,string? culture,CancellationToken ct=default)
    {
        var d=EmailTemplateCatalog.Find(code);
        return await Templates.BuiltInAsync(code,culture,ct)??(d.Subject,d.Body);
    }

    public async Task SaveAsync(string action,EmailTemplateInput input,CancellationToken ct=default,bool companyScope=false)
    {
        Validator.ValidateObject(input,new ValidationContext(input),true);var definition=EmailTemplateCatalog.Find(input.Code);
        void Demand(ModuleAccess a,string operation)
        {if(!(operation is "publish" or "revert"?a.CanApprove:operation is "draft" or "restore" or "rollback" or "test" or "customize"&&a.CanEdit)
            || (!companyScope&&operation is "revert" or "customize"))throw new UnauthorizedAccessException();}
        Demand(await AccessAsync(ct,companyScope),action);var templateCompany=ScopeCompany(companyScope);
        var culture=EmailLanguage.NonDefault(input.Culture);var headCode=EmailTemplateRenderer.HeadCode(input.Code,culture);
        var builtIn=culture==null?(definition.Subject,definition.Body):await BuiltInAsync(input.Code,culture,ct);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async()=>
        {
            db.ChangeTracker.Clear();await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            Demand(await AccessAsync(ct,companyScope),action);
            var head=await db.Set<SystemEmailTemplate>().SingleOrDefaultAsync(x=>x.Code==headCode&&x.CompanyId==templateCompany,ct);
            if(head!=null)CheckVersion(head.RowVersion,input.Version);
            else if(!string.IsNullOrEmpty(input.Version))throw new EmailTemplateRuleException("This template changed. Refresh before saving.");
            if(action=="test")
            {
                EmailTemplateRenderer.Validate(definition,input.Subject,input.Body);
                await EnsureImagesInScopeAsync(input.Body,templateCompany,ct);
                if(string.IsNullOrWhiteSpace(input.TestRecipient)||input.TestRecipient.Any(char.IsControl)||
                    !System.Net.Mail.MailAddress.TryCreate(input.TestRecipient,out var recipient)||recipient.Address!=input.TestRecipient.Trim())throw new EmailTemplateRuleException("Enter one valid test email address.");
                var prefix=$"template-test:{Actor}:";var since=DateTimeOffset.UtcNow.AddMinutes(-1);
                if(await db.Set<RecruitmentEmail>().AnyAsync(m=>m.TemplateCode=="EMAIL_TEMPLATE_TEST"&&m.DeduplicationKey.StartsWith(prefix)&&m.CreatedAt>=since,ct))
                    throw new EmailTemplateRuleException("Wait one minute before requesting another test email.");
                var companyName=templateCompany.HasValue?await db.Companies.Where(c=>c.Id==templateCompany).Select(c=>c.CompanyName).SingleAsync(ct):null;
                var inlineImages=await Templates.LoadInlineImagesAsync(EmailTemplateRenderer.ImageIds(input.Body),templateCompany,ct);
                var rendered=EmailTemplateRenderer.Render(definition,input.Subject,input.Body,EmailTemplateCatalog.Sample(definition,companyName),null,culture,inlineImages,embedAsDataUri:false);
                var imageIds=rendered.Images is{Count:>0}?rendered.Images.Select(x=>x.Id).ToArray():null;
                var company=User.GetCompanyId()??await db.Companies.Where(c=>c.IsActive&&c.DeletedAt==null).OrderBy(c=>c.Id).Select(c=>c.Id).FirstOrDefaultAsync(ct);
                if(company==0)throw new UnauthorizedAccessException();
                await messaging.QueueAsync(company,null,"EMAIL_TEMPLATE_TEST",prefix+Guid.NewGuid().ToString("N"),
                    new(input.TestRecipient.Trim(),Loc.For(culture,"[TEST · fictional data]")+" "+rendered.Subject,rendered.Text,Html:rendered.Html,InlineImageIds:imageIds),ct);
                Audit(action,head?.Id??0,new{Code=headCode,operation=action,outcome="Queued",sampleOnly=true},templateCompany);
            }
            else
            {
                if(head==null)
                {
                    if(action is "publish" or "rollback" or "revert")throw new EmailTemplateRuleException("Save a draft before publishing or selecting history.");
                    head=new(){Code=headCode,CompanyId=templateCompany,UpdatedAt=DateTimeOffset.UtcNow,UpdatedBy=Actor};db.Add(head);await db.SaveChangesAsync(ct);
                }
                if(action=="revert")
                {
                    if(string.IsNullOrWhiteSpace(input.Reason))throw new EmailTemplateRuleException("Enter a reason for reverting to global wording.");
                    var previous=head.PublishedVersionId;head.PublishedVersionId=null;head.DraftVersionId=null;
                    Audit(action,head.Id,new{Code=headCode,operation=action,oldVersionId=previous,reason=input.Reason.Trim(),outcome="Succeeded"},templateCompany);
                }
                else if(action=="publish")
                {
                    var draft=await db.Set<SystemEmailTemplateVersion>().AsNoTracking().SingleOrDefaultAsync(v=>v.Id==head.DraftVersionId&&v.TemplateId==head.Id,ct)
                        ??throw new EmailTemplateRuleException("There is no saved draft to publish.");
                    EmailTemplateRenderer.Validate(definition,draft.Subject,draft.Body);
                    await EnsureImagesInScopeAsync(draft.Body,templateCompany,ct);
                    if(string.IsNullOrWhiteSpace(input.Reason))throw new EmailTemplateRuleException("Enter a reason for publishing this change.");
                    var old=head.PublishedVersionId;
                    var oldNumber=await db.Set<SystemEmailTemplateVersion>().Where(v=>v.Id==old&&v.TemplateId==head.Id).Select(v=>(int?)v.VersionNo).SingleOrDefaultAsync(ct);
                    head.PublishedVersionId=draft.Id;head.DraftVersionId=null;
                    Audit(action,head.Id,new{Code=headCode,operation=action,oldVersion=oldNumber,newVersion=draft.VersionNo,versionId=draft.Id,reason=input.Reason.Trim(),outcome="Succeeded"},templateCompany);
                }
                else
                {
                    var subject=input.Subject;var body=input.Body;var defaults=action=="restore";
                    if(action=="customize")
                    {
                        if(head.DraftVersionId!=null)throw new EmailTemplateRuleException("A draft already exists. Open it to continue editing.");
                        var published=await db.Set<SystemEmailTemplateVersion>().AsNoTracking().SingleOrDefaultAsync(v=>v.Id==head.PublishedVersionId&&v.TemplateId==head.Id,ct);
                        var reference=await GlobalReferenceAsync(input.Code,ct,culture);
                        subject=published?.Subject??reference.Subject;body=published?.Body??reference.Body;
                    }
                    if(defaults){subject=builtIn.Subject;body=builtIn.Body;}
                    if(action=="rollback")
                    {
                        var source=await db.Set<SystemEmailTemplateVersion>().AsNoTracking().SingleOrDefaultAsync(v=>v.Id==input.SourceVersionId&&v.TemplateId==head.Id,ct)
                            ??throw new EmailTemplateRuleException("Choose a revision from this template's history.");
                        subject=source.Subject;body=source.Body;defaults=source.UsesDefault;
                    }
                    EmailTemplateRenderer.Validate(definition,subject,body);
                    await EnsureImagesInScopeAsync(body,templateCompany,ct);
                    var next=(await db.Set<SystemEmailTemplateVersion>().Where(v=>v.TemplateId==head.Id).MaxAsync(v=>(int?)v.VersionNo,ct)??0)+1;
                    var revision=new SystemEmailTemplateVersion{TemplateId=head.Id,VersionNo=next,Subject=subject,Body=body,UsesDefault=defaults,CreatedAt=DateTimeOffset.UtcNow,CreatedBy=Actor};
                    db.Add(revision);await db.SaveChangesAsync(ct);head.DraftVersionId=revision.Id;
                    Audit(action,head.Id,new{Code=headCode,operation=action,newVersion=next,versionId=revision.Id,sourceVersionId=input.SourceVersionId,
                        contentHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subject+"\n"+body))),outcome="Succeeded"},templateCompany);
                }
                head.UpdatedAt=DateTimeOffset.UtcNow;head.UpdatedBy=Actor;
            }
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        });
        if(action=="test")messaging.NotifyOutbox();
    }
    private void Audit(string action,long id,object metadata,long? company)=>db.AuditLogs.Add(new AuditLog{UserId=Actor,CompanyId=company,EntityType=company.HasValue?"CompanyEmailTemplate":"EmailTemplate",EntityId=id==0?null:id,
        ActionTypeId=159,ActionDescription="Email templates: "+action,MetadataJson=JsonSerializer.Serialize(metadata),CreatedAt=DateTimeOffset.UtcNow,
        RequestId=http.HttpContext?.TraceIdentifier,IpAddress=http.HttpContext?.Connection.RemoteIpAddress?.ToString()});
    private static void CheckVersion(byte[] actual,string? value)
    {
        if(value?.Length!=12)throw new EmailTemplateRuleException("Refresh this template before saving.");
        byte[] version;try{version=Convert.FromBase64String(value??"");}catch(FormatException){throw new EmailTemplateRuleException("Refresh this template before saving.");}
        if(!actual.SequenceEqual(version))throw new EmailTemplateRuleException("This template changed. Refresh before saving; your older draft cannot overwrite it.");
    }
}
