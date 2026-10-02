using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace HrmsLogin.Pages.Dashboard;

/// <summary>
/// Add Employee: one scrolling form that creates the complete employee record and,
/// the employee's mandatory login account with one user group,
/// in a single transaction. Submitted identity, statutory, bank and dependant numbers
/// are never logged; the onboarding default password is never shown.
/// </summary>
[Authorize]
// Razor Pages ignore filter attributes on handler methods; this validates every
// non-GET request (the POST handler) while leaving GET untouched.
[AutoValidateAntiforgeryToken]
public sealed class AddEmployeeModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    AddEmployeeAccessService accessService,
    EmployeeCreationService creation,
    ISystemParameterService systemParameters,
    UserGroupGrantService userGroups,
    IOnboardingPasswordProvider onboardingPassword,
    IMemoryCache cache) : PageModel
{
    private static readonly object TokenGate = new();
    private long _companyId;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public AddEmployeeAccess Access { get; private set; } = AddEmployeeAccess.None;
    [BindProperty] public EmployeeCreationInput Input { get; set; } = new();
    [BindProperty] public string? SubmissionToken { get; set; }
    [TempData] public string? SuccessMessage { get; set; }
    [TempData] public string? WarningMessage { get; set; }

    public sealed record Choice(long Id, string Label);
    public sealed record PositionChoice(long Id, string Title, string DepartmentName, string GradeLabel, long? BranchId);
    public List<Choice> Branches { get; private set; } = [];
    public List<PositionChoice> Positions { get; private set; } = [];
    public List<Choice> Superiors { get; private set; } = [];
    public List<ReferenceValue> References { get; private set; } = [];
    public IEnumerable<ReferenceValue> Ref(string type) => References.Where(r => r.ReferenceType.TypeCode == type);
    public IEnumerable<ReferenceValue> StatusChoices => Ref("EMPLOYMENT_STATUS").Where(r => r.ValueCode is "PROBATION" or "CONFIRMED");
    public string CurrencyCode { get; private set; } = SystemParameterRuntimeValues.Defaults.DefaultCurrency;
    public bool HasTopLevelEmployee { get; private set; }
    public bool ShowDuplicateAcknowledgement { get; private set; }
    public bool CanOpenEmployeeList { get; private set; }
    /// <summary>User groups the signed-in user may give (server-filtered; re-checked on POST).</summary>
    public IReadOnlyList<GrantableUserGroup> UserGroups { get; private set; } = [];
    /// <summary>False when the hashed global default password is missing or unavailable.</summary>
    public bool DefaultPasswordConfigured { get; private set; }

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken ct)
    {
        var denied = await AuthorizeAsync(roleDashboard, ct);
        if (denied is not null) return denied;
        await LoadChoicesAsync(ct);
        var today = EmployeeLifecycleService.Today;
        Input.Employment.DateOfJoining = today;
        Input.Employment.StatusId = StatusChoices.FirstOrDefault(r => r.ValueCode == "PROBATION")?.Id;
        Input.Employment.ProbationEndDate = today.AddMonths(3);
        Input.Employment.EmploymentTypeId = Ref("EMPLOYMENT_TYPE").FirstOrDefault()?.Id;
        Input.EmergencyContacts = [new()];
        Input.PrimaryEmergencyContact = 0;
        // Add Employee creates the login account; HR types the email and picks the group.
        Input.LoginAccount = new() { CreateLogin = true };
        IssueToken();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string roleDashboard, CancellationToken ct)
    {
        var denied = await AuthorizeAsync(roleDashboard, ct);
        if (denied is not null) return denied;
        if (!TryConsumeToken())
        {
            ModelState.AddModelError(string.Empty, "This form was already submitted or has expired. Check the Employee List before adding this employee again.");
            KeepAcknowledgementOnlyForSameIdentity();
            return await RenderAsync(ct);
        }

        // Add Employee always creates the matching user account. The service still keeps
        // its optional-account shape so other workflows (such as offer conversion) remain compatible.
        Input.LoginAccount ??= new();
        Input.LoginAccount.CreateLogin = true;

        try
        {
            if (!ModelState.IsValid) throw new EmployeeRuleException("Review the highlighted fields.");
            var result = await creation.CreateAsync(Input, ct);
            SuccessMessage = result.LoginEmail is { } loginEmail
                ? $"{result.FullName} was added as {result.EmployeeNo}. A login was created for {loginEmail} in group {result.UserGroupName}; they must change the password at first sign-in."
                : $"{result.FullName} was added as {result.EmployeeNo}. No login account was created.";
            var warnings = new[] { result.Warning, result.LoginWarning }.Where(w => !string.IsNullOrWhiteSpace(w)).ToArray();
            WarningMessage = warnings.Length == 0 ? null : string.Join(" ", warnings);
            if (await CanOpenEmployeeListAsync(ct))
                return RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard = Definition.Slug, scope = "company", mode = "details", id = result.EmployeeId });
            // An add-only user has no Employee List access; stay here rather than land on a 403.
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            // Nothing was saved. The message never contains submitted values.
            db.ChangeTracker.Clear();
            ModelState.AddModelError(string.Empty, ex is EmployeeRuleException ? ex.Message
                : "The employee could not be saved because the data changed or conflicts with existing records. Nothing was saved; review and try again.");
            if (ex is DuplicateIdentityException duplicate)
            {
                // A fresh warning for the identity just checked: issue its token and
                // require a new, explicit tick. An older acknowledgement never carries over.
                Input.DuplicateAcknowledgementToken = duplicate.AcknowledgementToken;
                Input.AcknowledgeDuplicate = false;
                ModelState.Remove("Input.DuplicateAcknowledgementToken");
                ModelState.Remove("Input.AcknowledgeDuplicate");
                ShowDuplicateAcknowledgement = true;
            }
            else
            {
                // Another rule failed. Keep a pending acknowledgement only while the
                // posted identity is still the one it was issued for.
                KeepAcknowledgementOnlyForSameIdentity();
            }
            return await RenderAsync(ct);
        }
    }

    private async Task<IActionResult?> AuthorizeAsync(string roleDashboard, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition is null) return Forbid();
        if (User.GetCompanyId() is not { } companyId) return Forbid();
        _companyId = companyId;
        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        Access = await accessService.ResolveAsync(User, ct);
        return Access.Allowed ? null : Forbid();
    }

    /// <summary>
    /// After a non-duplicate failure, the acknowledgement (token and tick) survives only
    /// when the posted identity still matches the identity it was issued for. Otherwise
    /// it is cleared, so a changed identity always gets its own warning.
    /// </summary>
    private void KeepAcknowledgementOnlyForSameIdentity()
    {
        if (!string.IsNullOrEmpty(Input.DuplicateAcknowledgementToken)
            && creation.IsAcknowledgementForIdentity(Input.DuplicateAcknowledgementToken, Input.Personal.IdentityNumber))
        {
            ShowDuplicateAcknowledgement = true;
            return;
        }
        Input.DuplicateAcknowledgementToken = null;
        Input.AcknowledgeDuplicate = false;
        ModelState.Remove("Input.DuplicateAcknowledgementToken");
        ModelState.Remove("Input.AcknowledgeDuplicate");
        ShowDuplicateAcknowledgement = false;
    }

    private async Task<bool> CanOpenEmployeeListAsync(CancellationToken ct)
    {
        if (navigation.IsDatabaseDriven) return await navigation.GetModuleAccessAsync(User, "employee-list", ct) != null;
        // Same built-in rule EmployeeList applies when navigation is not database driven.
        return User.FindFirstValue(ClaimTypes.Role) is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER";
    }

    /// <summary>Re-render after a rejected POST. Posted values stay in the form (never logged).</summary>
    private async Task<IActionResult> RenderAsync(CancellationToken ct)
    {
        await LoadChoicesAsync(ct);
        IssueToken();
        return Page();
    }

    private async Task LoadChoicesAsync(CancellationToken ct)
    {
        Input.LoginAccount ??= new() { CreateLogin = true };
        Input.LoginAccount.CreateLogin = true;
        UserGroups = await userGroups.GetGrantableAsync(ct);
        DefaultPasswordConfigured = await onboardingPassword.IsConfiguredAsync(ct);
        CanOpenEmployeeList = await CanOpenEmployeeListAsync(ct);
        CurrencyCode = (await systemParameters.GetRuntimeValuesAsync(ct)).DefaultCurrency;
        References = await db.ReferenceValues.AsNoTracking().Include(r => r.ReferenceType)
            .Where(r => (r.CompanyId == null || r.CompanyId == _companyId) && r.DeletedAt == null && r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.ValueName).ToListAsync(ct);
        Branches = await db.BranchSites.AsNoTracking()
            .Where(b => b.CompanyId == _companyId && b.IsActive && b.DeletedAt == null)
            .OrderBy(b => b.SiteName).Select(b => new Choice(b.Id, b.SiteName)).ToListAsync(ct);
        Positions = await db.Positions.AsNoTracking()
            .Where(p => p.CompanyId == _companyId && p.IsActive && p.DeletedAt == null && p.Department.IsActive && p.Department.DeletedAt == null)
            .OrderBy(p => p.PositionTitle)
            .Select(p => new PositionChoice(p.Id, p.PositionTitle, p.Department.DepartmentName,
                p.JobGrade.GradeName + " (" + p.JobGrade.GradeCode + ")", p.Department.BranchId))
            .ToListAsync(ct);
        Superiors = await db.Employees.AsNoTracking()
            .Where(e => e.CompanyId == _companyId && e.IsActive && e.DeletedAt == null)
            .OrderBy(e => e.FullName).Select(e => new Choice(e.Id, e.EmployeeNo + " · " + e.FullName)).ToListAsync(ct);
        HasTopLevelEmployee = await db.Employees.AnyAsync(e => e.CompanyId == _companyId && e.IsActive && e.DeletedAt == null && e.SuperiorId == null, ct);
    }

    /* One-time submission token: a second POST of the same form (double click,
       refresh-resubmit) cannot create a second employee. The cache is per process.
       Memory is bounded: one cache entry per user holding at most MaxLiveTokens
       tokens (the newest win), so reloading the page cannot grow the cache. A few
       live tokens let two open tabs both submit once. */
    internal const int MaxLiveTokens = 5;
    internal static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(2);

    private string TokenListKey => $"add-employee-submit:{User.FindFirstValue(ClaimTypes.NameIdentifier)}";

    private void IssueToken()
    {
        SubmissionToken = Guid.NewGuid().ToString("N");
        lock (TokenGate)
        {
            var live = cache.TryGetValue(TokenListKey, out string[]? existing) && existing is not null ? existing : [];
            cache.Set(TokenListKey, live.Append(SubmissionToken).TakeLast(MaxLiveTokens).ToArray(), TokenLifetime);
        }
        ModelState.Remove(nameof(SubmissionToken)); // Render the new token, not the posted one.
    }

    private bool TryConsumeToken()
    {
        var token = SubmissionToken;
        if (string.IsNullOrWhiteSpace(token) || token.Length != 32 || !token.All(Uri.IsHexDigit)) return false;
        lock (TokenGate)
        {
            if (!cache.TryGetValue(TokenListKey, out string[]? live) || live is null) return false;
            var index = Array.FindIndex(live, candidate => string.Equals(candidate, token, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return false;
            var remaining = live.Where((_, position) => position != index).ToArray();
            if (remaining.Length == 0) cache.Remove(TokenListKey);
            else cache.Set(TokenListKey, remaining, TokenLifetime);
            return true;
        }
    }
}
