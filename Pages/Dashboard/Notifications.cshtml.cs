using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class NotificationsModel(NotificationInbox inbox, HrmsDbContext db, INavigationPermissionService navigation,
    IHubContext<NotificationHub> hub) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public List<NotificationPreference> Preferences { get; private set; } = [];
    private async Task<bool> Ready(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        return Definition != null;
    }
    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await Ready(ct)) return Forbid();
        if (roleDashboard != Definition.Slug) return RedirectToPage(new { roleDashboard = Definition.Slug });
        var owner = NotificationInbox.Owner(User);
        Preferences = await db.NotificationPreferences.AsNoTracking().Where(x => x.UserId == owner.User && x.CompanyId == owner.Company).ToListAsync(ct);
        return Page();
    }
    public async Task<IActionResult> OnGetInboxAsync(string? category, string? kind, string? read, bool actions, [FromQuery] int page = 1, int size = 20, CancellationToken ct = default)
    {
        if (!await Ready(ct)) return Forbid();
        return new JsonResult(await inbox.ListAsync(User, Definition.Slug, category, kind, read, actions, page, size, ct));
    }
    public async Task<IActionResult> OnGetCountAsync(CancellationToken ct) => new JsonResult(new { unreadCount = await inbox.CountAsync(User, ct) });
    public async Task<IActionResult> OnGetAnnouncementPanelAsync(
        [FromServices] CommunicationsService communications, Guid[] featured, bool tabContent, CancellationToken ct)
    {
        if (!await Ready(ct)) return Forbid();
        var announcements = await communications.DashboardAnnouncementsAsync(User, featured, ct);
        return Partial("_DashboardAnnouncementUpdates", (Definition.Slug, announcements, tabContent));
    }
    public async Task<IActionResult> OnGetOpenAsync(long id, CancellationToken ct)
    {
        if (!await Ready(ct)) return Forbid();
        var url = await inbox.OpenAsync(User, Definition.Slug, id, ct);
        return url != null ? LocalRedirect(url) : NotFound();
    }
    public async Task<IActionResult> OnPostReadAsync(long id, bool read, CancellationToken ct)
    {
        if (!await inbox.SetReadAsync(User, id, read, ct)) return NotFound();
        await Changed(ct); return new JsonResult(new { ok = true });
    }
    public async Task<IActionResult> OnPostReadAllAsync(CancellationToken ct)
    {
        await inbox.SetReadAsync(User, null, true, ct); await Changed(ct); return new JsonResult(new { ok = true });
    }
    public async Task<IActionResult> OnPostPreferenceAsync(string category, bool inApp, bool email, bool reminders, CancellationToken ct)
    {
        if (!NotificationInbox.Categories.Contains(category)) return BadRequest();
        await inbox.SavePreferenceAsync(User, category, inApp, email, reminders, ct); await Changed(ct);
        return new JsonResult(new { ok = true });
    }
    public async Task<IActionResult> OnGetDeliveryAsync(CancellationToken ct) => new JsonResult(await inbox.DeliveryStatusAsync(User, ct));
    public async Task<IActionResult> OnPostRetryAsync(CancellationToken ct)
    {
        var owner = NotificationInbox.Owner(User);
        var ids = db.NotificationRecipients.Where(x => x.UserId == owner.User && x.CompanyId == owner.Company).Select(x => x.Id);
        await db.NotificationDeliveries.Where(x => ids.Contains(x.RecipientId) && x.Status == "FAILED")
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "PENDING").SetProperty(x => x.Attempts, 0)
                .SetProperty(x => x.NextAttemptAt, DateTimeOffset.UtcNow).SetProperty(x => x.ErrorCode, (string?)null), ct);
        return new JsonResult(new { ok = true });
    }
    private Task Changed(CancellationToken ct)
    {
        var owner = NotificationInbox.Owner(User);
        return hub.Clients.Group(NotificationHub.Group(owner.Company, owner.User)).SendAsync("InboxChanged", ct);
    }
}
