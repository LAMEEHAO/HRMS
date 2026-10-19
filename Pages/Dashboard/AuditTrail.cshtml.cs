using HrmsLogin.Pages.Shared;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class AuditTrailModel(AuditTrailReadService reader, INavigationPermissionService navigation)
    : AuditTrailPageModel(reader, navigation)
{
    public Task<IActionResult> OnGetAsync(string auditModule, CancellationToken cancellationToken) => LoadAsync(auditModule, cancellationToken);
}
