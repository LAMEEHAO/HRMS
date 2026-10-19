using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class EmergencyTasksModel(EmergencyAccessService emergency) : PageModel
{
    public EmergencyAccessService.SessionView? Session { get; private set; }
    public string? Message { get; private set; }
    public object? Diagnostics { get; private set; }
    private bool Load()
    {
        if (HttpContext.Items[EmergencyAccessMiddleware.ModeKey] is not EmergencyAccessService.Mode { ValidToken: true } mode
            || mode.Session.State != "ACTIVE") return false;
        var s = mode.Session;
        Session = new(s.Id, s.UserId, s.EmployeeId, s.ApproverUserId, s.Reason, s.Tasks, s.State, s.RequestedAt, s.ActivatedAt, s.ExpiresAt, s.TerminatedAt);
        return true;
    }
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!Load()) { await emergency.RecordDeniedAsync("Recovery tools denied", null, ct); return Forbid(); }
        if (Session!.Tasks.HasFlag(HrmsLogin.Models.EmergencyTask.Diagnostics))
            try { Diagnostics = await emergency.DiagnosticsAsync(Session.Id, ct); }
            catch (EmergencyDeniedException) { return Forbid(); }
            catch (EmergencyUnavailableException) { return StatusCode(503); }
        return Page();
    }
    public async Task<IActionResult> OnPostAsync(long targetId, string operation, CancellationToken ct)
    {
        if (!Load()) { await emergency.RecordDeniedAsync("Recovery task denied", null, ct); return Forbid(); }
        try
        {
            if (!ModelState.IsValid || targetId <= 0 || operation is not ("unlock" or "revoke"))
            {
                await emergency.RecordDeniedAsync("Invalid recovery task rejected", Session!.Id, ct);
                return BadRequest();
            }
            if (operation == "unlock") await emergency.UnlockAsync(Session!.Id, targetId, ct);
            else await emergency.RevokeLoginsAsync(Session!.Id, targetId, ct);
            Message = "Recovery action completed and audited.";
        }
        catch (EmergencyDeniedException e) { ModelState.AddModelError("", e.Message); }
        catch (EmergencyUnavailableException e) { Response.StatusCode = 503; ModelState.AddModelError("", e.Message); }
        return Page();
    }
}
