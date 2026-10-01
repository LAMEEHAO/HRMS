using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

public sealed class AccessDeniedModel(INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition? Definition { get; private set; }
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Definition = await navigation.GetDefinitionAsync(User, cancellationToken);
        Response.StatusCode = StatusCodes.Status403Forbidden;
    }
}
