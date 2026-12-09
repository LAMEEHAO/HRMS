using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Approvals;

/// <summary>
/// Set up multi-level approval: which requests (e.g. claims of RM 100 and above) need approval from
/// more than one person, and who approves at each level, in order. A request that matches no flow
/// keeps its normal single-step approval.
/// </summary>
[Authorize]
public abstract class ApprovalSetupBase(
    HrmsDbContext db,
    ICurrentCompanyContext companyContext,
    ApprovalFlowService approvals,
    INavigationPermissionService navigation,
    IHrmsAuditWriter audit
) : PageModel
{
    // What differs between the setup pages: which module grants access, which approval processes
    // the page manages, and its wording. Everything else is shared.
    protected abstract string ModuleSlug { get; }
    protected abstract string[] ProcessCodes { get; }
    public abstract string PageTitle { get; }
    public abstract string PageDescription { get; }
    public abstract string Example { get; }

    private bool Manages(string? processCode) =>
        processCode != null && ProcessCodes.Contains(processCode, StringComparer.OrdinalIgnoreCase);

    private const int MaxLevels = 8;

    // Roles that never approve business requests.
    private static readonly string[] HiddenRoles = ["CANDIDATE", "RESIDENT"];

    public string CurrentCompanyName { get; set; } = string.Empty;
    public List<FlowRow> Flows { get; set; } = new();
    public List<ProcessOption> Processes { get; set; } = new();
    public List<RoleOption> Roles { get; set; } = new();
    public List<EmployeeOption> Employees { get; set; } = new();

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    [BindProperty]
    public FlowInput Input { get; set; } = new();

    private long CompanyId => companyContext.RequireCompanyId();

    private long? CurrentUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    /// <summary>May see the approval flows. A module the user has been given at all means they may view it.</summary>
    public bool CanView { get; private set; }

    /// <summary>May add, change and turn flows on or off.</summary>
    public bool CanEdit { get; private set; }

    private async Task ResolveAccessAsync()
    {
        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(
                User,
                ModuleSlug,
                HttpContext.RequestAborted
            );
            CanView = access != null;
            CanEdit = access?.CanEdit == true;
        }
        else
        {
            CanEdit = User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN");
            CanView = CanEdit;
        }
    }

    // Changing flows needs the Edit right.
    private async Task<bool> CanManageAsync()
    {
        await ResolveAccessAsync();
        return CanEdit;
    }

    // Anyone signed in can open the page. Without the View right it only says so and loads no
    // flows; with View but not Edit it is read-only; with Edit the buttons appear.
    public async Task<IActionResult> OnGetAsync()
    {
        await ResolveAccessAsync();
        if (CanView)
            await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        var companyId = CompanyId;
        CurrentCompanyName =
            await db
                .Companies.Where(c => c.Id == companyId)
                .Select(c => c.CompanyName)
                .FirstOrDefaultAsync()
            ?? Loc.T("Current Company");

        var codes = ProcessCodes;
        Processes = approvals
            .Processes.Where(p => Manages(p.ProcessCode))
            .Select(p => new ProcessOption
            {
                Code = p.ProcessCode,
                Name = p.ProcessName,
                ValueLabel = p.ValueLabel,
                CategoryLabel = p.CategoryLabel,
                Categories = p.Categories.ToList(),
            })
            .ToList();

        var roles = await db
            .Roles.AsNoTracking()
            .Where(r => r.IsActive && r.DeletedAt == null && !HiddenRoles.Contains(r.RoleCode))
            .OrderBy(r => r.RoleName)
            .ToListAsync();
        Roles = roles.Select(r => new RoleOption { Code = r.RoleCode, Name = r.RoleName }).ToList();
        var roleNames = roles.ToDictionary(
            r => r.RoleCode,
            r => r.RoleName,
            StringComparer.OrdinalIgnoreCase
        );

        var employees = await db
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null)
            .OrderBy(e => e.FullName)
            .Select(e => new
            {
                e.Id,
                e.EmployeeNo,
                e.FullName,
                e.IsActive,
            })
            .ToListAsync();
        var employeeNames = employees.ToDictionary(e => e.Id, e => Label(e.EmployeeNo, e.FullName));
        Employees = employees
            .Where(e => e.IsActive)
            .Select(e => new EmployeeOption { Id = e.Id, Name = employeeNames[e.Id] })
            .ToList();

        var flows = await db
            .ApprovalFlows.AsNoTracking()
            .Include(f => f.Levels)
            .Where(f => f.CompanyId == companyId && codes.Contains(f.ProcessCode))
            .OrderByDescending(f => f.IsActive)
            .ThenBy(f => f.ProcessCode)
            .ThenBy(f => f.Name)
            .ToListAsync();

        Flows = flows
            .Select(f =>
            {
                var process = Processes.FirstOrDefault(p => p.Code == f.ProcessCode);
                var levels = f.Levels.OrderBy(l => l.LevelOrder).ToList();
                return new FlowRow
                {
                    Flow = f,
                    ProcessName = process != null ? Loc.T(process.Name) : f.ProcessCode,
                    Scope = ScopeText(f, process),
                    LevelTexts = levels
                        .Select(l => $"{l.LevelName}: {ApproverText(l, roleNames, employeeNames)}")
                        .ToList(),
                    Levels = levels,
                };
            })
            .ToList();
    }

    private static string Label(string? employeeNo, string? fullName)
    {
        var name = string.IsNullOrWhiteSpace(fullName) ? Loc.T("Employee") : fullName.Trim();
        return string.IsNullOrWhiteSpace(employeeNo) ? name : $"{employeeNo.Trim()} – {name}";
    }

    private static string ApproverText(
        ApprovalFlowLevel level,
        Dictionary<string, string> roleNames,
        Dictionary<long, string> employeeNames
    ) =>
        level.ApproverType switch
        {
            ApprovalApproverType.Role => level.RoleCode != null
            && roleNames.TryGetValue(level.RoleCode, out var role)
                ? role
                : level.RoleCode ?? Loc.T("Role"),
            ApprovalApproverType.Employee => level.ApproverEmployeeId.HasValue
            && employeeNames.TryGetValue(level.ApproverEmployeeId.Value, out var emp)
                ? emp
                : Loc.T("Specific employee"),
            _ => Loc.T(ApprovalApproverType.Label(level.ApproverType)),
        };

    private static string ScopeText(ApprovalFlow flow, ProcessOption? process)
    {
        var parts = new List<string>
        {
            flow.Category == null
                ? Loc.T($"All {(process?.CategoryLabel ?? "category").ToLowerInvariant()}s")
                : Loc.T(flow.Category),
        };
        var label = Loc.T(process?.ValueLabel ?? "Value");
        if (flow.MinValue.HasValue && flow.MaxValue.HasValue)
            parts.Add(Loc.T("{0}: {1} up to (not including) {2}", label, flow.MinValue.Value.ToString("N2"), flow.MaxValue.Value.ToString("N2")));
        else if (flow.MinValue.HasValue)
            parts.Add(Loc.T("{0}: {1} and above", label, flow.MinValue.Value.ToString("N2")));
        else if (flow.MaxValue.HasValue)
            parts.Add(Loc.T("{0}: below {1}", label, flow.MaxValue.Value.ToString("N2")));
        else
            parts.Add(Loc.T($"Any {(process?.ValueLabel ?? "Value").ToLowerInvariant()}"));
        return string.Join(" · ", parts);
    }

    // =========================================================
    // SAVE
    // =========================================================

    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (!await CanManageAsync())
            return Forbid();
        var companyId = CompanyId;

        var name = Input.Name?.Trim() ?? string.Empty;
        var handler = approvals.HandlerFor(Input.ProcessCode);
        if (handler != null && !Manages(handler.ProcessCode))
            handler = null; // a process that belongs to another setup page
        var errors = new List<string>();

        if (handler == null)
            errors.Add(Loc.T("Choose what the approval applies to."));
        if (name.Length == 0)
            errors.Add(Loc.T("Give the approval flow a name."));
        else if (name.Length > 100)
            errors.Add(Loc.T("The name can be at most 100 characters."));

        var processCode = handler?.ProcessCode ?? string.Empty;
        if (
            handler != null
            && name.Length > 0
            && await db.ApprovalFlows.AnyAsync(f =>
                f.CompanyId == companyId
                && f.ProcessCode == processCode
                && f.Id != Input.Id
                && f.Name.ToLower() == name.ToLower()
            )
        )
            errors.Add(Loc.T("A flow named '{0}' already exists for this process.", name));

        string? category = string.IsNullOrWhiteSpace(Input.Category) ? null : Input.Category.Trim();
        if (category != null && handler != null)
        {
            category = handler.Categories.FirstOrDefault(c =>
                string.Equals(c, category, StringComparison.OrdinalIgnoreCase)
            );
            if (category == null)
                errors.Add(Loc.T("Choose a valid {0}.", Loc.T(handler.CategoryLabel).ToLower(CultureInfo.CurrentUICulture)));
        }

        if (Input.MinValue is < 0 || Input.MaxValue is < 0)
            errors.Add(Loc.T("Limits cannot be negative."));
        decimal? minValue = Input.MinValue is decimal minimum ? decimal.Round(minimum, 2) : null;
        decimal? maxValue = Input.MaxValue is decimal maximum ? decimal.Round(maximum, 2) : null;
        if (minValue.HasValue && maxValue.HasValue && maxValue <= minValue)
            errors.Add(Loc.T("The upper limit must be higher than the lower limit."));

        // Levels
        var levelInputs = (Input.Levels ?? new()).Where(l => l != null).ToList();
        if (levelInputs.Count == 0)
            errors.Add(Loc.T("Add at least one approval level."));
        if (levelInputs.Count > MaxLevels)
            errors.Add(Loc.T("A flow can have at most {0} levels.", MaxLevels));

        var activeRoles = await db
            .Roles.AsNoTracking()
            .Where(r => r.IsActive && r.DeletedAt == null && !HiddenRoles.Contains(r.RoleCode))
            .Select(r => r.RoleCode)
            .ToListAsync();
        var employeeIds = levelInputs
            .Where(l =>
                l.ApproverType == ApprovalApproverType.Employee && l.ApproverEmployeeId.HasValue
            )
            .Select(l => l.ApproverEmployeeId!.Value)
            .Distinct()
            .ToList();
        var validEmployees = await db
            .Employees.AsNoTracking()
            .Where(e =>
                e.CompanyId == companyId
                && e.DeletedAt == null
                && e.IsActive
                && employeeIds.Contains(e.Id)
            )
            .Select(e => e.Id)
            .ToListAsync();

        var levels = new List<ApprovalFlowLevel>();
        for (var i = 0; i < levelInputs.Count; i++)
        {
            var input = levelInputs[i];
            var levelName = string.IsNullOrWhiteSpace(input.LevelName)
                ? $"Level {i + 1}"
                : input.LevelName.Trim();
            if (levelName.Length > 100)
                levelName = levelName[..100];
            var level = new ApprovalFlowLevel
            {
                LevelOrder = i + 1,
                LevelName = levelName,
                ApproverType = input.ApproverType ?? string.Empty,
            };
            if (!ApprovalApproverType.IsValid(input.ApproverType))
                errors.Add(Loc.T("Level {0}: choose who approves.", i + 1));
            else if (input.ApproverType == ApprovalApproverType.Role)
            {
                var code = activeRoles.FirstOrDefault(r =>
                    string.Equals(r, input.RoleCode, StringComparison.OrdinalIgnoreCase)
                );
                if (code == null)
                    errors.Add(Loc.T("Level {0}: choose a role.", i + 1));
                level.RoleCode = code;
            }
            else if (input.ApproverType == ApprovalApproverType.Employee)
            {
                if (
                    !input.ApproverEmployeeId.HasValue
                    || !validEmployees.Contains(input.ApproverEmployeeId.Value)
                )
                    errors.Add(Loc.T("Level {0}: choose an active employee of this company.", i + 1));
                level.ApproverEmployeeId = input.ApproverEmployeeId;
            }
            levels.Add(level);
        }

        ApprovalFlow? flow = null;
        if (Input.Id != 0)
        {
            flow = await db
                .ApprovalFlows.Include(f => f.Levels)
                .FirstOrDefaultAsync(f => f.Id == Input.Id && f.CompanyId == companyId);
            if (flow != null && !Manages(flow.ProcessCode))
                flow = null;
            if (flow == null)
                errors.Add(Loc.T("That approval flow no longer exists."));
        }

        // Two active flows must not both apply to the same request.
        if (errors.Count == 0 && Input.IsActive)
        {
            var candidate = new ApprovalFlow
            {
                Id = Input.Id,
                ProcessCode = processCode,
                Category = category,
                MinValue = minValue,
                MaxValue = maxValue,
            };
            var clash = await FindOverlapAsync(companyId, candidate);
            if (clash != null)
                errors.Add(
                    Loc.T("It overlaps with the active flow '{0}' (same scope and an overlapping range). Change the range or turn one of them off.", clash.Name)
                );
        }

        if (errors.Count > 0)
        {
            IsSuccess = false;
            Message = string.Join(" ", errors.Distinct());
            await LoadAsync();
            return Page();
        }

        var isCreate = flow == null;
        flow ??= new ApprovalFlow { CompanyId = companyId, CreatedBy = CurrentUserId() };
        var before = isCreate ? null : Describe(flow);

        flow.ProcessCode = processCode;
        flow.Name = name;
        flow.Category = category;
        flow.MinValue = minValue;
        flow.MaxValue = maxValue;
        flow.IsActive = Input.IsActive;
        flow.UpdatedAt = isCreate ? null : DateTime.UtcNow;
        flow.UpdatedBy = isCreate ? null : CurrentUserId();
        if (isCreate)
            db.ApprovalFlows.Add(flow);

        // Update the existing level rows in order, add new ones and drop the surplus; this never
        // needs two rows with the same order at once.
        var existing = flow.Levels.OrderBy(l => l.LevelOrder).ToList();
        for (var i = 0; i < levels.Count; i++)
        {
            var target = i < existing.Count ? existing[i] : null;
            if (target == null)
            {
                target = new ApprovalFlowLevel { LevelOrder = i + 1 };
                flow.Levels.Add(target);
            }
            target.LevelName = levels[i].LevelName;
            target.ApproverType = levels[i].ApproverType;
            target.RoleCode = levels[i].RoleCode;
            target.ApproverEmployeeId = levels[i].ApproverEmployeeId;
        }
        foreach (var surplus in existing.Skip(levels.Count))
            flow.Levels.Remove(surplus);

        try
        {
            await db.SaveChangesAsync();
            audit.Record(
                "ApprovalFlow",
                isCreate ? AuditAction.Create : AuditAction.Update,
                flow.Id,
                isCreate
                    ? $"Created approval flow '{flow.Name}'."
                    : $"Updated approval flow '{flow.Name}'.",
                new { Before = before, After = Describe(flow) }
            );
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            IsSuccess = false;
            Message =
                Loc.T("The approval flow could not be saved. A flow with that name may already exist.");
            db.ChangeTracker.Clear();
            await LoadAsync();
            return Page();
        }

        IsSuccess = true;
        Message = isCreate ? Loc.T("Approval flow created.") : Loc.T("Approval flow updated.");
        return RedirectToPage();
    }

    // Turn a flow on or off. Requests already in progress keep the levels they started with.
    public async Task<IActionResult> OnPostToggleAsync(long id)
    {
        if (!await CanManageAsync())
            return Forbid();
        var companyId = CompanyId;
        var flow = await db
            .ApprovalFlows.Include(f => f.Levels)
            .FirstOrDefaultAsync(f => f.Id == id && f.CompanyId == companyId);
        if (flow != null && !Manages(flow.ProcessCode))
            flow = null;
        if (flow == null)
        {
            IsSuccess = false;
            Message = Loc.T("Approval flow not found.");
            return RedirectToPage();
        }

        if (!flow.IsActive)
        {
            var clash = await FindOverlapAsync(companyId, flow);
            if (clash != null)
            {
                IsSuccess = false;
                Message =
                    Loc.T("Cannot turn '{0}' on: it overlaps with the active flow '{1}'.", flow.Name, clash.Name);
                return RedirectToPage();
            }
        }

        flow.IsActive = !flow.IsActive;
        flow.UpdatedAt = DateTime.UtcNow;
        flow.UpdatedBy = CurrentUserId();
        audit.Record(
            "ApprovalFlow",
            AuditAction.Update,
            flow.Id,
            $"{(flow.IsActive ? "Activated" : "Deactivated")} approval flow '{flow.Name}'.",
            new { flow.IsActive }
        );
        await db.SaveChangesAsync();
        IsSuccess = true;
        Message = flow.IsActive
            ? Loc.T("'{0}' is on. New requests that match it follow its levels.", flow.Name)
            : Loc.T("'{0}' is off. Requests already in progress continue; new ones use the next matching flow or the normal single approval.", flow.Name);
        return RedirectToPage();
    }

    private async Task<ApprovalFlow?> FindOverlapAsync(long companyId, ApprovalFlow candidate)
    {
        var others = await db
            .ApprovalFlows.AsNoTracking()
            .Where(f =>
                f.CompanyId == companyId
                && f.IsActive
                && f.ProcessCode == candidate.ProcessCode
                && f.Id != candidate.Id
            )
            .ToListAsync();
        return others.FirstOrDefault(o =>
            string.Equals(o.Category, candidate.Category, StringComparison.OrdinalIgnoreCase)
            && ApprovalFlowService.RangesOverlap(o, candidate)
        );
    }

    private static object Describe(ApprovalFlow flow) =>
        new
        {
            flow.Name,
            flow.ProcessCode,
            flow.Category,
            flow.MinValue,
            flow.MaxValue,
            flow.IsActive,
            Levels = flow
                .Levels.OrderBy(l => l.LevelOrder)
                .Select(l => new
                {
                    l.LevelOrder,
                    l.LevelName,
                    l.ApproverType,
                    l.RoleCode,
                    l.ApproverEmployeeId,
                })
                .ToList(),
        };

    // =========================================================
    // VIEW MODELS
    // =========================================================

    public sealed class FlowRow
    {
        public ApprovalFlow Flow { get; set; } = null!;
        public string ProcessName { get; set; } = string.Empty;
        public string Scope { get; set; } = string.Empty;
        public List<string> LevelTexts { get; set; } = new();
        public List<ApprovalFlowLevel> Levels { get; set; } = new();
    }

    public sealed class ProcessOption
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string ValueLabel { get; set; } = string.Empty;
        public string CategoryLabel { get; set; } = string.Empty;
        public List<string> Categories { get; set; } = new();
    }

    public sealed class RoleOption
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
    }

    public sealed class EmployeeOption
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public class FlowInput
    {
        public long Id { get; set; }
        public string? ProcessCode { get; set; }
        public string? Name { get; set; }
        public string? Category { get; set; }
        public decimal? MinValue { get; set; }
        public decimal? MaxValue { get; set; }
        public bool IsActive { get; set; } = true;
        public List<LevelInput> Levels { get; set; } = new();
    }

    public class LevelInput
    {
        public string? LevelName { get; set; }
        public string? ApproverType { get; set; }
        public string? RoleCode { get; set; }
        public long? ApproverEmployeeId { get; set; }
    }
}

// ---------------------------------------------------------------------
// The setup pages. Each manages only its own processes, under its own module (so access can be
// granted separately in Access Right Setup).
// ---------------------------------------------------------------------

/// <summary>Leave approval flows.</summary>
public sealed class LeaveApprovalSetupModel(
    HrmsDbContext db,
    ICurrentCompanyContext companyContext,
    ApprovalFlowService approvals,
    INavigationPermissionService navigation,
    IHrmsAuditWriter audit
) : ApprovalSetupBase(db, companyContext, approvals, navigation, audit)
{
    protected override string ModuleSlug => "leave-approval-setup";
    protected override string[] ProcessCodes => [ApprovalProcess.Leave];
    public override string PageTitle => Loc.T("Leave Approval Setup");
    public override string PageDescription =>
        Loc.T("Decide which leave requests need approval from more than one person, and who approves at each level");
    public override string Example => Loc.T("require two levels only for leave of 3 days and above");
}

/// <summary>Payroll approval flows: claims, overtime claims and bonuses.</summary>
public sealed class PayrollApprovalSetupModel(
    HrmsDbContext db,
    ICurrentCompanyContext companyContext,
    ApprovalFlowService approvals,
    INavigationPermissionService navigation,
    IHrmsAuditWriter audit
) : ApprovalSetupBase(db, companyContext, approvals, navigation, audit)
{
    protected override string ModuleSlug => "payroll-approval-setup";
    protected override string[] ProcessCodes =>
        [ApprovalProcess.Claim, ApprovalProcess.Overtime, ApprovalProcess.Bonus];
    public override string PageTitle => Loc.T("Payroll Approval Setup");
    public override string PageDescription =>
        Loc.T("Decide which claims, overtime claims and bonuses need approval from more than one person, and who approves at each level");
    public override string Example => Loc.T("require two levels only for claims of RM 100 and above");
}

/// <summary>The original combined page (every process). Kept so old links and bookmarks still work.</summary>
public sealed class ApprovalSetupModel(
    HrmsDbContext db,
    ICurrentCompanyContext companyContext,
    ApprovalFlowService approvals,
    INavigationPermissionService navigation,
    IHrmsAuditWriter audit
) : ApprovalSetupBase(db, companyContext, approvals, navigation, audit)
{
    protected override string ModuleSlug => "approval-setup";
    protected override string[] ProcessCodes =>
        [
            ApprovalProcess.Claim,
            ApprovalProcess.Leave,
            ApprovalProcess.Overtime,
            ApprovalProcess.Bonus,
        ];
    public override string PageTitle => Loc.T("Approval Setup");
    public override string PageDescription =>
        Loc.T("Decide which requests need approval from more than one person, and who approves at each level");
    public override string Example => Loc.T("require two levels only for claims of RM 100 and above");
}
