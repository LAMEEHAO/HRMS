using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class EmergencyAccessModel(EmergencyAccessService emergency) : PageModel
{
    public EmergencyAccessService.StatusView? Status { get; private set; }
    public string? SetupSecret { get; private set; }
    public string? Message { get; private set; }
    public IReadOnlyList<(DateTimeOffset At, string Outcome, long? Actor, string Metadata)> Events { get; private set; } = [];
    public bool Enabled => emergency.Enabled;
    public bool Active => HttpContext.Items[EmergencyAccessMiddleware.ModeKey] is EmergencyAccessService.Mode;
    private async Task<IActionResult> LoadAsync(CancellationToken ct)
    {
        if (!Enabled) return Page();
        try { Status = await emergency.StatusAsync(ct); return Page(); }
        catch (EmergencyDeniedException) { return Forbid(); }
        catch (EmergencyUnavailableException) { return StatusCode(503); }
    }
    public async Task<IActionResult> OnGetAsync(Guid? audit, CancellationToken ct)
    {
        var result = await LoadAsync(ct);
        if (Status != null && audit.HasValue)
            try { Events = await emergency.ReviewAuditAsync(audit.Value, ct); }
            catch (EmergencyDeniedException) { return Forbid(); }
            catch (EmergencyUnavailableException) { return StatusCode(503); }
        return result;
    }
    private async Task<IActionResult> ExecuteAsync(Func<Task> command, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        if (!ModelState.IsValid)
        { await emergency.RecordDeniedAsync("Invalid emergency form rejected", null, ct); ModelState.AddModelError("", "Review the form values."); return await LoadAsync(ct); }
        try { await command(); Message ??= "Operation recorded."; }
        catch (EmergencyDeniedException e) { ModelState.AddModelError("", e.Message); }
        catch (EmergencyUnavailableException e) { Response.StatusCode = 503; ModelState.AddModelError("", e.Message); }
        return await LoadAsync(ct);
    }
    // Passwords and codes are never bound to the page model, TempData, URLs or redisplayed.
    public Task<IActionResult> OnPostEnrollAsync(string password, CancellationToken ct) => ExecuteAsync(async () =>
    {
        SetupSecret = await emergency.BeginEnrollmentAsync(password ?? "", ct);
        Message = "Add this secret to your authenticator, then confirm with a new code below. It is shown only in this response.";
    }, ct);
    public Task<IActionResult> OnPostConfirmAsync(string password, string code, CancellationToken ct) => ExecuteAsync(async () =>
    {
        await emergency.ConfirmEnrollmentAsync(password ?? "", code ?? "", ct);
    }, ct);
    public Task<IActionResult> OnPostRequestAsync(string reason, EmergencyTask tasks, string password, string code, CancellationToken ct) => ExecuteAsync(async () =>
    {
        await emergency.RequestAsync(reason ?? "", tasks, password ?? "", code ?? "", ct);
        Message = "Request sent for independent approval. No emergency permissions are active.";
    }, ct);
    public Task<IActionResult> OnPostDecisionAsync(Guid id, bool approve, string password, string code, CancellationToken ct) => ExecuteAsync(async () =>
    {
        await emergency.ApproveAsync(id, approve, password ?? "", code ?? "", ct);
    }, ct);
    public Task<IActionResult> OnPostActivateAsync(Guid id, string password, string code, CancellationToken ct) => ExecuteAsync(async () =>
    {
        var secret = await emergency.ActivateAsync(id, password ?? "", code ?? "", ct);
        Response.Cookies.Append(EmergencyAccessService.CookieName, secret, new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            Expires = emergency.Now.AddMinutes(15),
            IsEssential = true
        });
        Message = "Emergency mode activated. Only approved recovery tools are available. Reload this page to open the tools.";
    }, ct);
    public Task<IActionResult> OnPostTerminateAsync(Guid id, string? password, string? code, CancellationToken ct) => ExecuteAsync(async () =>
    {
        await emergency.TerminateAsync(id, password ?? "", code ?? "", ct);
        Response.Cookies.Delete(EmergencyAccessService.CookieName, new CookieOptions { Path = "/" });
        Message = "Emergency session ended. Normal permissions apply on your next request.";
    }, ct);
}
