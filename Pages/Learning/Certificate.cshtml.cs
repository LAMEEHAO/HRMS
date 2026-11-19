using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class CertificateModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext companyContext) : PageModel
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

        var activeCompanyId = companyContext.CompanyId ?? User.GetCompanyId();

        var isOwner = currentEmployeeId > 0 && cert.EmployeeId == currentEmployeeId;

        if (!isOwner)
        {
            // Certificate is viewable by someone with training-records view access in the same company as the certificate's employee
            if (!activeCompanyId.HasValue || cert.Employee?.CompanyId != activeCompanyId.Value)
            {
                return Forbid();
            }

            var recordsAccess = await navigation.GetModuleAccessAsync(User, "training-records", ct);
            var coursesAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
            var canView = (recordsAccess != null) || (coursesAccess != null);

            if (!canView)
            {
                return Forbid();
            }
        }

        CertificateData = cert;
        LearnerName = cert.Employee?.FullName ?? Loc.T("Valued Team Member");
        CompanyName = cert.Employee?.Company?.CompanyName ?? "HQ HRMS";

        return Page();
    }
}
