using System.Globalization;
using Microsoft.Extensions.Primitives;

namespace HrmsLogin.Services.Localization;

/// <summary>
/// Chooses the interface language for each request: the HRMS.Lang cookie (written by the
/// language switcher and at sign-in from the user's saved preference), otherwise the
/// browser's Accept-Language, otherwise English.
/// Only CurrentUICulture is changed; CurrentCulture (number, currency and date formats,
/// form value parsing) is left exactly as before so payroll figures and date inputs are
/// unaffected by the chosen language.
/// </summary>
public sealed class RequestLanguageMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var culture = Resolve(context);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        context.Items[ItemKey] = culture;
        return next(context);
    }

    public const string ItemKey = "hrms:ui-culture";

    public static string Resolve(HttpContext context)
    {
        if (AppCultures.Normalize(context.Request.Cookies[AppCultures.CookieName]) is { } fromCookie)
            return fromCookie;

        foreach (var header in context.Request.GetTypedHeaders().AcceptLanguage.OrderByDescending(h => h.Quality ?? 1))
        {
            if (AppCultures.Normalize(header.Value.Value) is { } fromBrowser)
                return fromBrowser;
        }

        return AppCultures.Default;
    }

    public static void WriteCookie(HttpResponse response, string culture, bool secure) =>
        response.Cookies.Append(AppCultures.CookieName, culture, new CookieOptions
        {
            Expires = DateTimeOffset.UtcNow.AddYears(1),
            HttpOnly = false,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = secure,
            Path = "/",
        });
}

/// <summary>Serves /i18n/{culture}.js: the browser-side dictionary and the window.t() helper.</summary>
public sealed class TranslationScriptMiddleware(RequestDelegate next, TranslationCatalog catalog)
{
    public const string PathPrefix = "/i18n/";

    public Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value;
        if (path is null || !path.StartsWith(PathPrefix, StringComparison.OrdinalIgnoreCase) || !path.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            return next(context);

        var name = path[PathPrefix.Length..^3];
        var culture = AppCultures.Normalize(name);
        if (culture is null || !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        var etag = "\"" + catalog.GetScriptVersion(culture) + "\"";
        context.Response.Headers.ETag = etag;
        context.Response.Headers.CacheControl = context.Request.Query.ContainsKey("v")
            ? "public, max-age=31536000, immutable" : "no-cache";
        if (context.Request.Headers.IfNoneMatch == new StringValues(etag))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return Task.CompletedTask;
        }

        context.Response.ContentType = "text/javascript; charset=utf-8";
        return HttpMethods.IsHead(context.Request.Method) ? Task.CompletedTask : context.Response.WriteAsync(catalog.GetScript(culture));
    }
}
