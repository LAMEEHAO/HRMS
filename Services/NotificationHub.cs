using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace HrmsLogin.Services;

[Authorize]
public sealed class NotificationHub(NotificationAccess access) : Hub
{
    public static string Group(long company, long user) => $"notifications:{company}:{user}";
    public override async Task OnConnectedAsync()
    {
        if (!long.TryParse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var user)
            || Context.User?.GetCompanyId() is not long company
            || await access.PrincipalAsync(user, company, Context.ConnectionAborted) == null)
        { Context.Abort(); return; }
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(company, user));
        await base.OnConnectedAsync();
    }
    // No client-accessible join/group/user methods; only a body-free refresh signal.
}
