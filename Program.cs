using System.Security.Claims;
using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using HQHRMS.Services;
using QuestPDF.Infrastructure;
using HQHRMS.Pages.HrPayroll.Payroll.StatutoryPayments;

var builder = WebApplication.CreateBuilder(args);
QuestPDF.Settings.License = LicenseType.Community;

if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
    builder.WebHost.UseUrls("http://0.0.0.0:8080");

builder.Services.AddDbContext<HrmsDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("HRMS"),
        sql => sql.EnableRetryOnFailure(3)));

builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.SignIn.RequireConfirmedAccount = false;
        options.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<HrmsDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Login";
    options.LogoutPath = "/Logout";
    options.AccessDeniedPath = "/Login";
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.Cookie.Name = "HQHRMS.Auth";
});

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToPage("/Login");
    options.Conventions.AllowAnonymousToPage("/Error");
});

builder.Services.AddAntiforgery(options =>
{
    options.SuppressXFrameOptionsHeader = true;
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CertificateService>();
builder.Services.AddScoped<EpfCalculator>();
builder.Services.AddScoped<SocsoCalculator>();
builder.Services.AddScoped<EisCalculator>();
builder.Services.AddScoped<PcbCalculator>();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("CourseManagementAccess", policy =>
        policy.RequireRole("hr_manager", "superadmin"));
    options.AddPolicy("HrPayrollAccess", policy =>
        policy.RequireRole("hr_manager", "building_manager", "staff", "superadmin"));
});

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/Learning/Courses", "CourseManagementAccess");
    options.Conventions.AuthorizeFolder("/HrPayroll", "HrPayrollAccess");
});

var app = builder.Build();

// The database is administered externally.  In particular, do not create demo
// identities, insert sample records, or alter business data when the app starts.
// The existing schema remains available through HrmsDbContext.

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseStaticFiles();
app.UseRouting();
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["Content-Security-Policy"] = "frame-ancestors *";
    await next();
});
app.UseAuthentication();
app.UseAuthorization();

app.Use(async (ctx, next) =>
{
    if (ctx.User.Identity?.IsAuthenticated == true)
    {
        var role = ctx.User.FindFirstValue(ClaimTypes.Role) ?? "";
        var path = ctx.Request.Path.Value ?? "/";
        if (!HQHRMS.Services.NavCatalog.CanAccess(role, path)
            && !path.StartsWith("/Logout", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/css", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/js", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/lib", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Response.Redirect("/");
            return;
        }
    }
    await next();
});

app.MapRazorPages();
app.MapGet("/healthz", async (HrmsDbContext db) =>
{
    try
    {
        var ok = await db.Database.CanConnectAsync();
        var name = db.Database.GetDbConnection().Database;
        return Results.Json(new { ok, database = name, server = "ORIGINAL-235-77\\SQL19" });
    }
    catch (Exception ex)
    {
        return Results.Json(new { ok = false, error = ex.Message });
    }
}).AllowAnonymous();

app.Run();
