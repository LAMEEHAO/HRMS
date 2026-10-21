using HrmsLogin.Pages.Shared;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public sealed class PayrollAuditModel(AuditTrailReadService reader, INavigationPermissionService navigation)
    : AuditTrailPageModel(reader, navigation)
{
    public Task<IActionResult> OnGetAsync(CancellationToken cancellationToken = default) => LoadAsync("payroll-audit", cancellationToken);
}
