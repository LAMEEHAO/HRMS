using System.Text.Json;
using System.Security.Cryptography;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentDocumentModel(HrmsDbContext db,RecruitmentSecurity security,INavigationPermissionService navigation,
    IRecruitmentFileStorage files,IHrmsAuditWriter audit,EmployeeLifecycleService lifecycle,RecruitmentService? recruitment=null):PageModel
{
    [BindProperty(SupportsGet = true)]
    public bool Inline { get; set; }

    public async Task<IActionResult> OnGetAsync(long id,CancellationToken ct)
    {
        var d=await db.Set<ApplicantDocument>().AsNoTracking().SingleOrDefaultAsync(d=>d.Id==id&&d.DeletedAt==null&&db.Set<JobApplication>().Any(a=>a.Id==d.ApplicationId&&a.AppliedCompanyId==security.Company&&a.DeletedAt==null),ct);
        if(d==null)return NotFound();
        var access=await navigation.GetRecruitmentAccessAsync(User,RecruitmentModuleSlugs.Candidates,ct)
            ?? await navigation.GetRecruitmentAccessAsync(User,RecruitmentModuleSlugs.Interviews,ct);
        JsonDocument metadata;
        try{metadata=JsonDocument.Parse(d.Metadata??"{}");}
        catch(JsonException){return StatusCode(503,Loc.T("Document metadata is unavailable. Contact the administrator."));}
        using(metadata)
        {
        if(access?.CanViewSensitive!=true||access.DataScope is not ("COMPANY" or "ORGANIZATION")||recruitment!=null&&await recruitment.BlindInterviewAsync(d.ApplicationId,ct)!=null)
        {
            if(access==null)return Forbid();
            var employee=await security.EmployeeIdAsync(ct);
            if(!metadata.RootElement.TryGetProperty("kind",out var kind)||kind.GetString()!="CV"||!await db.Set<ApplicationInterview>().AnyAsync(i=>i.ApplicationId==d.ApplicationId&&i.DeletedAt==null&&i.ArchivedAt==null&&db.Set<ApplicationInterviewer>().Any(p=>p.InterviewId==i.Id&&p.DeletedAt==null&&p.InterviewerEmployeeId==employee),ct))return Forbid();
        }
        Response.Headers.CacheControl="no-store";Response.Headers["X-Content-Type-Options"]="nosniff";
        try
        {
            if(!files.Exists(d.FileObjectKey))return NotFound(Loc.T("The document file was not found in storage."));
            if(!await files.ScanAsync(d.FileObjectKey,ct))return StatusCode(503,Loc.T("Document is quarantined. Ask the administrator to configure the malware scanner or investigate this file."));
            using var stream=files.Read(d.FileObjectKey);using var buffer=new MemoryStream();await stream.CopyToAsync(buffer,ct);var bytes=buffer.ToArray();
            if(!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)),d.Checksum,StringComparison.OrdinalIgnoreCase))return StatusCode(409,Loc.T("Document integrity verification failed."));
            await lifecycle.TransactionAsync(async()=>{audit.Record("Applicant document",AuditAction.Update,d.Id,"Document viewed/downloaded",new{companyId=security.Company,applicationId=d.ApplicationId});await Task.CompletedTask;return true;},ct);
            var name=metadata.RootElement.TryGetProperty("fileName",out var fileName)?fileName.GetString():"document";
            var type=metadata.RootElement.TryGetProperty("contentType",out var contentType)?contentType.GetString():"application/octet-stream";
            var safeName=Path.GetFileName((name??"document").Replace('\\','/'));
            if (Inline && type is "application/pdf" or "image/jpeg" or "image/png")
            {
                var disposition=new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
                disposition.SetHttpFileName(safeName);
                Response.Headers.ContentDisposition=disposition.ToString();
                return File(bytes, type ?? "application/octet-stream");
            }
            return File(bytes,type??"application/octet-stream",safeName);
        }
        catch(FileNotFoundException){return NotFound(Loc.T("The document file was not found in storage."));}
        catch(Exception e)when(e is IOException or System.ComponentModel.Win32Exception or EmployeeRuleException || e is OperationCanceledException&&!ct.IsCancellationRequested){return StatusCode(503,Loc.T("Document storage or malware scanning is unavailable. Contact the administrator."));}
        }
    }
}
