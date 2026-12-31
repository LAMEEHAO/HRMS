using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;

namespace HrmsLogin.Pages.Dashboard;

[Authorize, ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AssignedWorkModel(INavigationPermissionService navigation, IAssignedWorkService work) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public IReadOnlyList<AssignedWorkItem> Tasks { get; private set; } = [];
    public string CurrentModule { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken ct)
    {
        var definition = await navigation.GetDefinitionAsync(User, ct);
        var entry = definition?.Groups.SelectMany(group => group.Items).Concat(definition.TopLevelItems)
            .FirstOrDefault(item => AppraisalAuthorization.IsAssignedQueue(item.Slug));
        if (definition is null || entry is null) return Forbid();
        Definition = definition;
        CurrentModule = entry.Slug;
        if (roleDashboard != Definition.Slug) return RedirectToPage(new { roleDashboard = Definition.Slug });

        Tasks = await work.PendingAsync(ct);
        return OpenPending(Definition.Slug, Tasks);
    }

    private static (string Page, RouteValueDictionary Values) Destination(string roleDashboard, AssignedWorkItem task) =>
        (task.IsFeedback ? "/Dashboard/Feedback" : "/Dashboard/Appraisals", new RouteValueDictionary
        {
            ["roleDashboard"] = roleDashboard,
            ["section"] = task.Section,
            [task.IsFeedback ? "Review" : "Id"] = task.Id
        });

    internal static IActionResult OpenPending(string roleDashboard, IReadOnlyList<AssignedWorkItem> tasks)
    {
        if (tasks.Count != 1) return new PageResult();
        var destination = Destination(roleDashboard, tasks[0]);
        return new RedirectToPageResult(destination.Page, destination.Values);
    }

    public string TaskUrl(AssignedWorkItem task)
    {
        var destination = Destination(Definition.Slug, task);
        return Url.Page(destination.Page, destination.Values)!;
    }
}
