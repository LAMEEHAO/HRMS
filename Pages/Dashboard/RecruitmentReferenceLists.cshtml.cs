using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentReferenceListsModel(
    HrmsDbContext db,
    RecruitmentSecurity security,
    INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;

    public static readonly string[] RecruitmentTypeCodes =
    [
        "APPLICATION_SOURCE",
        "VACANCY_STATUS",
        "OFFER_STATUS",
        "INTERVIEW_TYPE",
        "INTERVIEW_STATUS",
        "INTERVIEW_OUTCOME",
        "INTERVIEW_RECOMMENDATION"
    ];

    public List<ReferenceType> AvailableTypes { get; private set; } = [];
    public List<ReferenceValue> Values { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public string SelectedTypeCode { get; set; } = "APPLICATION_SOURCE";

    [BindProperty] public long? ValueId { get; set; }
    [BindProperty] public string ValueCode { get; set; } = "";
    [BindProperty] public string ValueName { get; set; } = "";
    [BindProperty] public string? ValueDescription { get; set; }
    [BindProperty] public int SortOrder { get; set; } = 1;
    [BindProperty] public bool IsActive { get; set; } = true;

    [TempData] public string? Message { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.RecruitmentReferenceLists, ct)
            ?? await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Canonical, ct))!;

        return Access != null;
    }

    private async Task LoadDataAsync(CancellationToken ct)
    {
        var companyId = security.Company;

        AvailableTypes = await db.Set<ReferenceType>()
            .AsNoTracking()
            .Where(t => RecruitmentTypeCodes.Contains(t.TypeCode) && t.DeletedAt == null)
            .OrderBy(t => t.Name)
            .ToListAsync(ct);

        if (string.IsNullOrWhiteSpace(SelectedTypeCode) || !RecruitmentTypeCodes.Contains(SelectedTypeCode))
        {
            SelectedTypeCode = "APPLICATION_SOURCE";
        }

        var selectedType = AvailableTypes.FirstOrDefault(t => t.TypeCode == SelectedTypeCode);
        if (selectedType != null)
        {
            Values = await db.Set<ReferenceValue>()
                .AsNoTracking()
                .Where(v => v.ReferenceTypeId == selectedType.Id
                    && (v.CompanyId == companyId || v.CompanyId == null)
                    && v.DeletedAt == null)
                .OrderBy(v => v.SortOrder)
                .ThenBy(v => v.ValueName)
                .ToListAsync(ct);
        }
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, long? id, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug, SelectedTypeCode });
        }

        await LoadDataAsync(ct);

        if (id.HasValue)
        {
            var value = Values.FirstOrDefault(v => v.Id == id.Value);
            if (value != null)
            {
                ValueId = value.Id;
                ValueCode = value.ValueCode;
                ValueName = value.ValueName;
                ValueDescription = value.Description;
                SortOrder = value.SortOrder;
                IsActive = value.IsActive;
            }
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(string roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !Access.CanEdit) return Forbid();

        if (string.IsNullOrWhiteSpace(ValueCode) || string.IsNullOrWhiteSpace(ValueName))
        {
            ErrorMessage = Loc.T("Value code and name are required.");
            await LoadDataAsync(ct);
            return Page();
        }

        var companyId = security.Company;
        var actorId = security.Actor;
        var now = DateTimeOffset.UtcNow;

        var selectedType = await db.Set<ReferenceType>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TypeCode == SelectedTypeCode && t.DeletedAt == null, ct);

        if (selectedType == null) return NotFound();

        if (ValueId.HasValue && ValueId.Value > 0)
        {
            var value = await db.Set<ReferenceValue>()
                .FirstOrDefaultAsync(v => v.Id == ValueId.Value && v.CompanyId == companyId && v.ReferenceTypeId == selectedType.Id && v.DeletedAt == null, ct);

            if (value == null) return NotFound();

            value.ValueCode = ValueCode.Trim().ToUpperInvariant();
            value.ValueName = ValueName.Trim();
            value.Description = ValueDescription?.Trim();
            value.SortOrder = SortOrder;
            value.IsActive = IsActive;
            value.UpdatedAt = now;
            value.UpdatedBy = actorId;
        }
        else
        {
            var newValue = new ReferenceValue
            {
                ReferenceTypeId = selectedType.Id,
                CompanyId = companyId,
                ValueCode = ValueCode.Trim().ToUpperInvariant(),
                ValueName = ValueName.Trim(),
                Description = ValueDescription?.Trim(),
                SortOrder = SortOrder,
                IsActive = IsActive,
                CreatedAt = now,
                CreatedBy = actorId
            };
            db.Set<ReferenceValue>().Add(newValue);
        }

        await db.SaveChangesAsync(ct);
        Message = Loc.T("Reference list value saved successfully.");
        return RedirectToPage(new { roleDashboard = Definition.Slug, SelectedTypeCode });
    }
}
