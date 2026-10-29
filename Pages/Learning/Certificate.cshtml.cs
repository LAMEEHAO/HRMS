using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class CertificateModel(
    HrmsDbContext db,
    INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public CourseCertificate CertificateData { get; private set; } = null!;
    public string LearnerName { get; private set; } = string.Empty;
    public string CompanyName { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(
        long certificateId,
        string? roleDashboard,
        CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();

        var cert = await db.CourseCertificates
            .Include(c => c.Course)
            .Include(c => c.Employee)
                .ThenInclude(e => e!.Company)
            .FirstOrDefaultAsync(c => c.Id == certificateId && c.DeletedAt == null, ct);

        if (cert is null) return NotFound();

        var employeeIdStr = User.FindFirstValue("employee_id");
        long.TryParse(employeeIdStr, out var currentEmployeeId);
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var isAdmin = roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER";

        if (!isAdmin && cert.EmployeeId != currentEmployeeId)
        {
            return Forbid();
        }

        CertificateData = cert;
        LearnerName = cert.Employee?.FullName ?? "Valued Team Member";
        CompanyName = cert.Employee?.Company?.CompanyName ?? "HQ HRMS";

        return Page();
    }
}
