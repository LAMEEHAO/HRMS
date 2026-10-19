using HrmsLogin.Models;

namespace HrmsLogin.Services;

public sealed class EmergencyAccessMiddleware(RequestDelegate next)
{
    public const string ModeKey = "HRMS.EmergencyMode";
    public async Task InvokeAsync(HttpContext context, EmergencyAccessService emergency)
    {
        Guid? sessionId = null;
        var audited = false;
        try
        {
            var mode = await emergency.ResolveModeAsync(context.RequestAborted);
            var path = context.Request.Path.Value ?? "";
            if (path.Equals(EmergencyAccessService.ConsolePath, StringComparison.OrdinalIgnoreCase)
                || path.Equals(EmergencyAccessService.TasksPath, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
                context.Response.Headers["X-Frame-Options"] = "DENY";
                context.Response.Headers["Content-Security-Policy"] = "frame-ancestors 'none'";
            }
            if (mode != null)
            {
                sessionId = mode.Session.Id;
                audited = true;
                context.Items[ModeKey] = mode;
                context.Response.Headers.CacheControl = "no-store";
                // No handler, role, AJAX or API exception can broaden this allowlist.
                var console = path.Equals(EmergencyAccessService.ConsolePath, StringComparison.OrdinalIgnoreCase)
                    && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsPost(context.Request.Method)
                        && context.Request.Query["handler"].ToString().Equals("Terminate", StringComparison.OrdinalIgnoreCase));
                var tasks = path.Equals(EmergencyAccessService.TasksPath, StringComparison.OrdinalIgnoreCase);
                if (mode.Session.State != "ACTIVE" || !console && (!tasks || !mode.ValidToken))
                {
                    await emergency.RecordHttpAsync("HTTP request denied during emergency mode", mode.Session.Id, 403, context.RequestAborted);
                    if (mode.Session.State != "ACTIVE") context.Response.Cookies.Delete(EmergencyAccessService.CookieName);
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.ContentType = "text/html; charset=utf-8";
                    await context.Response.WriteAsync("Emergency mode restricts this request. <a href=\"/Dashboard/EmergencyAccess\">Return to Emergency Access</a> to end the session.");
                    return;
                }
                if (tasks && !mode.ValidToken)
                { context.Response.StatusCode = 403; return; }
                await emergency.RecordHttpAsync("Emergency HTTP request admitted for endpoint authorization", mode.Session.Id, null, context.RequestAborted);
            }
            else if (emergency.Enabled && (path.Equals(EmergencyAccessService.ConsolePath, StringComparison.OrdinalIgnoreCase)
                || path.Equals(EmergencyAccessService.TasksPath, StringComparison.OrdinalIgnoreCase)))
            {
                audited = true;
                await emergency.RecordHttpAsync("Emergency endpoint request received for authentication and CSRF validation", null, null, context.RequestAborted);
            }
            await next(context);
            if (audited && context.Response.StatusCode >= 400)
                await emergency.RecordHttpAsync("Emergency HTTP request rejected by endpoint", sessionId, context.Response.StatusCode, context.RequestAborted);
        }
        catch (EmergencyDeniedException)
        { if (context.Response.HasStarted) context.Abort(); else context.Response.StatusCode = StatusCodes.Status403Forbidden; }
        catch (EmergencyUnavailableException)
        {
            if (context.Response.HasStarted) { context.Abort(); return; }
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsync("Emergency security checks are unavailable; the request was not authorized.");
        }
        // Unexpected SQL/key errors propagate to the application's error handler, not next().
    }
}
