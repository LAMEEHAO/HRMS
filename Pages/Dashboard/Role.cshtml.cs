using System.Security.Claims;
using HrmsLogin.Services;
using HrmsLogin.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

public sealed record DashboardShortcut(int Index, string GroupTitle, string Slug, string Initial);

[Authorize]
public sealed partial class RoleModel(
    INavigationPermissionService navigation,
    IRoleDashboardResolver dashboardResolver,
    HrmsDbContext db,
    ICurrentCompanyContext companyContext,
    ICompanyTimeService companyTime,
    ApprovalFlowService approvals,
    LeaveYearService years,
    WorkingCalendarService calendar,
    ISystemParameterService? systemParameters = null,
    global::Microsoft.Extensions.Caching.Memory.IMemoryCache? cache = null,
    global::Microsoft.Extensions.Options.IOptions<global::HrmsLogin.Options.NavigationOptions>? navigationOptions = null,
    FeedbackService? feedbackService = null,
    CompensationReviewService? compensationReviews = null,
    DashboardCarouselService? carouselService = null) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public long UserId { get; private set; }
    public long? EmployeeId { get; private set; }
    public long? ActiveCompanyId { get; private set; }
    public string CurrencyCode { get; private set; } = "MYR";

    public int PageCount => Definition.Groups.Sum(group => group.Items.Count(item => !item.IsSection));
    public string? ModuleSetupSlug { get; private set; }
    public string? AccessRightSetupSlug { get; private set; }
    public IReadOnlyList<DashboardShortcut> FeaturedShortcuts { get; private set; } = [];
    public IReadOnlyList<CarouselSlideView> CarouselSlides { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Forbid();
        UserId = userId;
        EmployeeId = long.TryParse(User.FindFirstValue("employee_id"), out var employeeId) ? employeeId : null;

        var shortcuts = new List<DashboardShortcut>(3);
        foreach (var group in Definition.Groups)
        {
            var pages = group.Items.Where(item => !item.IsSection).ToList();
            var firstPage = pages.FirstOrDefault();
            if (firstPage is null) continue;

            ModuleSetupSlug ??= pages.FirstOrDefault(page =>
                page.Slug.Equals("module-setup", StringComparison.OrdinalIgnoreCase))?.Slug;
            AccessRightSetupSlug ??= pages.FirstOrDefault(page =>
                page.Slug.Equals("access-right-setup", StringComparison.OrdinalIgnoreCase))?.Slug;

            if (shortcuts.Count < 3)
            {
                shortcuts.Add(new DashboardShortcut(
                    shortcuts.Count,
                    group.Title,
                    firstPage.Slug,
                    group.Title[..1]));
            }
        }

        FeaturedShortcuts = shortcuts;

        Response.Headers.CacheControl = "no-store";
        await LoadWorkspaceAsync(cancellationToken);
        return Page();
    }
}
