using System.Security.Claims;
using HrmsLogin.Data;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace HrmsLogin.Services;

public static class LearningAssetDelivery
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    private static string? PreviewKey(ClaimsPrincipal user, string url) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId
            ? $"learning-upload:{userId}:{user.GetCompanyId()}:{url}" : null;

    public static void AllowUploadPreview(HttpContext context, string url)
    {
        if (PreviewKey(context.User, url) is { } key)
            context.RequestServices.GetService<IMemoryCache>()?.Set(key, true, TimeSpan.FromHours(1));
    }

    public static async Task<IResult> DownloadAsync(string folder, string name, HttpContext context,
        HrmsDbContext db, ICourseAccessService courses, IWebHostEnvironment environment, IMemoryCache cache, CancellationToken ct)
    {
        if (folder is not ("pdf" or "slides" or "images" or "thumbnails") || name != Path.GetFileName(name)
            || name.Contains('\\') || !ContentTypes.TryGetContentType(name, out var type)
            || Path.GetExtension(name).ToLowerInvariant() is not (".pdf" or ".ppt" or ".pptx" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif"))
            return Results.NotFound();

        var url = $"/uploads/learning/{folder}/{name}";
        var canAccess = PreviewKey(context.User, url) is { } key && cache.TryGetValue(key, out _);
        if (!canAccess)
        {
            var blockCourses = from block in db.CourseContentBlocks.AsNoTracking()
                join module in db.CourseModules.AsNoTracking() on block.ModuleId equals module.Id
                where block.DeletedAt == null && module.DeletedAt == null && block.Content == url
                    && (block.BlockType == "Pdf" || block.BlockType == "Ppt" || block.BlockType == "Image")
                select module.CourseId;
            var coverCourses = db.Courses.Where(c => c.DeletedAt == null && c.ThumbnailUrl == url).Select(c => c.Id)
                .Union(db.CourseVersions.Where(v => v.DeletedAt == null && v.ThumbnailUrl == url).Select(v => v.CourseId));
            var ids = await blockCourses.Union(coverCourses).ToListAsync(ct);
            foreach (var id in ids)
            {
                var access = await courses.ValidateCourseAccessAsync(id, context.User, ct);
                if (!access.IsAllowed || access.Course is not { } course) continue;

                if (access.HasManagementAccess ||
                    (folder == "thumbnails" && (course.ThumbnailUrl == url || course.LatestPublishedVersion?.ThumbnailUrl == url)) ||
                    (!access.IsUpcoming && !access.IsExpired && access.Enrollment != null &&
                        course.Modules.Any(m => m.Blocks.Any(b => b.Content == url && b.DeletedAt == null))))
                {
                    canAccess = true;
                    break;
                }
            }
        }

        if (!canAccess) return Results.NotFound();

        var storedAsset = await db.LearningAssets
            .AsNoTracking()
            .Where(a => a.Url == url)
            .Select(a => new { a.Content, a.ContentType })
            .FirstOrDefaultAsync(ct);
        if (storedAsset is not null)
        {
            context.Response.Headers.CacheControl = "private, no-store";
            var contentType = string.IsNullOrWhiteSpace(storedAsset.ContentType) ? type : storedAsset.ContentType;
            return Results.File(storedAsset.Content, contentType, enableRangeProcessing: true);
        }

        var file = Path.Combine(environment.ContentRootPath, "App_Data", "uploads", "learning", folder, name);
        if (!File.Exists(file) && environment.WebRootPath != null)
            file = Path.Combine(environment.WebRootPath, "uploads", "learning", folder, name);
        if (!File.Exists(file)) return Results.NotFound();
        context.Response.Headers.CacheControl = "private, no-store";
        return Results.File(file, type, enableRangeProcessing: true);
    }
}
