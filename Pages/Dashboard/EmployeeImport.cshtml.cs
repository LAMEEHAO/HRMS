using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
[AutoValidateAntiforgeryToken]
[RequestSizeLimit(EmployeeImportWorkbook.MaxBytes + 65536)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class EmployeeImportModel(EmployeeImportService imports, INavigationPermissionService navigation, ICompanyTimeService? companyTime = null) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public EmployeeImportPreview? Preview { get; private set; }
    public List<EmployeeImportBatch> History { get; private set; } = [];
    public bool CanOpenEmployeeList { get; private set; }
    public TimeZoneInfo TimeZone { get; private set; } = CompanyTimeService.Resolve(null);
    public DateTimeOffset DisplayTime(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, TimeZone);
    [BindProperty] public IFormFile? Workbook { get; set; }
    [BindProperty] public string? WorksheetName { get; set; }
    [BindProperty] public int HeaderRow { get; set; } = 1;
    public Dictionary<int,List<(string Code,string Name)>> HrChoices { get; private set; } = [];
    [BindProperty] public string[] HrValues { get; set; } = Enumerable.Repeat("",33).ToArray();
    [BindProperty] public int?[] ColumnMap { get; set; } = [];
    [BindProperty] public Guid BatchId { get; set; }
    [BindProperty] public string? RowVersion { get; set; }
    [BindProperty] public bool ConfirmReviewed { get; set; }
    [TempData] public string? ErrorMessage { get; set; }
    public IReadOnlyList<EmployeeImportResult> Results => Preview == null ? [] : EmployeeImportService.Results(Preview.Batch);

    private async Task<IActionResult?> AuthorizeAsync(string roleDashboard, CancellationToken ct)
    {
        try { await imports.DemandAccessAsync(ct); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();
        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        Response.Headers.CacheControl = "no-store";
        CanOpenEmployeeList = await navigation.GetModuleAccessAsync(User, "employee-list", ct) != null;
        if (companyTime != null) TimeZone = await companyTime.GetTimeZoneAsync(ct);
        return null;
    }
    public async Task<IActionResult> OnGetAsync(string roleDashboard, Guid? id, CancellationToken ct)
    {
        var denied = await AuthorizeAsync(roleDashboard, ct); if (denied != null) return denied;
        History = await imports.HistoryAsync(ct);
        if (id.HasValue)
        {
            try { Preview = await imports.PreviewAsync(id.Value, ct); BatchId = id.Value; RowVersion = Convert.ToBase64String(Preview.Batch.RowVersion); if (Preview.Mapping is { } mapping) ColumnMap = mapping.Mapping ?? EmployeeImportColumnMapping.Suggest(mapping.Source); }
            catch (EmployeeRuleException ex) { ErrorMessage = ex.Message; }
        }
        if(Preview?.Mapping is { CandidateForm:true } candidate) { HrValues=candidate.HrValues ?? Enumerable.Repeat("",33).ToArray(); HrChoices=await imports.HrChoicesAsync(ct); }
        return Page();
    }
    public async Task<IActionResult> OnGetTemplateAsync(string roleDashboard, CancellationToken ct)
    {
        var denied = await AuthorizeAsync(roleDashboard, ct); if (denied != null) return denied;
        return File(await imports.TemplateAsync(ct), EmployeeImportWorkbook.ContentType, "Employee-import-template.xlsx");
    }
    public async Task<IActionResult> OnGetCandidateTemplateAsync(string roleDashboard, CancellationToken ct)
    {
        var denied=await AuthorizeAsync(roleDashboard,ct); if(denied!=null)return denied;
        try { return File(await imports.CandidateTemplateAsync(ct),EmployeeImportWorkbook.ContentType,"Employee-information-form.xlsx"); }
        catch(EmployeeRuleException ex) { ErrorMessage=ex.Message; return RedirectToPage(new {roleDashboard=Definition.Slug}); }
    }
    public async Task<IActionResult> OnPostHrDetailsAsync(string roleDashboard, CancellationToken ct)
    {
        var denied=await AuthorizeAsync(roleDashboard,ct); if(denied!=null)return denied;
        try { await imports.ApplyHrDetailsAsync(BatchId,RowVersion,HrValues,ct); }
        catch(EmployeeRuleException ex) { ErrorMessage=ex.Message; }
        return RedirectToPage(new {roleDashboard=Definition.Slug,id=BatchId});
    }
    public async Task<IActionResult> OnPostUploadAsync(string roleDashboard, CancellationToken ct)
    {
        var denied = await AuthorizeAsync(roleDashboard, ct); if (denied != null) return denied;
        try
        {
            if (Workbook == null || Workbook.Length == 0 || Workbook.Length > EmployeeImportWorkbook.MaxBytes)
                throw new EmployeeRuleException("Choose an .xlsx workbook between 1 byte and 2 MB.");
            using var stream = Workbook.OpenReadStream();
            var id = await imports.UploadAsync(Workbook.FileName, stream, ct, allowMapping: true, sheetName: WorksheetName, headerRow: HeaderRow);
            return RedirectToPage(new { roleDashboard = Definition.Slug, id });
        }
        catch (EmployeeRuleException ex) { ErrorMessage = ex.Message; return RedirectToPage(new { roleDashboard = Definition.Slug }); }
    }
    public async Task<IActionResult> OnPostMappingAsync(string roleDashboard, CancellationToken ct)
    {
        var denied = await AuthorizeAsync(roleDashboard, ct); if (denied != null) return denied;
        try
        {
            if (!ModelState.IsValid) throw new EmployeeRuleException("Choose valid source columns.");
            await imports.ApplyMappingAsync(BatchId, RowVersion, ColumnMap, ct);
        }
        catch (EmployeeRuleException ex) { ErrorMessage = ex.Message; }
        return RedirectToPage(new { roleDashboard = Definition.Slug, id = BatchId });
    }
    public async Task<IActionResult> OnPostConfirmAsync(string roleDashboard, CancellationToken ct)
    {
        var denied = await AuthorizeAsync(roleDashboard, ct); if (denied != null) return denied;
        try { await imports.ConfirmAsync(BatchId, RowVersion, ConfirmReviewed, ct); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (EmployeeRuleException ex) { ErrorMessage = ex.Message; }
        return RedirectToPage(new { roleDashboard = Definition.Slug, id = BatchId });
    }
    public async Task<IActionResult> OnPostCancelAsync(string roleDashboard, CancellationToken ct)
    {
        var denied = await AuthorizeAsync(roleDashboard, ct); if (denied != null) return denied;
        try { await imports.CancelAsync(BatchId, RowVersion, ct); }
        catch (EmployeeRuleException ex) { ErrorMessage = ex.Message; }
        return RedirectToPage(new { roleDashboard = Definition.Slug, id = BatchId });
    }
}
