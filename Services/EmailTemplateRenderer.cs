using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class EmailTemplateRuleException(string message):Exception(message);
public sealed record RenderedTemplate(string Subject,string Text,string Html,long? VersionId=null);
public sealed record EmailTemplatePin(long? VersionId,string? DefaultSubject,string? DefaultBody);

public sealed class EmailTemplateRenderer(HrmsDbContext db,ILogger<EmailTemplateRenderer> log)
{
    public async Task<long?> PublishedVersionAsync(string code,CancellationToken ct=default,long? companyId=null)
    {
        return (await ResolveAsync(code,companyId,ct))?.Id;
    }
    public async Task<EmailTemplatePin> PinAsync(string code,long? companyId,CancellationToken ct=default)
    {
        var version=await ResolveAsync(code,companyId,ct);var definition=EmailTemplateCatalog.Find(code);
        return new(version?.Id,version==null?definition.Subject:null,version==null?definition.Body:null);
    }
    private async Task<SystemEmailTemplateVersion?> ResolveAsync(string code,long? companyId,CancellationToken ct)
    {
        var definition=EmailTemplateCatalog.Find(code);
        try
        {
            var versions=await (from head in db.Set<SystemEmailTemplate>().AsNoTracking()
                join version in db.Set<SystemEmailTemplateVersion>().AsNoTracking() on head.PublishedVersionId equals version.Id
                where head.Code==code && version.TemplateId==head.Id && (head.CompanyId==null || (companyId!=null && head.CompanyId==companyId))
                orderby head.CompanyId==null ? 1 : 0 select version).ToListAsync(ct);
            foreach(var version in versions)
            {
                try { Validate(definition,version.Subject,version.Body);return version; }
                catch(EmailTemplateRuleException){log.LogWarning("Invalid published email template {Code}; trying fallback.",code);}
            }
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {log.LogWarning("Email template {Code} unavailable ({FailureType}); using built-in content.",code,ex.GetType().Name);}
        return null;
    }
    public async Task<RenderedTemplate> RenderPinnedAsync(string code,long? versionId,IReadOnlyDictionary<string,string> values,CancellationToken ct=default,long? companyId=null,string? defaultSubject=null,string? defaultBody=null)
    {
        var definition=EmailTemplateCatalog.Find(code);SystemEmailTemplateVersion? revision=null;
        if(versionId.HasValue)
        {
            try
            {
                revision=await (from version in db.Set<SystemEmailTemplateVersion>().AsNoTracking() join head in db.Set<SystemEmailTemplate>().AsNoTracking() on version.TemplateId equals head.Id
                    where head.Code==code&&version.Id==versionId && (head.CompanyId==null || (companyId!=null && head.CompanyId==companyId)) select version).SingleOrDefaultAsync(ct);
                if(revision==null)throw new EmailTemplateRuleException("The pinned email revision does not belong to this company and template.");
                if(revision!=null)Validate(definition,revision.Subject,revision.Body);
            }
            catch(Exception ex) when(ex is not OperationCanceledException and not EmailTemplateRuleException){log.LogWarning("Pinned email template {Code} unavailable ({FailureType}).",code,ex.GetType().Name);throw;}
        }
        return Render(definition,revision?.Subject??defaultSubject??definition.Subject,revision?.Body??defaultBody??definition.Body,values,revision?.Id);
    }
    public async Task<RenderedTemplate> RenderAsync(string code,IReadOnlyDictionary<string,string> values,CancellationToken ct=default,long? companyId=null)
    {
        var definition=EmailTemplateCatalog.Find(code);
        var revision=await ResolveAsync(code,companyId,ct);
        return Render(definition,revision?.Subject??definition.Subject,revision?.Body??definition.Body,values,revision?.Id);
    }

    public static void Validate(EmailTemplateDefinition definition,string subject,string body)
    {
        if(string.IsNullOrWhiteSpace(subject)||subject.Length>250||subject.Any(char.IsControl))throw new EmailTemplateRuleException("Enter a single-line subject of up to 250 characters.");
        if(string.IsNullOrWhiteSpace(body)||body.Length>20000||body.Any(c=>char.IsControl(c)&&c is not ('\n' or '\r' or '\t')))throw new EmailTemplateRuleException("Enter a message of up to 20,000 characters without control characters.");
        var tokens=EmailTemplateCatalog.Tokens(subject+"\n"+body).ToArray();
        if(tokens.Except(definition.Variables,StringComparer.Ordinal).Any())throw new EmailTemplateRuleException("Use only the supported placeholders shown for this template (names are case-sensitive).");
        var remaining=EmailTemplateCatalog.Token.Replace(subject+"\n"+body,"");
        if(remaining.Contains("{{")||remaining.Contains("}}"))throw new EmailTemplateRuleException("A placeholder is incomplete. Use the format {{PlaceholderName}}.");
        foreach(var required in definition.Required)
            if(!EmailTemplateCatalog.Tokens(body).Contains(required))throw new EmailTemplateRuleException("Keep the required {{"+required+"}} placeholder in the message.");
        var privateFields=new[]{"ActionLink","MeetingLink","UpdateDetails","ReviewInstructions","DecisionReason","LoginInstructions","Salary","TaskDescription"};
        if(EmailTemplateCatalog.Tokens(subject).Intersect(privateFields).Any())throw new EmailTemplateRuleException("Private links, salary and long workflow content cannot be used in email subjects.");
        foreach(var link in new[]{"ActionLink","MeetingLink"}.Where(x=>tokens.Contains(x)))
        {
            if(EmailTemplateCatalog.Tokens(body).Count(x=>x==link)!=1)throw new EmailTemplateRuleException("Use {{"+link+"}} exactly once in the message.");
            if(!body.Replace("\r","").Split('\n').Any(line=>line.Trim()=="{{"+link+"}}" || (link=="MeetingLink"&&line.Trim()=="Meeting: {{MeetingLink}}")))
                throw new EmailTemplateRuleException("Keep {{"+link+"}} on its own line so the system link remains usable.");
        }
    }

    public static RenderedTemplate Render(EmailTemplateDefinition definition,string subject,string body,IReadOnlyDictionary<string,string> values,long? versionId=null)
    {
        Validate(definition,subject,body);
        string Value(string key)=>values.TryGetValue(key,out var value)?value:throw new EmailTemplateRuleException("Required email data is unavailable: "+key+".");
        string Fill(string text,bool html)=>EmailTemplateCatalog.Token.Replace(text,m=>
        {
            var key=m.Groups[1].Value;var value=Value(key);
            if(!html)return value;
            if(key is "ActionLink" or "MeetingLink" && !string.IsNullOrWhiteSpace(value))
            {
                if(!SafeLink(value))throw new EmailTemplateRuleException("A system-generated email link is invalid.");
                var encodedUrl = WebUtility.HtmlEncode(value);
                if (key == "ActionLink")
                {
                    var buttonLabel = definition.Code is "WELCOME" or "PASSWORD_SETUP" ? "Set Up HRMS Password"
                        : definition.Code == "PASSWORD_RESET" ? "Reset HRMS Password"
                        : "Open Secure Link";
                    return "<div style=\"margin:14px 0 8px\"><a style=\"display:inline-block;padding:12px 24px;background:#4338ca;color:#ffffff;text-decoration:none;border-radius:8px;font-weight:600;font-size:14px\" href=\"" + encodedUrl + "\">" + buttonLabel + "</a></div>"
                        + "<div style=\"font-size:12px;color:#64748b\">Or copy and paste this link into your browser:<br><a style=\"color:#4338ca;overflow-wrap:anywhere\" href=\"" + encodedUrl + "\">" + encodedUrl + "</a></div>";
                }
                return "<a style=\"color:#4338ca;overflow-wrap:anywhere\" href=\"" + encodedUrl + "\">" + encodedUrl + "</a>";
            }
            return WebUtility.HtmlEncode(value).Replace("\r","").Replace("\n","<br>");
        });
        var renderedSubject=Regex.Replace(Fill(subject,false),@"[\r\n\x00-\x1F\x7F]+"," ");
        if(renderedSubject.Length>998)renderedSubject=renderedSubject[..998];
        var text=Fill(body.Replace("**","").Replace("*",""),false);
        var content=new StringBuilder();var list=false;
        foreach(var raw in body.Replace("\r","").Split('\n'))
        {
            var bullet=raw.StartsWith("- ",StringComparison.Ordinal);
            if(bullet&&!list){content.Append("<ul style=\"padding-left:24px\">");list=true;}
            if(!bullet&&list){content.Append("</ul>");list=false;}
            var encoded=WebUtility.HtmlEncode(bullet?raw[2..]:raw);
            encoded=Regex.Replace(encoded,@"\*\*([^*\n]+)\*\*","<strong>$1</strong>",RegexOptions.None,TimeSpan.FromMilliseconds(100));
            encoded=Regex.Replace(encoded,@"(?<!\*)\*([^*\n]+)\*(?!\*)","<em>$1</em>",RegexOptions.None,TimeSpan.FromMilliseconds(100));
            content.Append(bullet?"<li>":"<div style=\"min-height:1em\">").Append(Fill(encoded,true)).Append(bullet?"</li>":"</div>");
        }
        if(list)content.Append("</ul>");
        var html="<!doctype html><html><head><meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\"></head>"+
            "<body style=\"margin:0;padding:24px;background:#f4f5fb;font-family:Arial,sans-serif;color:#1c2431\"><main style=\"max-width:640px;margin:auto;background:white;border:1px solid #e4e7ef;border-radius:16px;padding:28px;line-height:1.65;overflow-wrap:anywhere\">"+
            content+"</main></body></html>";
        return new(renderedSubject,text,html,versionId);
    }
    private static bool SafeLink(string value)=>!value.Any(char.IsControl)&&(value.StartsWith("{{RECRUITMENT_PUBLIC_URL}}/",StringComparison.Ordinal)||
        Uri.TryCreate(value,UriKind.Absolute,out var uri)&&uri.Scheme is "https" or "http"&&string.IsNullOrEmpty(uri.UserInfo));
}
