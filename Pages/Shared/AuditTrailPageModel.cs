using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.WebUtilities;

namespace HrmsLogin.Pages.Shared;

public abstract class AuditTrailPageModel(AuditTrailReadService reader, INavigationPermissionService navigation) : PageModel
{
    // An explicit prefix prevents legacy query keys such as scope=Own/full from
    // being treated as audit filters when no Filter.* values were supplied.
    [BindProperty(Name = nameof(Filter), SupportsGet = true)] public AuditTrailFilter Filter { get; set; } = new();
    public AuditTrailResult Result { get; private set; } = null!;
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public string? FilterError { get; private set; }

    public IActionResult OnPost() => StatusCode(StatusCodes.Status405MethodNotAllowed);

    public override void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        // Unknown export/edit/delete handler names must not fall through to an uninitialized view.
        if (context.HandlerMethod is null || !string.IsNullOrEmpty(Request.Query["handler"])
            || !string.IsNullOrEmpty(RouteData.Values["handler"]?.ToString())) context.Result = NotFound();
    }

    protected async Task<IActionResult> LoadAsync(string slug, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.Pragma = "no-cache";
        if (AuditTrailCatalog.Find(slug) is null) return NotFound();
        try
        {
            // Binding failures (e.g. a nonnumeric actor) must not broaden the query.
            if (!ModelState.IsValid) throw new ArgumentException(HrmsLogin.Services.Localization.Loc.T("Some filter values are invalid. Clear the filters and try again."));
            Result = await reader.ReadAsync(User, slug, Filter, ct);
            Definition = (await navigation.GetDefinitionAsync(User, ct))!;
            if (Definition is null) return Forbid();
            return Page();
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (ArgumentException ex)
        {
            // Authorize even invalid requests before showing a filter error.
            try
            {
                Result = await reader.ReadAsync(User, slug, new AuditTrailFilter { Scope = Filter.Scope }, ct);
                Definition = (await navigation.GetDefinitionAsync(User, ct))!;
                if (Definition is null) return Forbid();
                FilterError = ex.Message;
                // Do not present unrelated unfiltered results as the requested search.
                Result = Result with { Rows = [], Total = 0, PageNumber = 1, Filtered = true, ActionCounts = new Dictionary<string, int>(), Activity = [] };
                Response.StatusCode = 400;
                return Page();
            }
            catch (UnauthorizedAccessException) { return Forbid(); }
        }
    }

    public string Link(int page = 1, bool clear = false, string? scope = null, string? remove = null,
        string? action = null, DateOnly? day = null, bool? ascending = null, string? view = null)
    {
        var values = new Dictionary<string, string?> { ["Filter.Scope"] = scope ?? Filter.Scope };
        if (!clear)
        {
            values["Filter.From"] = Filter.From?.ToString("yyyy-MM-dd");
            values["Filter.To"] = Filter.To?.ToString("yyyy-MM-dd");
            values["Filter.ActivityDay"] = (day ?? Filter.ActivityDay)?.ToString("yyyy-MM-dd");
            values["Filter.Area"] = Filter.Area; values["Filter.Action"] = Filter.Action;
            values["Filter.Actor"] = Filter.Actor?.ToString(); values["Filter.Search"] = Filter.Search;
            values["Filter.PageNumber"] = page.ToString();
            if (remove is not null)
            {
                if (remove == "Dates") { values.Remove("Filter.From"); values.Remove("Filter.To"); }
                else values.Remove("Filter." + remove);
            }
            if (action is not null) values["Filter.Action"] = action;
        }
        values["Filter.PageSize"] = Filter.PageSize is 10 or 50 or 100 ? Filter.PageSize.ToString() : null;
        values["Filter.View"] = (view ?? Filter.View) == "table" ? "table" : null;
        values["Filter.Ascending"] = (ascending ?? Filter.Ascending) ? "true" : null;
        return QueryHelpers.AddQueryString(Request.PathBase + Request.Path, values);
    }
}
