using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class EmailTemplateRuleException(string message):Exception(message);
public sealed record RenderedTemplate(string Subject,string Text,string Html,long? VersionId=null,IReadOnlyList<EmailInlineImage>? Images=null);
public sealed record EmailTemplatePin(long? VersionId,string? DefaultSubject,string? DefaultBody);

public sealed class EmailTemplateRenderer(HrmsDbContext db,ILogger<EmailTemplateRenderer> log,Microsoft.AspNetCore.DataProtection.IDataProtectionProvider? protection=null)
{
    // Language versions are separate template identities whose code carries the culture
    // ("PASSWORD_RESET:zh-CN"), so they get their own drafts, publishing and immutable history
    // without changing the template tables. The plain code is the English/default version.
    public const string LanguageSeparator=":";
    public static string HeadCode(string code,string? culture)=>EmailLanguage.NonDefault(culture) is {} language?code+LanguageSeparator+language:code;

    public async Task<long?> PublishedVersionAsync(string code,CancellationToken ct=default,long? companyId=null,string? culture=null)
    {
        return (await ResolveAsync(code,companyId,culture,ct)).VersionId;
    }
    public async Task<EmailTemplatePin> PinAsync(string code,long? companyId,CancellationToken ct=default,string? culture=null)
    {
        var resolved=await ResolveAsync(code,companyId,culture,ct);
        return new(resolved.VersionId,resolved.VersionId==null?resolved.Subject:null,resolved.VersionId==null?resolved.Body:null);
    }
    private sealed record Resolved(long? VersionId,string Subject,string Body);
    // Recipient language first (company, then global, then the built-in translation), then the
    // English/default chain exactly as before.
    private async Task<Resolved> ResolveAsync(string code,long? companyId,string? culture,CancellationToken ct)
    {
        var definition=EmailTemplateCatalog.Find(code);
        if(EmailLanguage.NonDefault(culture) is {} language)
        {
            var translated=await PublishedAsync(definition,HeadCode(code,language),companyId,ct);
            if(translated!=null)return new(translated.Id,translated.Subject,translated.Body);
            if(await BuiltInAsync(code,language,ct) is {} builtIn)return new(null,builtIn.Subject,builtIn.Body);
        }
        var version=await PublishedAsync(definition,code,companyId,ct);
        return version==null?new(null,definition.Subject,definition.Body):new(version.Id,version.Subject,version.Body);
    }
    private async Task<SystemEmailTemplateVersion?> PublishedAsync(EmailTemplateDefinition definition,string headCode,long? companyId,CancellationToken ct)
    {
        try
        {
            var versions=await (from head in db.Set<SystemEmailTemplate>().AsNoTracking()
                join version in db.Set<SystemEmailTemplateVersion>().AsNoTracking() on head.PublishedVersionId equals version.Id
                where head.Code==headCode && version.TemplateId==head.Id && (head.CompanyId==null || (companyId!=null && head.CompanyId==companyId))
                orderby head.CompanyId==null ? 1 : 0 select version).ToListAsync(ct);
            foreach(var version in versions)
            {
                try { Validate(definition,version.Subject,version.Body);return version; }
                catch(EmailTemplateRuleException){log.LogWarning("Invalid published email template {Code}; trying fallback.",headCode);}
            }
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {log.LogWarning("Email template {Code} unavailable ({FailureType}); using built-in content.",headCode,ex.GetType().Name);}
        return null;
    }

    // Built-in Chinese/Malay wording seeded by Database/190_EmailTemplateLanguages.sql. Cached briefly;
    // when the table is missing (migration not run) there are no translations and English is used.
    private static readonly SemaphoreSlim BuiltInLock=new(1,1);
    private static IReadOnlyDictionary<string,(string Subject,string Body)>? builtInCache;
    private static DateTimeOffset builtInExpires;
    /// <summary>The built-in wording of a template in a language other than English, or null when none is installed.</summary>
    public async Task<(string Subject,string Body)?> BuiltInAsync(string code,string? culture,CancellationToken ct=default)
    {
        if(EmailLanguage.NonDefault(culture) is not {} language)return null;
        var map=await BuiltInMapAsync(ct);
        return map.TryGetValue(code+LanguageSeparator+language,out var value)?value:null;
    }
    private async Task<IReadOnlyDictionary<string,(string Subject,string Body)>> BuiltInMapAsync(CancellationToken ct)
    {
        if(builtInCache is {} cached && DateTimeOffset.UtcNow<builtInExpires)return cached;
        await BuiltInLock.WaitAsync(ct);
        try
        {
            if(builtInCache is {} again && DateTimeOffset.UtcNow<builtInExpires)return again;
            var map=new Dictionary<string,(string Subject,string Body)>(StringComparer.Ordinal);
            await EmailLanguage.ReadAsync(db,"""
                IF OBJECT_ID(N'dbo.system_email_template_defaults', N'U') IS NOT NULL
                    SELECT code, culture, subject, body FROM dbo.system_email_template_defaults;
                """,[],reader=>
            {
                var code=reader.GetString(0);var language=EmailLanguage.NonDefault(reader.GetString(1));
                var definition=EmailTemplateCatalog.All.SingleOrDefault(d=>d.Code==code);
                if(definition==null||language==null)return;
                var subject=reader.GetString(2);var body=reader.GetString(3);
                try{Validate(definition,subject,body);map[code+LanguageSeparator+language]=(subject,body);}
                catch(EmailTemplateRuleException){log.LogWarning("Invalid built-in email template {Code} ({Culture}) ignored.",code,language);}
            },ct);
            builtInCache=map;builtInExpires=DateTimeOffset.UtcNow.Add(map.Count>0?TimeSpan.FromMinutes(10):TimeSpan.FromMinutes(1));
            return map;
        }
        finally{BuiltInLock.Release();}
    }

    private static readonly Regex ImageToken=new(@"\[\[img:([a-f0-9]{32})(?::([0-9]+))?\]\]",RegexOptions.Compiled);
    private static readonly Regex SizeBlock=new(@"\[size:([0-9]+)\]([^\n]*?)\[/size\]",RegexOptions.Compiled,TimeSpan.FromMilliseconds(100));
    private const string ImageProtectorPurpose="HRMS.EmailTemplateImages.v1";

    public static IReadOnlyList<Guid> ImageIds(string? text)
    {
        if(string.IsNullOrEmpty(text))return [];
        var list=new List<Guid>();var seen=new HashSet<Guid>();
        foreach(Match m in ImageToken.Matches(text))
            if(Guid.TryParseExact(m.Groups[1].Value,"N",out var id)&&seen.Add(id))list.Add(id);
        return list;
    }

    public async Task<IReadOnlyDictionary<Guid,EmailInlineImage>> LoadInlineImagesAsync(IEnumerable<Guid>? ids,long? companyId,CancellationToken ct=default)
    {
        var requested=ids?.Distinct().ToArray()??[];
        if(requested.Length==0||protection==null)return new Dictionary<Guid,EmailInlineImage>();
        try
        {
            var rows=await db.Set<SystemEmailTemplateImage>().AsNoTracking()
                .Where(x=>requested.Contains(x.Id)&&(x.CompanyId==null||(companyId!=null&&x.CompanyId==companyId)))
                .Select(x=>new{x.Id,x.FileName,x.ContentType,x.Content})
                .ToListAsync(ct);
            var map=new Dictionary<Guid,EmailInlineImage>(rows.Count);
            foreach(var row in rows)
            {
                try
                {
                    var bytes=protection.CreateProtector(ImageProtectorPurpose,row.Id.ToString("N")).Unprotect(row.Content);
                    map[row.Id]=new EmailInlineImage("img_"+row.Id.ToString("N"),row.FileName,row.ContentType,bytes,row.Id);
                }
                catch(Exception ex){log.LogWarning(ex,"Failed to unprotect inline email image {ImageId}.",row.Id);}
            }
            return map;
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            log.LogWarning(ex,"Inline email images could not be loaded.");
            return new Dictionary<Guid,EmailInlineImage>();
        }
    }

    public async Task<RenderedTemplate> RenderPinnedAsync(string code,long? versionId,IReadOnlyDictionary<string,string> values,CancellationToken ct=default,long? companyId=null,string? defaultSubject=null,string? defaultBody=null,string? culture=null)
    {
        var definition=EmailTemplateCatalog.Find(code);SystemEmailTemplateVersion? revision=null;
        if(versionId.HasValue)
        {
            var languagePrefix=code+LanguageSeparator;
            try
            {
                revision=await (from version in db.Set<SystemEmailTemplateVersion>().AsNoTracking() join head in db.Set<SystemEmailTemplate>().AsNoTracking() on version.TemplateId equals head.Id
                    where (head.Code==code||head.Code.StartsWith(languagePrefix))&&version.Id==versionId && (head.CompanyId==null || (companyId!=null && head.CompanyId==companyId)) select version).SingleOrDefaultAsync(ct);
                if(revision==null)throw new EmailTemplateRuleException("The pinned email revision does not belong to this company and template.");
                if(revision!=null)Validate(definition,revision.Subject,revision.Body);
            }
            catch(Exception ex) when(ex is not OperationCanceledException and not EmailTemplateRuleException){log.LogWarning("Pinned email template {Code} unavailable ({FailureType}).",code,ex.GetType().Name);throw;}
        }
        var subject=revision?.Subject??defaultSubject??definition.Subject;
        var body=revision?.Body??defaultBody??definition.Body;
        var inlineImages=await LoadInlineImagesAsync(ImageIds(body),companyId,ct);
        return Render(definition,subject,body,values,revision?.Id,culture,inlineImages,embedAsDataUri:false);
    }
    public async Task<RenderedTemplate> RenderAsync(string code,IReadOnlyDictionary<string,string> values,CancellationToken ct=default,long? companyId=null,string? culture=null)
    {
        var definition=EmailTemplateCatalog.Find(code);
        var resolved=await ResolveAsync(code,companyId,culture,ct);
        var inlineImages=await LoadInlineImagesAsync(ImageIds(resolved.Body),companyId,ct);
        return Render(definition,resolved.Subject,resolved.Body,values,resolved.VersionId,culture,inlineImages,embedAsDataUri:false);
    }
    public async Task<RenderedTemplate> RenderPreviewAsync(EmailTemplateDefinition definition,string subject,string body,IReadOnlyDictionary<string,string> values,long? companyId,string? culture=null,CancellationToken ct=default)
    {
        Validate(definition,subject,body);
        var inlineImages=await LoadInlineImagesAsync(ImageIds(body),companyId,ct);
        return Render(definition,subject,body,values,null,culture,inlineImages,embedAsDataUri:true);
    }

    private static string StripFormatting(string line)=>Regex.Replace(SizeBlock.Replace(line.Trim(),"$2"),@"^[*_~\s]+|[*_~\s]+$","",RegexOptions.None,TimeSpan.FromMilliseconds(100));

    public static void Validate(EmailTemplateDefinition definition,string subject,string body)
    {
        if(string.IsNullOrWhiteSpace(subject)||subject.Length>250||subject.Any(char.IsControl))throw new EmailTemplateRuleException("Enter a single-line subject of up to 250 characters.");
        if(string.IsNullOrWhiteSpace(body)||body.Length>20000||body.Any(c=>char.IsControl(c)&&c is not ('\n' or '\r' or '\t')))throw new EmailTemplateRuleException("Enter a message of up to 20,000 characters without control characters.");
        if(subject.Contains("[[img:",StringComparison.OrdinalIgnoreCase))throw new EmailTemplateRuleException("Inline images cannot be used in email subjects.");
        if(subject.Contains("[size:",StringComparison.OrdinalIgnoreCase)||subject.Contains("[/size]",StringComparison.OrdinalIgnoreCase))throw new EmailTemplateRuleException("Text size tags cannot be used in email subjects.");
        if(ImageToken.Replace(body,"").Contains("[[img:",StringComparison.OrdinalIgnoreCase))throw new EmailTemplateRuleException("An inline image token is invalid. Insert an image from the gallery.");
        foreach(Match m in ImageToken.Matches(body))
            if(m.Groups[2].Success&&(!int.TryParse(m.Groups[2].Value,out var w)||w is <40 or >600))
                throw new EmailTemplateRuleException("Inline image width must be between 40 and 600 pixels.");
        var withoutSizes=SizeBlock.Replace(body,m=>int.TryParse(m.Groups[1].Value,out var sz)&&sz is >=10 and <=36?m.Groups[2].Value:throw new EmailTemplateRuleException("Text size must be between 10 and 36 pixels."));
        if(withoutSizes.Contains("[size:",StringComparison.OrdinalIgnoreCase)||withoutSizes.Contains("[/size]",StringComparison.OrdinalIgnoreCase))
            throw new EmailTemplateRuleException("A text size tag is incomplete. Select text and choose a size from the toolbar.");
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
            if(!body.Replace("\r","").Split('\n').Select(StripFormatting).Any(line=>line=="{{"+link+"}}" || (link=="MeetingLink"&&line=="Meeting: {{MeetingLink}}")))
                throw new EmailTemplateRuleException("Keep {{"+link+"}} on its own line so the system link remains usable.");
        }
    }

    public static RenderedTemplate Render(EmailTemplateDefinition definition,string subject,string body,IReadOnlyDictionary<string,string> values,long? versionId=null,string? culture=null)
        =>Render(definition,subject,body,values,versionId,culture,null,embedAsDataUri:false);

    public static RenderedTemplate Render(EmailTemplateDefinition definition,string subject,string body,IReadOnlyDictionary<string,string> values,long? versionId,string? culture,IReadOnlyDictionary<Guid,EmailInlineImage>? inlineImages,bool embedAsDataUri=false)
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
                    var buttonLabel = definition.Code is "WELCOME" or "PASSWORD_SETUP" ? Loc.For(culture, "Set Up HRMS Password")
                        : definition.Code == "PASSWORD_RESET" ? Loc.For(culture, "Reset HRMS Password")
                        : Loc.For(culture, "Open Secure Link");
                    return "<div style=\"margin:14px 0 8px\"><a style=\"display:inline-block;padding:12px 24px;background:#4338ca;color:#ffffff;text-decoration:none;border-radius:8px;font-weight:600;font-size:14px\" href=\"" + encodedUrl + "\">" + buttonLabel + "</a></div>"
                        + "<div style=\"font-size:12px;color:#64748b\">" + WebUtility.HtmlEncode(Loc.For(culture, "Or copy and paste this link into your browser:")) + "<br><a style=\"color:#4338ca;overflow-wrap:anywhere\" href=\"" + encodedUrl + "\">" + encodedUrl + "</a></div>";
                }
                return "<a style=\"color:#4338ca;overflow-wrap:anywhere\" href=\"" + encodedUrl + "\">" + encodedUrl + "</a>";
            }
            return WebUtility.HtmlEncode(value).Replace("\r","").Replace("\n","<br>");
        });
        var usedImages=new List<EmailInlineImage>();var seenImages=new HashSet<Guid>();
        string FillImagesHtml(string lineHtml)=>ImageToken.Replace(lineHtml,m=>
        {
            if(inlineImages==null||!Guid.TryParseExact(m.Groups[1].Value,"N",out var id)||!inlineImages.TryGetValue(id,out var img))return "";
            if(seenImages.Add(id))usedImages.Add(img);
            var src=embedAsDataUri?"data:"+img.ContentType+";base64,"+Convert.ToBase64String(img.Content):"cid:"+img.ContentId;
            if(m.Groups[2].Success&&int.TryParse(m.Groups[2].Value,out var customWidth)&&customWidth is >=40 and <=600)
                return "<img src=\""+src+"\" alt=\""+WebUtility.HtmlEncode(img.FileName)+"\" width=\""+customWidth+"\" style=\"display:block;width:"+customWidth+"px;max-width:100%;height:auto;margin:10px 0;border:0;border-radius:6px\">";
            return "<img src=\""+src+"\" alt=\""+WebUtility.HtmlEncode(img.FileName)+"\" style=\"display:block;max-width:100%;height:auto;margin:10px 0;border:0;border-radius:6px\">";
        });
        var renderedSubject=Regex.Replace(Fill(subject,false),@"[\r\n\x00-\x1F\x7F]+"," ");
        if(renderedSubject.Length>998)renderedSubject=renderedSubject[..998];
        var strippedPlain=Regex.Replace(ImageToken.Replace(body.Replace("\r",""),""),@"\n{3,}","\n\n").Trim();
        strippedPlain=SizeBlock.Replace(strippedPlain,"$2");
        strippedPlain=Regex.Replace(strippedPlain,@"__([^_\n]+)__","$1",RegexOptions.None,TimeSpan.FromMilliseconds(100));
        strippedPlain=Regex.Replace(strippedPlain,@"~~([^~\n]+)~~","$1",RegexOptions.None,TimeSpan.FromMilliseconds(100));
        var text=Fill(strippedPlain.Replace("**","").Replace("*",""),false);
        var content=new StringBuilder();var list=false;
        foreach(var raw in body.Replace("\r","").Split('\n'))
        {
            var bullet=raw.StartsWith("- ",StringComparison.Ordinal);
            if(bullet&&!list){content.Append("<ul style=\"padding-left:24px\">");list=true;}
            if(!bullet&&list){content.Append("</ul>");list=false;}
            var plainLine=bullet?null:StripFormatting(raw);
            if(plainLine is "{{ActionLink}}" or "{{MeetingLink}}" or "Meeting: {{MeetingLink}}")
            {
                content.Append("<div style=\"min-height:1em\">").Append(Fill(WebUtility.HtmlEncode(plainLine),true)).Append("</div>");
                continue;
            }
            var encoded=WebUtility.HtmlEncode(bullet?raw[2..]:raw);
            encoded=Regex.Replace(encoded,@"\*\*\*([^*\n]+)\*\*\*","<strong><em>$1</em></strong>",RegexOptions.None,TimeSpan.FromMilliseconds(100));
            encoded=Regex.Replace(encoded,@"\*\*([^*\n]+)\*\*","<strong>$1</strong>",RegexOptions.None,TimeSpan.FromMilliseconds(100));
            encoded=Regex.Replace(encoded,@"(?<!\*)\*([^*\n]+)\*(?!\*)","<em>$1</em>",RegexOptions.None,TimeSpan.FromMilliseconds(100));
            encoded=Regex.Replace(encoded,@"__([^_\n]+)__","<u>$1</u>",RegexOptions.None,TimeSpan.FromMilliseconds(100));
            encoded=Regex.Replace(encoded,@"~~([^~\n]+)~~","<s>$1</s>",RegexOptions.None,TimeSpan.FromMilliseconds(100));
            encoded=SizeBlock.Replace(encoded,m=>"<span style=\"font-size:"+m.Groups[1].Value+"px\">"+m.Groups[2].Value+"</span>");
            content.Append(bullet?"<li>":"<div style=\"min-height:1em\">").Append(FillImagesHtml(Fill(encoded,true))).Append(bullet?"</li>":"</div>");
        }
        if(list)content.Append("</ul>");
        var html="<!doctype html><html><head><meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src cid: data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\"></head>"+
            "<body style=\"margin:0;padding:24px;background:#f4f5fb;font-family:Arial,sans-serif;color:#1c2431\"><main style=\"max-width:640px;margin:auto;background:white;border:1px solid #e4e7ef;border-radius:16px;padding:28px;line-height:1.65;overflow-wrap:anywhere\">"+
            content+"</main></body></html>";
        return new(renderedSubject,text,html,versionId,usedImages.Count>0?usedImages:null);
    }
    private static bool SafeLink(string value)=>!value.Any(char.IsControl)&&(value.StartsWith("{{RECRUITMENT_PUBLIC_URL}}/",StringComparison.Ordinal)||
        Uri.TryCreate(value,UriKind.Absolute,out var uri)&&uri.Scheme is "https" or "http"&&string.IsNullOrEmpty(uri.UserInfo));
}
