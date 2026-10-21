using HrmsLogin.Pages.Shared;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmsLogin.Pages.Leave;

[Authorize]
public sealed class LeaveSetupAuditModel(AuditTrailReadService reader, INavigationPermissionService navigation)
    : AuditTrailPageModel(reader, navigation)
{
    public Task<IActionResult> OnGetAsync(CancellationToken cancellationToken = default) => LoadAsync("leave-setup-audit", cancellationToken);
}
