using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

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
}
public sealed record EmailTemplateState(EmailTemplateDefinition Definition,SystemEmailTemplate? Head,SystemEmailTemplateVersion? Draft,
    SystemEmailTemplateVersion? Published,IReadOnlyList<SystemEmailTemplateVersion> History,int HistoryCount);

public sealed class EmailTemplateAdminService(HrmsDbContext db,INavigationPermissionService navigation,IHttpContextAccessor http,RecruitmentMessaging messaging)
{
    public const string Slug="email-templates";
    private ClaimsPrincipal User=>http.HttpContext?.User??new();
    private long Actor=>long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:throw new UnauthorizedAccessException();
    public async Task<ModuleAccess> AccessAsync(CancellationToken ct=default)
    {
        if(User.Identity?.IsAuthenticated!=true||!await db.Users.AsNoTracking().AnyAsync(u=>u.Id==Actor&&u.IsActive&&u.DeletedAt==null&&u.LockedAt==null,ct))throw new UnauthorizedAccessException();
        var access=await navigation.GetModuleAccessAsync(User,Slug,ct);
        if(access==null||access.ModuleCode!="EMAIL_TEMPLATES"||access.DataScope!="ORGANIZATION"||
            !await db.Modules.AsNoTracking().AnyAsync(m=>m.Id==access.ModuleId&&m.WorkspaceScope=="SYSTEM"&&m.IsActive&&m.DeletedAt==null,ct))throw new UnauthorizedAccessException();
        return access;
    }
    public async Task<EmailTemplateState> ReadAsync(string code,int historyPage=1,CancellationToken ct=default)
    {
        await AccessAsync(ct);var definition=EmailTemplateCatalog.Find(code);
        var head=await db.Set<SystemEmailTemplate>().AsNoTracking().SingleOrDefaultAsync(x=>x.Code==code,ct);
        if(head==null)return new(definition,null,null,null,[],0);
        var versions=db.Set<SystemEmailTemplateVersion>().AsNoTracking().Where(v=>v.TemplateId==head.Id);
        var count=await versions.CountAsync(ct);historyPage=Math.Clamp(historyPage,1,Math.Max(1,(count+19)/20));
        return new(definition,head,await versions.SingleOrDefaultAsync(v=>v.Id==head.DraftVersionId,ct),await versions.SingleOrDefaultAsync(v=>v.Id==head.PublishedVersionId,ct),
            await versions.OrderByDescending(v=>v.VersionNo).Skip((historyPage-1)*20).Take(20).ToListAsync(ct),count);
    }
    public async Task<IReadOnlyList<SystemEmailTemplate>> ListAsync(CancellationToken ct=default)
    {await AccessAsync(ct);return await db.Set<SystemEmailTemplate>().AsNoTracking().ToListAsync(ct);}

    public async Task SaveAsync(string action,EmailTemplateInput input,CancellationToken ct=default)
    {
        Validator.ValidateObject(input,new ValidationContext(input),true);var definition=EmailTemplateCatalog.Find(input.Code);
        static void Demand(ModuleAccess a,string action)
        {if(!(action=="publish"?a.CanApprove:action is "draft" or "restore" or "rollback" or "test"&&a.CanEdit))throw new UnauthorizedAccessException();}
        Demand(await AccessAsync(ct),action);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async()=>
        {
            db.ChangeTracker.Clear();await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            Demand(await AccessAsync(ct),action);
            var head=await db.Set<SystemEmailTemplate>().SingleOrDefaultAsync(x=>x.Code==input.Code,ct);
            if(head!=null)CheckVersion(head.RowVersion,input.Version);
            else if(!string.IsNullOrEmpty(input.Version))throw new EmailTemplateRuleException("This template changed. Refresh before saving.");
            if(action=="test")
            {
                EmailTemplateRenderer.Validate(definition,input.Subject,input.Body);
                if(string.IsNullOrWhiteSpace(input.TestRecipient)||input.TestRecipient.Any(char.IsControl)||
                    !System.Net.Mail.MailAddress.TryCreate(input.TestRecipient,out var recipient)||recipient.Address!=input.TestRecipient.Trim())throw new EmailTemplateRuleException("Enter one valid test email address.");
                var prefix=$"template-test:{Actor}:";var since=DateTimeOffset.UtcNow.AddMinutes(-1);
                if(await db.Set<RecruitmentEmail>().AnyAsync(m=>m.TemplateCode=="EMAIL_TEMPLATE_TEST"&&m.DeduplicationKey.StartsWith(prefix)&&m.CreatedAt>=since,ct))
                    throw new EmailTemplateRuleException("Wait one minute before requesting another test email.");
                var rendered=EmailTemplateRenderer.Render(definition,input.Subject,input.Body,EmailTemplateCatalog.Sample(definition));
                var company=User.GetCompanyId()??await db.Companies.Where(c=>c.IsActive&&c.DeletedAt==null).OrderBy(c=>c.Id).Select(c=>c.Id).FirstOrDefaultAsync(ct);
                if(company==0)throw new UnauthorizedAccessException();
                await messaging.QueueAsync(company,null,"EMAIL_TEMPLATE_TEST",prefix+Guid.NewGuid().ToString("N"),
                    new(input.TestRecipient.Trim(),"[TEST · fictional data] "+rendered.Subject,rendered.Text,Html:rendered.Html),ct);
                Audit(action,head?.Id??0,new{Code=input.Code,operation=action,outcome="Queued",sampleOnly=true});
            }
            else
            {
                if(head==null)
                {
                    if(action=="publish"||action=="rollback")throw new EmailTemplateRuleException("Save a draft before publishing or selecting history.");
                    head=new(){Code=input.Code,UpdatedAt=DateTimeOffset.UtcNow,UpdatedBy=Actor};db.Add(head);await db.SaveChangesAsync(ct);
                }
                if(action=="publish")
                {
                    var draft=await db.Set<SystemEmailTemplateVersion>().AsNoTracking().SingleOrDefaultAsync(v=>v.Id==head.DraftVersionId&&v.TemplateId==head.Id,ct)
                        ??throw new EmailTemplateRuleException("There is no saved draft to publish.");
                    EmailTemplateRenderer.Validate(definition,draft.Subject,draft.Body);
                    if(string.IsNullOrWhiteSpace(input.Reason))throw new EmailTemplateRuleException("Enter a reason for publishing this system-wide change.");
                    var old=head.PublishedVersionId;
                    var oldNumber=await db.Set<SystemEmailTemplateVersion>().Where(v=>v.Id==old&&v.TemplateId==head.Id).Select(v=>(int?)v.VersionNo).SingleOrDefaultAsync(ct);
                    head.PublishedVersionId=draft.Id;head.DraftVersionId=null;
                    Audit(action,head.Id,new{Code=input.Code,operation=action,oldVersion=oldNumber,newVersion=draft.VersionNo,versionId=draft.Id,reason=input.Reason.Trim(),outcome="Succeeded"});
                }
                else
                {
                    var subject=input.Subject;var body=input.Body;var defaults=action=="restore";
                    if(defaults){subject=definition.Subject;body=definition.Body;}
                    if(action=="rollback")
                    {
                        var source=await db.Set<SystemEmailTemplateVersion>().AsNoTracking().SingleOrDefaultAsync(v=>v.Id==input.SourceVersionId&&v.TemplateId==head.Id,ct)
                            ??throw new EmailTemplateRuleException("Choose a revision from this template's history.");
                        subject=source.Subject;body=source.Body;defaults=source.UsesDefault;
                    }
                    EmailTemplateRenderer.Validate(definition,subject,body);
                    var next=(await db.Set<SystemEmailTemplateVersion>().Where(v=>v.TemplateId==head.Id).MaxAsync(v=>(int?)v.VersionNo,ct)??0)+1;
                    var revision=new SystemEmailTemplateVersion{TemplateId=head.Id,VersionNo=next,Subject=subject,Body=body,UsesDefault=defaults,CreatedAt=DateTimeOffset.UtcNow,CreatedBy=Actor};
                    db.Add(revision);await db.SaveChangesAsync(ct);head.DraftVersionId=revision.Id;
                    Audit(action,head.Id,new{Code=input.Code,operation=action,newVersion=next,versionId=revision.Id,sourceVersionId=input.SourceVersionId,
                        contentHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subject+"\n"+body))),outcome="Succeeded"});
                }
                head.UpdatedAt=DateTimeOffset.UtcNow;head.UpdatedBy=Actor;
            }
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        });
    }
    private void Audit(string action,long id,object metadata)=>db.AuditLogs.Add(new AuditLog{UserId=Actor,CompanyId=null,EntityType="EmailTemplate",EntityId=id==0?null:id,
        ActionTypeId=159,ActionDescription="Email templates: "+action,MetadataJson=JsonSerializer.Serialize(metadata),CreatedAt=DateTimeOffset.UtcNow,
        RequestId=http.HttpContext?.TraceIdentifier,IpAddress=http.HttpContext?.Connection.RemoteIpAddress?.ToString()});
    private static void CheckVersion(byte[] actual,string? value)
    {
        if(value?.Length!=12)throw new EmailTemplateRuleException("Refresh this template before saving.");
        byte[] version;try{version=Convert.FromBase64String(value??"");}catch(FormatException){throw new EmailTemplateRuleException("Refresh this template before saving.");}
        if(!actual.SequenceEqual(version))throw new EmailTemplateRuleException("This template changed. Refresh before saving; your older draft cannot overwrite it.");
    }
}
