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
    public string CourseTitle { get; private set; } = string.Empty;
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
            .Include(c => c.Enrollment)
                .ThenInclude(e => e!.Version)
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
            var isSystem = await navigation.IsSystemAccountAsync(User, ct);
            var isSharedCourse = cert.Course?.CompanyId == null;
            var sharedLibraryAccess = isSharedCourse
                ? await navigation.GetModuleAccessAsync(User, "shared-course-library", ct)
                : null;

            // Platform Learning admins can view shared-course certificates across operating companies
            var canViewViaSharedLibrary = isSharedCourse && (sharedLibraryAccess is not null || isSystem);

            if (!canViewViaSharedLibrary)
            {
                // Otherwise, certificate is viewable by someone with LMS oversight access in the same company
                if (!activeCompanyId.HasValue || cert.Employee?.CompanyId != activeCompanyId.Value)
                {
                    return Forbid();
                }

                var recordsAccess = await navigation.GetModuleAccessAsync(User, "training-records", ct);
                var coursesAccess = await navigation.GetModuleAccessAsync(User, "courses-training", ct);
                var teamAccess = await navigation.GetModuleAccessAsync(User, "team-training", ct)
                    ?? await navigation.GetModuleAccessAsync(User, "team-training-progress", ct);
                var isDirectSupervisor = teamAccess != null
                    && currentEmployeeId > 0
                    && cert.Employee?.SuperiorId == currentEmployeeId
                    && cert.Employee.Id != currentEmployeeId;
                var canView = (recordsAccess != null) || (coursesAccess != null) || isDirectSupervisor || isSystem;

                if (!canView)
                {
                    return Forbid();
                }
            }
        }

        CertificateData = cert;
        CourseTitle = cert.Enrollment?.Version is not null
            ? cert.Enrollment.Version.ResolveTitle(cert.Course)
            : (cert.Course?.Title ?? string.Empty);
        LearnerName = cert.Employee?.FullName ?? Loc.T("Valued Team Member");
        CompanyName = cert.Employee?.Company?.CompanyName ?? "HQ HRMS";

        return Page();
    }
}
