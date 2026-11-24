using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class PcbProfilesModel : PageModel
{
    public const int PageSize = 20;

    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _company;
    private readonly IHrmsAuditWriter _audit;
    private readonly INavigationPermissionService _navigation;

    public PcbProfilesModel(
        HrmsDbContext context,
        ICurrentCompanyContext company,
        IHrmsAuditWriter audit,
        INavigationPermissionService navigation
    )
    {
        _context = context;
        _company = company;
        _audit = audit;
        _navigation = navigation;
    }

    [BindProperty(SupportsGet = true)]
    public int Year { get; set; } = DateTime.Today.Year;

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty(SupportsGet = true, Name = "employee")]
    public long? SelectedId { get; set; }

    [BindProperty]
    public ProfileInput Input { get; set; } = new();

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public bool CanEdit { get; private set; }
    public bool PanelOpen { get; private set; }
    public string SelectedName { get; private set; } = "";
    public List<Row> Rows { get; private set; } = new();
    public int Total { get; private set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));

    public sealed record Row(
        long Id,
        string Name,
        string? No,
        bool HasProfile,
        string Residency,
        int Category,
        int Children
    );

    public class ProfileInput
    {
        public long EmployeeId { get; set; }
        public string ResidencyStatus { get; set; } = "Resident";
        public int TaxCategory { get; set; } = 1;
        public int ChildrenStandard { get; set; }
        public int ChildrenHigherEducation { get; set; }
        public int DisabledChildren { get; set; }
        public int DisabledChildrenHigherEducation { get; set; }
        public bool IsDisabledIndividual { get; set; }
        public bool IsSpouseDisabled { get; set; }
        public decimal BroughtForwardGross { get; set; }
        public decimal BroughtForwardEpf { get; set; }
        public decimal BroughtForwardMtd { get; set; }
        public decimal BroughtForwardZakat { get; set; }
        public decimal BroughtForwardReliefs { get; set; }
        public DateTime? Tp1ReceivedOn { get; set; }
        public DateTime? Tp3ReceivedOn { get; set; }
        public string? Remarks { get; set; }
    }

    private string Actor => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";

    private async Task<bool> ResolveAccessAsync()
    {
        var access = await _navigation.GetModuleAccessAsync(
            User,
            "pcb-profiles",
            HttpContext.RequestAborted
        );
        if (access == null)
            return false;
        CanEdit = access.IsSystemAccount || access.CanEdit;
        return true;
    }

    private IQueryable<Employee> CompanyEmployees(long companyId) =>
        _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await ResolveAccessAsync())
            return Forbid();
        var companyId = _company.RequireCompanyId();

        var q = CompanyEmployees(companyId);
        var term = Search?.Trim();
        if (!string.IsNullOrEmpty(term))
            q = q.Where(e => e.FullName!.Contains(term) || e.EmployeeNo!.Contains(term));

        Total = await q.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, Pages);
        var page = await q.OrderBy(e => e.FullName)
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .Select(e => new
            {
                e.Id,
                e.FullName,
                e.EmployeeNo,
            })
            .ToListAsync();

        var ids = page.Select(p => p.Id).ToList();
        var profiles = await _context
            .Set<EmployeePcbProfile>()
            .AsNoTracking()
            .Where(p => p.TaxYear == Year && ids.Contains(p.EmployeeId))
            .ToDictionaryAsync(p => p.EmployeeId);

        Rows = page.Select(p =>
            {
                profiles.TryGetValue(p.Id, out var pr);
                return new Row(
                    p.Id,
                    p.FullName ?? "",
                    p.EmployeeNo,
                    pr != null,
                    pr?.ResidencyStatus ?? "Resident",
                    pr?.TaxCategory ?? 1,
                    pr?.QualifyingChildCount ?? 0
                );
            })
            .ToList();

        if (SelectedId.HasValue && CanEdit)
        {
            var emp = await CompanyEmployees(companyId)
                .Where(e => e.Id == SelectedId.Value)
                .Select(e => new { e.Id, e.FullName })
                .FirstOrDefaultAsync();
            if (emp != null)
            {
                SelectedName = emp.FullName ?? "";
                var pr = await _context
                    .Set<EmployeePcbProfile>()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.EmployeeId == emp.Id && p.TaxYear == Year);
                Input =
                    pr == null
                        ? new ProfileInput { EmployeeId = emp.Id }
                        : new ProfileInput
                        {
                            EmployeeId = emp.Id,
                            ResidencyStatus = pr.ResidencyStatus,
                            TaxCategory = pr.TaxCategory,
                            ChildrenStandard = pr.ChildrenStandard,
                            ChildrenHigherEducation = pr.ChildrenHigherEducation,
                            DisabledChildren = pr.DisabledChildren,
                            DisabledChildrenHigherEducation = pr.DisabledChildrenHigherEducation,
                            IsDisabledIndividual = pr.IsDisabledIndividual,
                            IsSpouseDisabled = pr.IsSpouseDisabled,
                            BroughtForwardGross = pr.BroughtForwardGross,
                            BroughtForwardEpf = pr.BroughtForwardEpf,
                            BroughtForwardMtd = pr.BroughtForwardMtd,
                            BroughtForwardZakat = pr.BroughtForwardZakat,
                            BroughtForwardReliefs = pr.BroughtForwardReliefs,
                            Tp1ReceivedOn = pr.Tp1ReceivedOn?.ToDateTime(TimeOnly.MinValue),
                            Tp3ReceivedOn = pr.Tp3ReceivedOn?.ToDateTime(TimeOnly.MinValue),
                            Remarks = pr.Remarks,
                        };
                PanelOpen = true;
            }
        }
        return Page();
    }

    private static Dictionary<string, object?> Snapshot(EmployeePcbProfile p) =>
        new()
        {
            ["Residency"] = p.ResidencyStatus,
            ["Category"] = p.TaxCategory,
            ["Children (standard)"] = p.ChildrenStandard,
            ["Children (higher education)"] = p.ChildrenHigherEducation,
            ["Disabled children"] = p.DisabledChildren,
            ["Disabled children (higher education)"] = p.DisabledChildrenHigherEducation,
            ["Disabled individual"] = p.IsDisabledIndividual,
            ["Disabled spouse"] = p.IsSpouseDisabled,
            ["Brought forward gross"] = p.BroughtForwardGross,
            ["Brought forward EPF"] = p.BroughtForwardEpf,
            ["Brought forward MTD"] = p.BroughtForwardMtd,
            ["Brought forward zakat"] = p.BroughtForwardZakat,
            ["Brought forward reliefs"] = p.BroughtForwardReliefs,
        };

    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (!await ResolveAccessAsync() || !CanEdit)
            return Forbid();
        var companyId = _company.RequireCompanyId();

        IActionResult Back(string msg, bool ok)
        {
            IsSuccess = ok;
            Message = msg;
            return RedirectToPage(
                new
                {
                    Year,
                    Search,
                    PageNumber,
                    employee = Input.EmployeeId,
                }
            );
        }

        var i = Input;
        if (!await CompanyEmployees(companyId).AnyAsync(e => e.Id == i.EmployeeId))
            return NotFound();
        if (i.ResidencyStatus is not ("Resident" or "NonResident"))
            return Back(Loc.T("Choose a residency status."), false);
        if (i.TaxCategory is < 1 or > 3)
            return Back(Loc.T("Choose a tax category."), false);

        var counts = new[]
        {
            i.ChildrenStandard,
            i.ChildrenHigherEducation,
            i.DisabledChildren,
            i.DisabledChildrenHigherEducation,
        };
        if (counts.Any(c => c is < 0 or > 30))
            return Back(Loc.T("Child counts must be between 0 and 30."), false);

        var amounts = new[]
        {
            i.BroughtForwardGross,
            i.BroughtForwardEpf,
            i.BroughtForwardMtd,
            i.BroughtForwardZakat,
            i.BroughtForwardReliefs,
        };
        if (amounts.Any(a => a is < 0m or > 100_000_000m))
            return Back(Loc.T("Brought-forward amounts must be between 0 and 100,000,000."), false);

        var profile = await _context
            .Set<EmployeePcbProfile>()
            .FirstOrDefaultAsync(p => p.EmployeeId == i.EmployeeId && p.TaxYear == Year);
        var before = profile == null ? new Dictionary<string, object?>() : Snapshot(profile);

        if (profile == null)
        {
            profile = new EmployeePcbProfile
            {
                EmployeeId = i.EmployeeId,
                TaxYear = Year,
                CreatedBy = Actor,
            };
            _context.Add(profile);
        }
        else
        {
            profile.UpdatedAt = DateTime.UtcNow;
            profile.UpdatedBy = Actor;
        }

        profile.ResidencyStatus = i.ResidencyStatus;
        profile.TaxCategory = i.TaxCategory;
        profile.ChildrenStandard = i.ChildrenStandard;
        profile.ChildrenHigherEducation = i.ChildrenHigherEducation;
        profile.DisabledChildren = i.DisabledChildren;
        profile.DisabledChildrenHigherEducation = i.DisabledChildrenHigherEducation;
        profile.IsDisabledIndividual = i.IsDisabledIndividual;
        profile.IsSpouseDisabled = i.IsSpouseDisabled && i.TaxCategory == 2;
        profile.BroughtForwardGross = i.BroughtForwardGross;
        profile.BroughtForwardEpf = i.BroughtForwardEpf;
        profile.BroughtForwardMtd = i.BroughtForwardMtd;
        profile.BroughtForwardZakat = i.BroughtForwardZakat;
        profile.BroughtForwardReliefs = i.BroughtForwardReliefs;
        profile.Tp1ReceivedOn = i.Tp1ReceivedOn.HasValue
            ? DateOnly.FromDateTime(i.Tp1ReceivedOn.Value)
            : null;
        profile.Tp3ReceivedOn = i.Tp3ReceivedOn.HasValue
            ? DateOnly.FromDateTime(i.Tp3ReceivedOn.Value)
            : null;
        profile.Remarks = string.IsNullOrWhiteSpace(i.Remarks) ? null : i.Remarks.Trim();

        await _context.SaveChangesAsync();

        var changes = new List<AuditChange>();
        foreach (var (key, value) in Snapshot(profile))
        {
            before.TryGetValue(key, out var old);
            if (!Equals(old, value))
                changes.Add(
                    new AuditChange
                    {
                        Field = key,
                        OldValue = old,
                        NewValue = value,
                    }
                );
        }
        if (changes.Count > 0)
        {
            _audit.RecordChanges(
                "EmployeePcbProfile",
                AuditAction.Update,
                profile.Id,
                $"Updated PCB profile for employee {i.EmployeeId} ({Year})",
                "PCB profile",
                changes
            );
            await _context.SaveChangesAsync();
        }

        return Back(Loc.T("PCB profile saved. Refresh the payroll run to apply it."), true);
    }
}
