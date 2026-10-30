using System.ComponentModel.DataAnnotations;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class SharedCourseEditModel(
    ISharedCourseLibraryService sharedLibrary,
    INavigationPermissionService navigation,
    HrmsDbContext db) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool IsNew => Input.CourseId == null || Input.CourseId == 0;

    [BindProperty]
    public SharedCourseFormInput Input { get; set; } = new();

    public List<CompanyAudienceOption> AvailableCompanies { get; private set; } = new();

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed class SharedCourseFormInput
    {
        public long? CourseId { get; set; }
        public long? VersionId { get; set; }
        public int VersionNo { get; set; } = 1;
        public string VersionStatus { get; set; } = "Draft";

        [Required(ErrorMessage = "Course title is required.")]
        [StringLength(200)]
        public string Title { get; set; } = string.Empty;

        [StringLength(100)]
        public string? Category { get; set; }

        public string? Description { get; set; }

        [Range(1, 1000)]
        public int DurationMinutes { get; set; } = 30;

        [Range(1, 120)]
        public int? CertificateValidityMonths { get; set; }

        [Range(1, 365)]
        public int? DueDays { get; set; }

        [Required]
        public string EnrolmentMode { get; set; } = "SELF"; // SELF, REQUIRED, ASSIGNED_ONLY

        [Required]
        public string AudienceScope { get; set; } = "ALL"; // ALL, SELECTED

        public List<long> SelectedCompanyIds { get; set; } = new();
        public List<long> AllDepartmentsCompanyIds { get; set; } = new();
        public List<string> SelectedDepartmentKeys { get; set; } = new(); // format: "{companyId}_{departmentId}"

        [StringLength(500)]
        public string? ChangeNote { get; set; }
    }

    public sealed record CompanyAudienceOption(
        long CompanyId,
        string CompanyName,
        string CompanyCode,
        List<DepartmentOption> Departments
    );

    public sealed record DepartmentOption(
        long DepartmentId,
        string DepartmentName,
        string DepartmentCode
    );

    public async Task<IActionResult> OnGetAsync(long? id, long? versionId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct))
        {
            return Forbid();
        }

        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null) return Forbid();

        await LoadLookupsAsync(ct);

        if (id.HasValue && id.Value > 0)
        {
            var course = await sharedLibrary.GetCourseAsync(id.Value, ct);
            if (course is null) return NotFound();

            var version = (versionId.HasValue
                ? course.Versions.FirstOrDefault(v => v.Id == versionId.Value && v.DeletedAt == null)
                : null)
                ?? course.Versions.Where(v => v.DeletedAt == null).OrderByDescending(v => v.VersionNo).FirstOrDefault();

            Input = new SharedCourseFormInput
            {
                CourseId = course.Id,
                VersionId = version?.Id,
                VersionNo = version?.VersionNo ?? 1,
                VersionStatus = version?.Status ?? course.Status,
                Title = course.Title,
                Category = course.Category,
                Description = course.Description,
                DurationMinutes = course.DurationMinutes ?? 30,
                CertificateValidityMonths = course.CertificateValidityMonths,
                DueDays = course.DueDays,
                EnrolmentMode = course.EnrolmentMode ?? "SELF",
                AudienceScope = course.AudienceScope ?? "ALL",
                ChangeNote = version?.ChangeNote,
                SelectedCompanyIds = course.AudienceCompanies
                    .Where(ac => ac.DeletedAt == null)
                    .Select(ac => ac.CompanyId)
                    .ToList(),
                AllDepartmentsCompanyIds = course.AudienceCompanies
                    .Where(ac => ac.DeletedAt == null && ac.AllDepartments)
                    .Select(ac => ac.CompanyId)
                    .ToList(),
                SelectedDepartmentKeys = course.AudienceDepartments
                    .Where(ad => ad.DeletedAt == null)
                    .Select(ad => $"{ad.CompanyId}_{ad.DepartmentId}")
                    .ToList()
            };
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct))
        {
            return Forbid();
        }

        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        if (!ModelState.IsValid)
        {
            await LoadLookupsAsync(ct);
            return Page();
        }

        var deptSelections = new List<CompanyDepartmentSelection>();
        foreach (var key in Input.SelectedDepartmentKeys)
        {
            var parts = key.Split('_');
            if (parts.Length == 2 && long.TryParse(parts[0], out var cId) && long.TryParse(parts[1], out var dId))
            {
                deptSelections.Add(new CompanyDepartmentSelection(cId, dId));
            }
        }

        var saveInput = new SharedCourseInput(
            CourseId: Input.CourseId,
            VersionId: Input.VersionId,
            Title: Input.Title,
            Category: Input.Category,
            Description: Input.Description,
            DurationMinutes: Input.DurationMinutes,
            CertificateValidityMonths: Input.CertificateValidityMonths,
            DueDays: Input.DueDays,
            EnrolmentMode: Input.EnrolmentMode,
            AudienceScope: Input.AudienceScope,
            SelectedCompanyIds: Input.SelectedCompanyIds,
            AllDepartmentsCompanyIds: Input.AllDepartmentsCompanyIds,
            SelectedDepartments: deptSelections,
            ChangeNote: Input.ChangeNote
        );

        var result = await sharedLibrary.SaveCourseAsync(saveInput, User, ct);
        if (!result.Succeeded)
        {
            ErrorMessage = result.Message;
            await LoadLookupsAsync(ct);
            return Page();
        }

        Message = result.Message;
        return RedirectToPage("/Learning/SharedLibrary");
    }

    private async Task LoadLookupsAsync(CancellationToken ct)
    {
        var companies = await db.Companies
            .AsNoTracking()
            .Where(c => c.DeletedAt == null && c.IsActive)
            .OrderBy(c => c.CompanyName)
            .ToListAsync(ct);

        var departments = await db.Departments
            .AsNoTracking()
            .Where(d => d.DeletedAt == null && d.IsActive)
            .OrderBy(d => d.DepartmentName)
            .ToListAsync(ct);

        var deptsByCompany = departments.GroupBy(d => d.CompanyId).ToDictionary(g => g.Key, g => g.ToList());

        AvailableCompanies = companies.Select(c => new CompanyAudienceOption(
            c.Id,
            c.CompanyName,
            c.CompanyCode,
            (deptsByCompany.TryGetValue(c.Id, out var depts) ? depts : [])
                .Select(d => new DepartmentOption(d.Id, d.DepartmentName, d.DepartmentCode))
                .ToList()
        )).ToList();
    }
}
