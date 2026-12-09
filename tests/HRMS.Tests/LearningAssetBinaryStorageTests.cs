using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace HRMS.Tests;

public sealed class LearningAssetBinaryStorageTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private sealed class TestEnvironment(string contentRoot, string webRoot) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = contentRoot;
        public string WebRootPath { get; set; } = webRoot;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class TestNavigation(params (string Slug, ModuleAccess Access)[] modules) : INavigationPermissionService
    {
        private readonly Dictionary<string, ModuleAccess> _map = new(modules.ToDictionary(m => m.Slug, m => m.Access), StringComparer.OrdinalIgnoreCase);

        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => ["SYSTEM_DEVELOPER", "SUPER_ADMIN"];
        public bool IsSystemRoleCode(string? roleCode) => roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN";
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult<RoleDashboardDefinition?>(null);
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? moduleSlug, CancellationToken ct = default) =>
            Task.FromResult(moduleSlug is not null && _map.TryGetValue(moduleSlug, out var access) ? access : null);
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class TestCompanyContext(long? companyId) : ICurrentCompanyContext
    {
        public long? CompanyId => companyId;
        public long RequireCompanyId() => companyId ?? throw new InvalidOperationException("No active company");
    }

    private sealed class NullAuditWriter : IHrmsAuditWriter
    {
        public void Record(string entityType, AuditAction action, long entityId, string description, object metadata) { }
        public void RecordChanges(string entityType, AuditAction action, long entityId, string description, string? section, IReadOnlyList<AuditChange> changes) { }
    }

    private static ClaimsPrincipal CreatePrincipal(long companyId, long employeeId, long userId)
    {
        var identity = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim("employee_id", employeeId.ToString()),
            new Claim("company_id", companyId.ToString()),
            new Claim(ClaimTypes.Role, "EMPLOYEE")
        ], "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static FormFile MakeFormFile(string name, byte[] bytes) =>
        new(new MemoryStream(bytes), 0, bytes.Length, "file", name);

    [Fact]
    public async Task LearningFileStore_WithDbContext_StoresBinaryInSqlWithoutWritingDisk()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hrms-bin-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            await using var db = fixture.NewContext();
            var env = new TestEnvironment(tempRoot, tempRoot);
            var store = new LearningFileStore(env, db);

            var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02 };
            var jpgBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 };
            var pdfBytes = "%PDF-1.7\n1 0 obj\n<<>>\nendobj\n"u8.ToArray();
            var pptxBytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00 };

            var cases = new (string FileName, string BlockType, byte[] Bytes, string ExpectedFolder, string ExpectedMime)[]
            {
                ("diagram.png", "Image", pngBytes, "images", "image/png"),
                ("cover.jpg", "Thumbnail", jpgBytes, "thumbnails", "image/jpeg"),
                ("guide.pdf", "Pdf", pdfBytes, "pdf", "application/pdf"),
                ("deck.pptx", "Ppt", pptxBytes, "slides", "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
            };

            foreach (var c in cases)
            {
                var res = await store.SaveBlockFileAsync(MakeFormFile(c.FileName, c.Bytes), c.BlockType);
                Assert.True(res.Succeeded, res.ErrorMessage);
                Assert.NotNull(res.Url);
                Assert.StartsWith($"/uploads/learning/{c.ExpectedFolder}/", res.Url);

                var saved = await db.LearningAssets.AsNoTracking().SingleOrDefaultAsync(a => a.Url == res.Url);
                Assert.NotNull(saved);
                Assert.Equal(c.ExpectedFolder, saved!.Folder);
                Assert.Equal(c.ExpectedMime, saved.ContentType);
                Assert.Equal(c.Bytes.Length, saved.SizeBytes);
                Assert.Equal(c.Bytes, saved.Content);
            }

            Assert.Empty(Directory.GetFiles(tempRoot, "*", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task LearningAssetDelivery_ServesBinaryFromSql_ChecksAccess_AndFallsBackToDisk()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hrms-bin-delivery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        try
        {
            await using var db = fixture.NewContext();
            var env = new TestEnvironment(tempRoot, tempRoot);
            var store = new LearningFileStore(env, db);
            var cache = new MemoryCache(new MemoryCacheOptions());

            var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0xAA, 0xBB };
            var upload = await store.SaveBlockFileAsync(MakeFormFile("lesson-chart.png", pngBytes), "Image");
            Assert.True(upload.Succeeded, upload.ErrorMessage);

            var fileName = Path.GetFileName(upload.Url!);
            var uploader = CreatePrincipal(companyId: 101, employeeId: 201, userId: 301);
            var stranger = CreatePrincipal(companyId: 101, employeeId: 202, userId: 302);
            var courses = new CourseAccessService(db, new TestNavigation(), new TestCompanyContext(101), new NullAuditWriter());

            var services = new ServiceCollection()
                .AddSingleton<IMemoryCache>(cache)
                .AddLogging()
                .BuildServiceProvider();

            var previewHttp = new DefaultHttpContext { User = uploader, RequestServices = services };
            LearningAssetDelivery.AllowUploadPreview(previewHttp, upload.Url!);

            // Unauthorized user without preview or course enrollment gets 404
            var unauthorizedHttp = new DefaultHttpContext { User = stranger, RequestServices = services };
            var blockedResult = await LearningAssetDelivery.DownloadAsync("images", fileName, unauthorizedHttp, db, courses, env, cache, CancellationToken.None);
            await blockedResult.ExecuteAsync(unauthorizedHttp);
            Assert.Equal(StatusCodes.Status404NotFound, unauthorizedHttp.Response.StatusCode);

            // Authorized uploader with preview token gets exact binary bytes & Content-Type
            previewHttp.Response.Body = new MemoryStream();
            var previewResult = await LearningAssetDelivery.DownloadAsync("images", fileName, previewHttp, db, courses, env, cache, CancellationToken.None);
            await previewResult.ExecuteAsync(previewHttp);
            Assert.Equal(StatusCodes.Status200OK, previewHttp.Response.StatusCode);
            Assert.Equal("image/png", previewHttp.Response.ContentType);
            previewHttp.Response.Body.Position = 0;
            using var ms = new MemoryStream();
            await previewHttp.Response.Body.CopyToAsync(ms);
            Assert.Equal(pngBytes, ms.ToArray());

            // Legacy disk file fallback works when no SQL row exists
            var legacyName = "0123456789abcdef0123456789abcdef_legacy-thumb.png";
            var legacyUrl = $"/uploads/learning/thumbnails/{legacyName}";
            var legacyDir = Path.Combine(tempRoot, "App_Data", "uploads", "learning", "thumbnails");
            Directory.CreateDirectory(legacyDir);
            var legacyBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x55 };
            await File.WriteAllBytesAsync(Path.Combine(legacyDir, legacyName), legacyBytes);

            LearningAssetDelivery.AllowUploadPreview(previewHttp, legacyUrl);
            var diskHttp = new DefaultHttpContext { User = uploader, RequestServices = services };
            diskHttp.Response.Body = new MemoryStream();
            var diskResult = await LearningAssetDelivery.DownloadAsync("thumbnails", legacyName, diskHttp, db, courses, env, cache, CancellationToken.None);
            await diskResult.ExecuteAsync(diskHttp);
            Assert.Equal(StatusCodes.Status200OK, diskHttp.Response.StatusCode);
            diskHttp.Response.Body.Position = 0;
            using var diskMs = new MemoryStream();
            await diskHttp.Response.Body.CopyToAsync(diskMs);
            Assert.Equal(legacyBytes, diskMs.ToArray());
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task LearningAssets_SqlMigrationAndVerifyScript_AreIdempotent()
    {
        var root = ModuleAuditNavigationMigrationTests.Root();
        var migration = await File.ReadAllTextAsync(Path.Combine(root, "Database", "210_LearningAssets.sql"));
        var verify = await File.ReadAllTextAsync(Path.Combine(root, "Database", "211_VerifyLearningAssets.sql"));

        await using var db = fixture.NewContext();
        // Run migration twice (including after EnsureCreatedAsync) to prove idempotency
        await db.Database.ExecuteSqlRawAsync(migration);
        await db.Database.ExecuteSqlRawAsync(migration);
        await db.Database.ExecuteSqlRawAsync(verify);
    }
}
