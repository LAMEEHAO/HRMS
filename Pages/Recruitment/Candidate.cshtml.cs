using System.Security.Cryptography;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Recruitment;

[AllowAnonymous, EnableRateLimiting("recruitment-public")]
[RequestSizeLimit(6 * 1024 * 1024)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CandidateModel(RecruitmentService service, IDataProtectionProvider protection, IRecruitmentFileStorage storage) : PageModel
{
    [BindProperty(SupportsGet = true)] public string Token { get; set; } = "";
    [BindProperty] public RecruitmentInput Input { get; set; } = new();
    [BindProperty] public IFormFile? Cv { get; set; }
    public CandidateInvitationView? Invitation { get; set; }
    public string? Message { get; set; }
    public bool Finished { get; set; }
    public List<HrmsLogin.Models.ReferenceValue> References { get; set; } = [];
    public IEnumerable<HrmsLogin.Models.ReferenceValue> Ref(string type)=>References.Where(r=>r.ReferenceType.TypeCode==type);
    private void Headers() { Response.Headers["Referrer-Policy"] = "no-referrer"; Response.Headers["X-Robots-Tag"] = "noindex, nofollow"; Response.Headers["X-Frame-Options"] = "DENY"; }
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Headers();
        try { Invitation = await service.CandidateViewAsync(Token, protection, ct); Input = Invitation.Input; References=await service.CandidateReferencesAsync(Token,ct); }
        catch (EmployeeRuleException e) { ModelState.AddModelError("", e.Message); }
        return Page();
    }
    public async Task<IActionResult> OnPostAsync(string operation, CancellationToken ct)
    {
        Headers();
        try
        {
            Invitation = await service.CandidateViewAsync(Token, protection, ct);
            References=await service.CandidateReferencesAsync(Token,ct);
            if(operation is "education" or "employment" or "referee")
            {
                if(Invitation.Purpose!="APPLICATION")throw new EmployeeRuleException("This action is unavailable.");
                if(Input.Education.Count>=30||Input.Employment.Count>=30||Input.References.Count>=30)throw new EmployeeRuleException("Use at most 30 entries in each background section.");
                if(operation=="education")Input.Education.Add(new());else if(operation=="employment")Input.Employment.Add(new());else Input.References.Add(new());
                ModelState.Clear();return Page();
            }
            if (operation == "upload")
            {
                if (Cv == null) throw new EmployeeRuleException("Choose your CV file first.");
                var file = await storage.StoreAsync(Cv, ct);  if (Cv == null) throw new EmployeeRuleException("Choose your CV file first.");
                var file = await storage.StoreAsync(Cv, ct);
                try { await service.AddCandidateDocumentAsync(Token, file, ct); }
                catch { storage.RemoveUncommitted(file.Key); throw; }
                Invitation=await service.CandidateViewAsync(Token,protection,ct);
                Message = "Document uploaded securely. Complete your details, then submit.";
            }
            else
            {
                ModelState.Remove("Input.Status");
                if (operation != "draft" && !ModelState.IsValid) throw new EmployeeRuleException("Please review the highlighted fields.");
                await service.SubmitCandidateAsync(Token, Input, operation, protection, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
                Finished = operation != "draft"; Message = Finished ? "Thank you. Your response has been recorded. You may close this page." : "Draft saved. You can return using this private link before it expires.";
                if(!Finished){var current=await service.CandidateViewAsync(Token,protection,ct);Input.RowVersion=current.Input.RowVersion;ModelState.Remove("Input.RowVersion");}
            }
        }
        catch (Exception e) when (e is EmployeeRuleException or DbUpdateException)
        { ModelState.AddModelError("", e is EmployeeRuleException ? e.Message : "This application changed. Please reload your invitation and try again."); }
        return Page();
    }
}
