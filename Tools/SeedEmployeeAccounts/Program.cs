using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// ---------------------------------------------------------------------------
// One-off utility: create sign-in accounts for the employees listed below.
//
// For each employee this:
//   1. Skips them entirely if an AspNetUsers account with their email
//      already exists (their existing account is left completely unchanged).
//   2. Otherwise creates an AspNetUsers (Identity) account, assigns the
//      given system role, and links a dbo.UserAccounts row via EmployeeID.
//
// This does NOT create or alter any tables/columns -- only inserts rows into
// the existing AspNetUsers / AspNetUserRoles / UserAccounts tables. It also
// does NOT run automatically with the web app; it's a separate console tool
// you run by hand, on purpose (matches the "administered externally" note
// already in the main app's Program.cs).
//
// Usage (from the repo root, i.e. the folder containing HQHRMS.csproj):
//   dotnet run --project Tools/SeedEmployeeAccounts -- "<HRMS connection string>"
// or set it as an environment variable instead of a CLI arg:
//   set/export ConnectionStrings__HRMS="Server=...;Database=HRMS;..."
//   dotnet run --project Tools/SeedEmployeeAccounts
// ---------------------------------------------------------------------------

const string TempPassword = "Demo!Pass123"; // meets the app's Identity password policy

var employees = new[]
{
    // FullName          Email                    SystemRole          // Position (for reference)
    new EmployeeSeed("Aiman Yusof",   "superadmin@hq.local", "superadmin"),        // Group HR Director
    new EmployeeSeed("Nur Aina",      "hr@hq.local",          "hr_manager"),        // HR Manager
    new EmployeeSeed("Faizal Rahman", "bm@hq.local",          "building_manager"),  // Building Manager
    new EmployeeSeed("Kumar Selvam",  "staff@hq.local",       "staff"),             // Security Guard
    new EmployeeSeed("Ahmad bin Ali", "ahmad.ali@hq.local",   "staff"),             // Building Executive
    new EmployeeSeed("Jason Lee",     "jason.lee@hq.local",   "staff"),             // Technician
    new EmployeeSeed("Kelvin Wong",   "kelvin.wong@hq.local", "building_manager"),  // Property Manager
};

var connectionString =
    Environment.GetEnvironmentVariable("ConnectionStrings__HRMS")
    ?? args.FirstOrDefault()
    ?? throw new InvalidOperationException(
        "Provide the HRMS connection string either as the first command-line " +
        "argument, or via the ConnectionStrings__HRMS environment variable.");

var services = new ServiceCollection();
services.AddLogging(b => b.AddConsole());
services.AddDataProtection();
services.AddDbContext<HrmsDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(3)));
services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.User.RequireUniqueEmail = true;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<HrmsDbContext>()
    .AddDefaultTokenProviders();

await using var provider = services.BuildServiceProvider();
using var scope = provider.CreateScope();

var db = scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

var created = new List<string>();
var skipped = new List<string>();

foreach (var emp in employees)
{
    var existingUser = await userManager.FindByEmailAsync(emp.Email);
    if (existingUser is not null)
    {
        skipped.Add($"{emp.FullName} ({emp.Email}) -- AspNetUsers account already exists, left unchanged.");
        continue;
    }

    var employeeRow = await db.Employees.FirstOrDefaultAsync(e => e.Email == emp.Email);
    if (employeeRow is null)
    {
        skipped.Add($"{emp.FullName} ({emp.Email}) -- no matching row in dbo.Employees, skipped entirely.");
        continue;
    }

    if (!await roleManager.RoleExistsAsync(emp.SystemRole))
        await roleManager.CreateAsync(new IdentityRole(emp.SystemRole));

    var initials = string.Concat(
        emp.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => char.ToUpperInvariant(p[0])));

    var newUser = new ApplicationUser
    {
        UserName = emp.Email,
        Email = emp.Email,
        FullName = emp.FullName,
        Initials = initials,
        IsActive = true,
        EmailConfirmed = true,
    };

    var createResult = await userManager.CreateAsync(newUser, TempPassword);
    if (!createResult.Succeeded)
    {
        skipped.Add($"{emp.FullName} ({emp.Email}) -- FAILED to create: " +
            string.Join("; ", createResult.Errors.Select(e => e.Description)));
        continue;
    }

    await userManager.AddToRoleAsync(newUser, emp.SystemRole);

    var legacyExists = await db.UserAccounts.AnyAsync(u => u.EmployeeID == employeeRow.EmployeeID);
    if (!legacyExists)
    {
        var legacyRole = await db.RolesCatalog.FirstOrDefaultAsync(r => r.RoleName == emp.SystemRole);

        db.UserAccounts.Add(new UserAccount
        {
            EmployeeID = employeeRow.EmployeeID,
            RoleID = legacyRole?.RoleID, // left null if dbo.Roles has no matching row
            Username = emp.Email,
            PasswordHash = newUser.PasswordHash!, // stored for reference only; not read by the login code
            IsActive = true,
        });
        await db.SaveChangesAsync();
    }

    created.Add($"{emp.FullName} ({emp.Email}) -- role '{emp.SystemRole}', linked to EmployeeID {employeeRow.EmployeeID}");
}

Console.WriteLine();
Console.WriteLine("=== Newly created accounts ===");
if (created.Count == 0) Console.WriteLine("(none)");
created.ForEach(Console.WriteLine);

Console.WriteLine();
Console.WriteLine("=== Skipped (already existed / not found) ===");
if (skipped.Count == 0) Console.WriteLine("(none)");
skipped.ForEach(Console.WriteLine);

record EmployeeSeed(string FullName, string Email, string SystemRole);
