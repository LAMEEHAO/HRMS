using HrmsLogin.Services.Localization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

/// <summary>
/// Add Employee: one scrolling form that creates the complete employee record and,
/// the employee's mandatory login account with one user group,
/// in a single transaction. Submitted identity, statutory, bank and dependant numbers
/// are never logged. Once that transaction has committed, a password setup link is emailed
/// to the new account's login email; a delivery failure never undoes the employee.
/// </summary>
[Authorize]
// Razor Pages ignore filter attributes on handler methods; this validates every
// non-GET request (the POST handler) while leaving GET untouched.
[AutoValidateAntiforgeryToken]
[RequestSizeLimit(10 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 10 * 1024 * 1024)]
public sealed class AddEmployeeModel(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    AddEmployeeAccessService accessService,
    EmployeeCreationService creation,
    ISystemParameterService systemParameters,
    UserGroupGrantService userGroups,
    PasswordLinkService passwordLinks,
    FormSubmissionTokenService submissionTokens,
    ICompanyTimeService companyTime) : PageModel
{
    private const string SubmissionPurpose = "ADD_EMPLOYEE";
    private long _companyId;

    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public AddEmployeeAccess Access { get; private set; } = AddEmployeeAccess.None;
    [BindProperty] public EmployeeCreationInput Input { get; set; } = new();
    [BindProperty, ValidateNever] public IFormFile? ProfilePhoto { get; set; }
    [BindProperty, ValidateNever] public int PhotoRotation { get; set; }
    [BindProperty, ValidateNever] public double PhotoZoom { get; set; } = 1;
    [BindProperty, ValidateNever] public double PhotoPanX { get; set; }
    [BindProperty, ValidateNever] public double PhotoPanY { get; set; }
    [BindProperty] public string? SubmissionToken { get; set; }
    [TempData] public string? SuccessMessage { get; set; }
    [TempData] public string? WarningMessage { get; set; }

    public sealed record Choice(long Id, string Label);
    public sealed record PositionChoice(long Id, string Title, string DepartmentName, string GradeLabel, long? BranchId, int GradeLevel, long? ReportsToPositionId);
    public sealed record SupervisorOption(long Id, string Label, int GradeLevel, long PositionId);
    public sealed record SupervisorPositionGroup(long PositionId, string PositionTitle, string GradeName, int GradeLevel, List<SupervisorOption> Supervisors);
    public List<Choice> Branches { get; private set; } = [];
    public List<PositionChoice> Positions { get; private set; } = [];
    public List<Choice> Superiors { get; private set; } = [];
    public List<SupervisorPositionGroup> SupervisorGroups { get; private set; } = [];
    public List<ReferenceValue> References { get; private set; } = [];
    public IEnumerable<ReferenceValue> Ref(string type) => References.Where(r => r.ReferenceType.TypeCode == type);
    public IEnumerable<ReferenceValue> StatusChoices => Ref("EMPLOYMENT_STATUS").Where(r => r.ValueCode is "PROBATION" or "CONFIRMED");
    public string CurrencyCode { get; private set; } = SystemParameterRuntimeValues.Defaults.DefaultCurrency;
    public bool HasTopLevelEmployee { get; private set; }
    public bool HasOtherCompanyLeader { get; private set; }
    public int CurrentLeaderGradeLevel { get; private set; }
    public int HighestActiveGradeLevel { get; private set; }
    public string? CurrentLeaderLabel { get; private set; }
    public bool ShowDuplicateAcknowledgement { get; private set; }
    public bool CanOpenEmployeeList { get; private set; }
    public bool InPopup => Request.Query["popup"] == "1";
    public string? PopupDestination { get; private set; }
    /// <summary>User groups the signed-in user may give (server-filtered; re-checked on POST).</summary>
    public IReadOnlyList<GrantableUserGroup> UserGroups { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken ct)
    {
        var denied = await AuthorizeAsync(roleDashboard, ct);
        if (denied is not null) return denied;
        await LoadChoicesAsync(ct);
        var today = await companyTime.GetTodayAsync(ct);
        Input.Employment.DateOfJoining = today;
        Input.Employment.StatusId = StatusChoices.FirstOrDefault(r => r.ValueCode == "PROBATION")?.Id;
        Input.Employment.ProbationEndDate = today.AddMonths(3);
        Input.Employment.EmploymentTypeId = Ref("EMPLOYMENT_TYPE").FirstOrDefault()?.Id;
        Input.EmergencyContacts = [new()];
        Input.PrimaryEmergencyContact = 0;
        // Add Employee creates the login account; HR types the email and picks the group.
        Input.LoginAccount = new() { CreateLogin = true };
        await IssueTokenAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string roleDashboard, CancellationToken ct)
    {
        var denied = await AuthorizeAsync(roleDashboard, ct);
        if (denied is not null) return denied;
        if (!await ConsumeSubmissionTokenAsync(ct))
        {
            ModelState.AddModelError(string.Empty, Loc.T("This form was already submitted or has expired. Check the Employee List before adding this employee again."));
            KeepAcknowledgementOnlyForSameIdentity();
            return await RenderAsync(ct);
        }

        // Add Employee always creates the matching user account. The service still keeps
        // its optional-account shape so other workflows (such as offer conversion) remain compatible.
        Input.LoginAccount ??= new();
        Input.LoginAccount.CreateLogin = true;

        try
        {
            if (!ModelState.IsValid) throw new EmployeeRuleException(Loc.T("Review the highlighted fields."));
            ProcessedPicture? processedPhoto = null;
            if (ProfilePhoto is { Length: > 0 })
            {
                try
                {
                    processedPhoto = await PictureProcessor.ProcessAsync(
                        ProfilePhoto,
                        new PictureCrop(PhotoRotation, PhotoZoom, PhotoPanX, PhotoPanY),
                        company: false,
                        ct);
                }
                catch (PictureRuleException ex)
                {
                    throw new EmployeeRuleException(Loc.T(ex.Message));
                }
                catch (PictureBusyException)
                {
                    throw new EmployeeRuleException(Loc.T("Image processing is busy. Please try again shortly."));
                }
            }
            var result = await creation.CreateAsync(Input, ct, new EmployeeCreationOptions(ProfilePicture: processedPhoto));
            // The employee and login are committed. Only now is the setup link created and emailed
            // (never inside the transaction). SendSetupLinkAsync does not throw on delivery failure.
            var setup = result.UserId is { } newUserId
                ? await passwordLinks.SendSetupLinkAsync(newUserId, ct)
                : SetupLinkResult.NotEligible;
            SuccessMessage = result.LoginEmail is { } loginEmail
                ? Loc.T("{0} was added as {1}. A login was created for {2} in group {3}.", result.FullName, result.EmployeeNo, loginEmail, result.UserGroupName)
                    + (setup == SetupLinkResult.Sent ? " " + Loc.T("A password setup link (valid for 48 hours) was emailed to that address.") : string.Empty)
                : Loc.T("{0} was added as {1}. No login account was created.", result.FullName, result.EmployeeNo);
            var setupWarning = result.UserId.HasValue && setup != SetupLinkResult.Sent
                ? Loc.T("The setup email could not be sent, so the employee cannot sign in yet. Open the employee's Login account card and choose Resend setup link once email delivery works.")
                : null;
            var warnings = new[] { result.Warning, result.LoginWarning, setupWarning }.Where(w => !string.IsNullOrWhiteSpace(w)).ToArray();
            WarningMessage = warnings.Length == 0 ? null : string.Join(" ", warnings);
            if (await CanOpenEmployeeListAsync(ct))
            {
                var detailRoute = new { roleDashboard = Definition.Slug, scope = "company", mode = "details", id = result.EmployeeId };
                if (InPopup)
                {
                    PopupDestination = Url.Page("/Dashboard/EmployeeList", detailRoute);
                    if (PopupDestination is not null) return Page();
                }
                return RedirectToPage("/Dashboard/EmployeeList", detailRoute);
            }
            // An add-only user has no Employee List access; stay here rather than land on a 403.
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            // Nothing was saved. The message never contains submitted values.
            db.ChangeTracker.Clear();
            ModelState.AddModelError(string.Empty, ex is EmployeeRuleException ? ex.Message
                : Loc.T("The employee could not be saved because the data changed or conflicts with existing records. Nothing was saved; review and try again."));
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
            && creation.IsAcknowledgementForIdentity(Input.DuplicateAcknowledgementToken, Input.Personal.IdentityNumber, Input.Personal.PassportNumber))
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
        await IssueTokenAsync(ct);
        return Page();
    }

    private async Task LoadChoicesAsync(CancellationToken ct)
    {
        Input.LoginAccount ??= new() { CreateLogin = true };
        Input.LoginAccount.CreateLogin = true;
        if (Input.EmergencyContacts.Count == 0) Input.EmergencyContacts.Add(new());
        UserGroups = await userGroups.GetRecruitmentAssignableAsync(ct);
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
                p.JobGrade.GradeName + " (" + p.JobGrade.GradeCode + ")", p.Department.BranchId, p.JobGrade.GradeLevel, p.ReportsToPositionId))
            .ToListAsync(ct);

        var currentLeader = await db.Employees.AsNoTracking()
            .Where(e => e.CompanyId == _companyId && e.IsActive && e.DeletedAt == null && e.SuperiorId == null)
            .OrderByDescending(e => e.JobGrade != null ? e.JobGrade.GradeLevel : 0)
            .ThenBy(e => e.Id)
            .Select(e => new { Label = e.EmployeeNo + " · " + (e.FullName ?? "Employee"), GradeLevel = e.JobGrade != null ? e.JobGrade.GradeLevel : 0 })
            .FirstOrDefaultAsync(ct);
        HasTopLevelEmployee = currentLeader != null;
        HasOtherCompanyLeader = currentLeader != null;
        CurrentLeaderGradeLevel = currentLeader?.GradeLevel ?? 0;
        CurrentLeaderLabel = currentLeader?.Label;

        var supervisorRows = await (from e in db.Employees.AsNoTracking()
            join p in db.Positions.AsNoTracking() on e.PositionId equals p.Id
            join g in db.JobGrades.AsNoTracking() on p.JobGradeId equals g.Id
            where e.CompanyId == _companyId && e.IsActive && e.DeletedAt == null
            orderby g.GradeLevel descending, p.PositionTitle, e.FullName
            select new
            {
                e.Id,
                e.EmployeeNo,
                FullName = e.FullName ?? "Employee",
                PositionId = p.Id,
                p.PositionTitle,
                g.GradeName,
                g.GradeLevel
            }).ToListAsync(ct);

        HighestActiveGradeLevel = supervisorRows.Count > 0 ? supervisorRows.Max(x => x.GradeLevel) : 0;

        SupervisorGroups = supervisorRows
            .GroupBy(x => new { x.PositionId, x.PositionTitle, x.GradeName, x.GradeLevel })
            .Select(grp => new SupervisorPositionGroup(
                grp.Key.PositionId,
                grp.Key.PositionTitle,
                grp.Key.GradeName,
                grp.Key.GradeLevel,
                grp.Select(x => new SupervisorOption(x.Id, $"{x.EmployeeNo} · {x.FullName}", x.GradeLevel, x.PositionId)).ToList()
            ))
            .ToList();
        Superiors = supervisorRows.Select(x => new Choice(x.Id, $"{x.EmployeeNo} · {x.FullName}")).ToList();
    }

    private async Task IssueTokenAsync(CancellationToken cancellationToken)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            throw new InvalidOperationException("The signed-in user id is unavailable.");
        SubmissionToken = await submissionTokens.IssueAsync(userId, _companyId, SubmissionPurpose, cancellationToken);
        ModelState.Remove(nameof(SubmissionToken)); // Render the new token, not the posted one.
    }

    private async Task<bool> ConsumeSubmissionTokenAsync(CancellationToken cancellationToken)
    {
        return long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            && await submissionTokens.ConsumeAsync(
                SubmissionToken, userId, _companyId, SubmissionPurpose, cancellationToken);
    }
}
