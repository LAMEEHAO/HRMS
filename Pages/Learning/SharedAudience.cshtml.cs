using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Learning;

[Authorize]
public sealed class SharedAudienceModel(
    ISharedCourseLibraryService sharedLibrary,
    INavigationPermissionService navigation,
    HrmsDbContext db) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanApprove { get; private set; }

    public List<SharedCourseListItem> CourseOptions { get; private set; } = new();
    public SharedCourseListItem? SelectedCourse { get; private set; }
    public long? SelectedCourseId { get; private set; }
    public bool IsRetired => !IsPreManageMode && string.Equals(SelectedCourse?.CourseStatus, "Retired", StringComparison.OrdinalIgnoreCase);

    // Version-aware Pre-Manage Audience state
    public bool IsPreManageMode { get; private set; }
    public bool HasCustomDraftPlan { get; private set; }
    public bool HasSeparatePublishedVersion { get; private set; }
    public long? TargetVersionId { get; private set; }
    public int TargetVersionNo { get; private set; } = 1;
    public string TargetVersionStatus { get; private set; } = "Draft";
    public long? PublishedVersionId { get; private set; }
    public int? PublishedVersionNo { get; private set; }
    public long? DraftVersionId { get; private set; }
    public int? DraftVersionNo { get; private set; }
    public string? DraftVersionStatus { get; private set; }
    public string TargetCourseTitle { get; private set; } = string.Empty;

    public List<CompanyAudienceOption> AvailableCompanies { get; private set; } = new();
    public List<SharedCourseAggregateReportItem> CompanyStats { get; private set; } = new();

    [BindProperty]
    public AudienceFormInput Input { get; set; } = new();

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public sealed class AudienceFormInput
    {
        public long CourseId { get; set; }
        public long? VersionId { get; set; }
        public string EnrolmentMode { get; set; } = "ASSIGNED_ONLY";
        public int? DueDays { get; set; }
        public string AudienceScope { get; set; } = "ALL";
        public List<long> SelectedCompanyIds { get; set; } = new();
        public List<long> AllDepartmentsCompanyIds { get; set; } = new();
        public List<string> SelectedDepartmentKeys { get; set; } = new(); // format: "{companyId}_{departmentId}"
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

    public async Task<IActionResult> OnGetAsync(long? courseId, long? versionId = null, CancellationToken ct = default)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct))
        {
            return Forbid();
        }

        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();

        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null) return Forbid();

        await PopulateAccessFlagsAsync(access, ct);

        CourseOptions = await sharedLibrary.ListCoursesAsync(null, null, ct);
        SelectedCourse = courseId.HasValue
            ? CourseOptions.FirstOrDefault(c => c.Id == courseId.Value)
            : CourseOptions.FirstOrDefault(c => string.Equals(c.CourseStatus, "Published", StringComparison.OrdinalIgnoreCase))
              ?? CourseOptions.FirstOrDefault();

        if (SelectedCourse is null)
        {
            SelectedCourseId = null;
            return Page();
        }

        SelectedCourseId = SelectedCourse.Id;
        var course = await sharedLibrary.GetCourseAsync(SelectedCourse.Id, ct);
        if (course is null)
        {
            return NotFound();
        }

        var pubVer = course.LatestPublishedVersion;
        var draftVer = course.Versions
            .Where(v => v.DeletedAt == null
                && (string.Equals(v.Status, "Draft", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(v.Status, "PendingApproval", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(v => v.VersionNo)
            .FirstOrDefault();

        PublishedVersionId = pubVer?.Id;
        PublishedVersionNo = pubVer?.VersionNo;
        DraftVersionId = draftVer?.Id;
        DraftVersionNo = draftVer?.VersionNo;
        DraftVersionStatus = draftVer?.Status;
        HasSeparatePublishedVersion = pubVer != null && draftVer != null && pubVer.Id != draftVer.Id;

        CourseVersion? targetVer;
        bool isPreManage;
        if (versionId.HasValue && draftVer != null && draftVer.Id == versionId.Value)
        {
            targetVer = draftVer;
            isPreManage = true;
        }
        else if (versionId.HasValue && pubVer != null && pubVer.Id == versionId.Value)
        {
            targetVer = pubVer;
            isPreManage = false;
        }
        else if (pubVer != null)
        {
            targetVer = pubVer;
            isPreManage = false;
        }
        else if (draftVer != null)
        {
            targetVer = draftVer;
            isPreManage = true;
        }
        else
        {
            targetVer = course.LatestVersion;
            isPreManage = false;
        }

        IsPreManageMode = isPreManage;
        TargetVersionId = targetVer?.Id;
        TargetVersionNo = targetVer?.VersionNo ?? 1;
        TargetVersionStatus = targetVer?.Status ?? course.Status;
        TargetCourseTitle = targetVer is not null ? targetVer.ResolveTitle(course) : course.Title;

        var liveSelectedCompanyIds = course.AudienceCompanies
            .Where(ac => ac.DeletedAt == null)
            .Select(ac => ac.CompanyId)
            .ToList();
        var liveAllDeptsCompanyIds = course.AudienceCompanies
            .Where(ac => ac.DeletedAt == null && ac.AllDepartments)
            .Select(ac => ac.CompanyId)
            .ToList();
        var liveSelectedDepts = course.AudienceDepartments
            .Where(ad => ad.DeletedAt == null)
            .Select(ad => new CompanyDepartmentSelection(ad.CompanyId, ad.DepartmentId))
            .ToList();

        var draftPlan = draftVer != null
            ? SharedCourseLibraryService.TryParseDraftAudiencePlan(draftVer.PlannedAudienceJson)
            : null;
        HasCustomDraftPlan = draftPlan is not null;

        if (isPreManage && draftVer != null)
        {
            var effectivePlan = draftPlan ?? new DraftAudiencePlan(
                course.EnrolmentMode ?? "ASSIGNED_ONLY",
                course.DueDays,
                course.AudienceScope ?? "ALL",
                liveSelectedCompanyIds,
                liveAllDeptsCompanyIds,
                liveSelectedDepts
            );

            Input = new AudienceFormInput
            {
                CourseId = course.Id,
                VersionId = draftVer.Id,
                EnrolmentMode = effectivePlan.EnrolmentMode,
                DueDays = effectivePlan.DueDays,
                AudienceScope = effectivePlan.AudienceScope,
                SelectedCompanyIds = effectivePlan.SelectedCompanyIds,
                AllDepartmentsCompanyIds = effectivePlan.AllDepartmentsCompanyIds,
                SelectedDepartmentKeys = effectivePlan.SelectedDepartments
                    .Select(d => $"{d.CompanyId}_{d.DepartmentId}")
                    .ToList()
            };

            CompanyStats = await sharedLibrary.GetPlannedAudienceBreakdownAsync(course.Id, effectivePlan, ct);
        }
        else
        {
            Input = new AudienceFormInput
            {
                CourseId = course.Id,
                VersionId = null,
                EnrolmentMode = course.EnrolmentMode ?? "ASSIGNED_ONLY",
                DueDays = course.DueDays,
                AudienceScope = course.AudienceScope ?? "ALL",
                SelectedCompanyIds = liveSelectedCompanyIds,
                AllDepartmentsCompanyIds = liveAllDeptsCompanyIds,
                SelectedDepartmentKeys = liveSelectedDepts
                    .Select(d => $"{d.CompanyId}_{d.DepartmentId}")
                    .ToList()
            };

            CompanyStats = await sharedLibrary.GetAggregateReportAsync(SelectedCourse.Id, versionFilter: null, ct);
        }

        await LoadCompanyOptionsAsync(ct);

        return Page();
    }

    public async Task<IActionResult> OnPostSaveAudienceAsync(CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null || (!access.CanEdit && !access.CanCreate)) return Forbid();

        var deptSelections = new List<CompanyDepartmentSelection>();
        foreach (var key in Input.SelectedDepartmentKeys)
        {
            var parts = key.Split('_');
            if (parts.Length == 2 && long.TryParse(parts[0], out var cId) && long.TryParse(parts[1], out var dId))
            {
                deptSelections.Add(new CompanyDepartmentSelection(cId, dId));
            }
        }

        var result = await sharedLibrary.UpdateCourseAudienceAsync(
            new SharedCourseAudienceInput(
                CourseId: Input.CourseId,
                EnrolmentMode: Input.EnrolmentMode,
                DueDays: Input.DueDays,
                AudienceScope: Input.AudienceScope,
                SelectedCompanyIds: Input.SelectedCompanyIds,
                AllDepartmentsCompanyIds: Input.AllDepartmentsCompanyIds,
                SelectedDepartments: deptSelections,
                VersionId: Input.VersionId
            ),
            User,
            ct);

        if (!result.Succeeded) ErrorMessage = result.Message;
        else Message = result.Message;

        return RedirectToPage("/Learning/SharedAudience", new { courseId = Input.CourseId, versionId = Input.VersionId });
    }

    public async Task<IActionResult> OnPostResetDraftAudienceAsync(long courseId, long versionId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null || (!access.CanEdit && !access.CanCreate)) return Forbid();

        var result = await sharedLibrary.ClearDraftAudiencePlanAsync(courseId, versionId, User, ct);
        if (!result.Succeeded) ErrorMessage = result.Message;
        else Message = result.Message;

        return RedirectToPage("/Learning/SharedAudience", new { courseId, versionId });
    }

    public async Task<IActionResult> OnPostSyncEligibleAsync(long courseId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null || (!access.CanEdit && !access.CanCreate)) return Forbid();

        var result = await sharedLibrary.SyncRequiredEnrolmentsAsync(courseId, User, ct);
        if (!result.Succeeded) ErrorMessage = result.Message;
        else Message = result.Message;

        return RedirectToPage("/Learning/SharedAudience", new { courseId });
    }

    public async Task<IActionResult> OnPostMoveLearnersAsync(long courseId, CancellationToken ct)
    {
        if (!await sharedLibrary.IsAuthorizedAsync(User, ct)) return Forbid();

        var access = await sharedLibrary.GetAccessAsync(User, ct);
        if (access is null || (!access.CanEdit && !access.CanApprove)) return Forbid();

        var result = await sharedLibrary.MoveLearnersToLatestVersionAsync(courseId, User, ct);
        if (!result.Succeeded) ErrorMessage = result.Message;
        else Message = result.Message;

        return RedirectToPage("/Learning/SharedAudience", new { courseId });
    }

    private Task PopulateAccessFlagsAsync(ModuleAccess access, CancellationToken ct)
    {
        CanCreate = access.CanCreate;
        CanEdit = access.CanEdit || access.CanCreate;
        CanApprove = access.CanApprove;
        return Task.CompletedTask;
    }

    private async Task LoadCompanyOptionsAsync(CancellationToken ct)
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
