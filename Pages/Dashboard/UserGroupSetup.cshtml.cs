using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class UserGroupSetupModel(
    IUserGroupSetupService groupService,
    INavigationPermissionService navigation,
    IRoleDashboardResolver dashboardResolver) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;

    public IReadOnlyList<UserGroupListItem> Groups { get; private set; } = [];
    public UserGroupDetail? Selected { get; private set; }

    public IReadOnlyList<GroupMember> Members { get; private set; } = [];
    public IReadOnlyList<PositionCandidateGroup> Candidates { get; private set; } = [];

    public bool CanEditStructure { get; private set; }
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanDelete { get; private set; }
    public UserGroupSetupAccessLevel AccessLevel { get; private set; }

    /// <summary>
    /// Both System Developer and Super Admin may assign members: the navigation
    /// catalogue grants both "Full" on User Access Group Setup.
    /// </summary>
    public bool CanManageMembers { get; private set; }

    /// <summary>True when the signed-in user is a system account (System Developer / Super Admin).</summary>
    public bool ActorIsSystemAccount { get; private set; }

    /// <summary>
    /// System-account groups are shown to everyone but only a system account may edit
    /// them or their members. The service enforces the same rule on every POST.
    /// </summary>
    public bool IsLocked(string? groupCode) => !ActorIsSystemAccount && navigation.IsSystemRoleCode(groupCode);

    /// <summary>add / edit / details / empty</summary>
    public string SelectedMode { get; private set; } = string.Empty;

    public int TotalGroups { get; private set; }
    public int ActiveGroups { get; private set; }
    public int InactiveGroups { get; private set; }

    [BindProperty(SupportsGet = true)]
    public long? SelectedId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Mode { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; } = "all";

    /// <summary>Search inside the "add members" picker.</summary>
    [BindProperty(SupportsGet = true)]
    public string? MemberSearch { get; set; }

    /// <summary>Restrict the picker to one position.</summary>
    [BindProperty(SupportsGet = true)]
    public long? FilterPositionId { get; set; }

    [BindProperty]
    public UserGroupFormInput Input { get; set; } = new();

    [TempData] public string? SuccessMessage { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    public IReadOnlyDictionary<string, string> FieldErrors { get; private set; } =
        new Dictionary<string, string>();

    // ------------------------------------------------------------------ GET

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;

        await LoadAsync(cancellationToken);
        return Page();
    }

    // ----------------------------------------------------------------- POST

    public async Task<IActionResult> OnPostSaveAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;

        if (Input.Id.HasValue ? !CanEdit : !CanCreate) return Forbid();

        var save = new UserGroupSaveInput
        {
            Id = Input.Id,
            GroupCode = Input.GroupCode ?? string.Empty,
            GroupName = Input.GroupName ?? string.Empty,
            Description = Input.Description,
            IsActive = Input.IsActive,
            RowVersion = Input.RowVersion
        };

        var userId = GetUserId();
        var result = Input.Id.HasValue
            ? await groupService.UpdateAsync(save, userId, CanEditStructure, cancellationToken)
            : await groupService.CreateAsync(save, userId, CanCreate, cancellationToken);

        if (result.Succeeded)
        {
            SuccessMessage = result.Message;
            return RedirectToPage("/Dashboard/UserGroupSetup",
                new { roleDashboard, selectedId = result.GroupId });
        }

        FieldErrors = result.FieldErrors;
        foreach (var (field, message) in result.FieldErrors)
        {
            ModelState.AddModelError($"Input.{field}", message);
        }
        if (result.FieldErrors.Count == 0 && !string.IsNullOrWhiteSpace(result.Message))
        {
            ModelState.AddModelError(string.Empty, result.Message);
        }

        // Keep the editor panel open on failure so the validation summary and the
        // per-field messages stay visible. LoadAsync derives the mode from these,
        // so they must be set before it runs.
        Mode = Input.Id.HasValue ? "edit" : "add";
        SelectedId = Input.Id;
        if (!string.IsNullOrWhiteSpace(result.Message))
        {
            ErrorMessage = result.Message;
        }

        await LoadAsync(cancellationToken, keepInput: true);
        return Page();
    }

    public async Task<IActionResult> OnPostToggleActiveAsync(
        string roleDashboard, long id, bool activate, string? rowVersion, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanEdit) return Forbid();

        var result = await groupService.SetActiveAsync(id, activate, rowVersion, GetUserId(), cancellationToken);
        SetFlash(result);
        return RedirectToPage("/Dashboard/UserGroupSetup", new { roleDashboard, selectedId = id });
    }

    public async Task<IActionResult> OnPostAddMembersAsync(
        string roleDashboard, long id, long[]? userIds, string? assignMode, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanManageMembers) return Forbid();

        var mode = string.Equals(assignMode, "replace", StringComparison.OrdinalIgnoreCase)
            ? MemberAssignMode.Replace
            : MemberAssignMode.Add;

        var result = await groupService.AddMembersAsync(
            id, userIds ?? [], mode, GetUserId(), CanManageMembers, cancellationToken);

        if (result.Succeeded)
        {
            SuccessMessage = result.Skipped.Count > 0
                ? result.Message + " " + Loc.T("Skipped: {0}", string.Join("; ", result.Skipped))
                : result.Message;
        }
        else
        {
            ErrorMessage = result.Message;
        }

        return RedirectToPage("/Dashboard/UserGroupSetup",
            new { roleDashboard, mode = "members", selectedId = id });
    }

    public async Task<IActionResult> OnPostRemoveMemberAsync(
        string roleDashboard, long id, long userId, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanManageMembers) return Forbid();

        var result = await groupService.RemoveMemberAsync(
            id, userId, GetUserId(), CanManageMembers, cancellationToken);
        SetFlash(result);

        return RedirectToPage("/Dashboard/UserGroupSetup",
            new { roleDashboard, mode = "members", selectedId = id });
    }

    public async Task<IActionResult> OnPostDeleteAsync(
        string roleDashboard, long id, string? rowVersion, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;

        if (!CanDelete) return Forbid();

        var result = await groupService.DeleteAsync(id, rowVersion, GetUserId(), CanDelete, cancellationToken);
        SetFlash(result);
        return result.Succeeded
            ? RedirectToPage("/Dashboard/UserGroupSetup", new { roleDashboard })
            : RedirectToPage("/Dashboard/UserGroupSetup", new { roleDashboard, selectedId = id });
    }

    // --------------------------------------------------------------- helpers

    private async Task<IActionResult?> ResolveAccessAsync(
        string roleDashboard, CancellationToken cancellationToken)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        ActorIsSystemAccount = await navigation.IsSystemAccountAsync(User, cancellationToken);

        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(User, "user-group-setup", cancellationToken);
            if (access is null) return Forbid();

            CanCreate = access.CanCreate;
            CanEdit = access.CanEdit;
            CanDelete = access.CanDelete;
            CanEditStructure = CanEdit;
            CanManageMembers = CanEdit && (await navigation.GetModuleAccessAsync(User, "user-access-group-setup", cancellationToken))?.CanEdit == true;
            AccessLevel = CanCreate || CanEdit || CanDelete
                ? UserGroupSetupAccessLevel.Full
                : UserGroupSetupAccessLevel.Manage;
            return null;
        }

        AccessLevel = UserGroupSetupPermissions.Level(roleCode);
        if (AccessLevel is UserGroupSetupAccessLevel.None) return Forbid();

        CanCreate = UserGroupSetupPermissions.CanEditStructure(roleCode);
        CanEdit = UserGroupSetupPermissions.CanManage(roleCode);
        CanDelete = UserGroupSetupPermissions.CanEditStructure(roleCode);
        CanEditStructure = UserGroupSetupPermissions.CanEditStructure(roleCode);
        CanManageMembers = UserGroupSetupPermissions.CanManage(roleCode);
        return null;
    }

    private async Task LoadAsync(CancellationToken cancellationToken, bool keepInput = false)
    {
        Groups = await groupService.GetListAsync(Search, Status, cancellationToken);

        var all = await groupService.GetListAsync(null, "all", cancellationToken);
        TotalGroups = all.Count;
        ActiveGroups = all.Count(g => g.IsActive);
        InactiveGroups = TotalGroups - ActiveGroups;

        if (!string.Equals(Status, "active", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Status, "inactive", StringComparison.OrdinalIgnoreCase))
        {
            Status = "all";
        }

        SelectedMode = (Mode ?? string.Empty).Trim().ToLowerInvariant();

        if (SelectedMode == "add")
        {
            if (!CanCreate)
            {
                SelectedMode = string.Empty;
                return;
            }
            if (!keepInput)
            {
                Input = new UserGroupFormInput { IsActive = true };
            }
            return;
        }

        if (SelectedId is { } id)
        {
            Selected = await groupService.GetAsync(id, cancellationToken);
            if (Selected is null)
            {
                SelectedMode = string.Empty;
                return;
            }

            if (SelectedMode is "members" or "edit" && IsLocked(Selected.GroupCode))
            {
                SelectedMode = "details";
                return;
            }

            if (SelectedMode == "members")
            {
                if (!CanManageMembers)
                {
                    SelectedMode = "details";
                    return;
                }
                Members = await groupService.GetMembersAsync(id, cancellationToken);
                Candidates = await groupService.GetCandidatesByPositionAsync(
                    id, MemberSearch, FilterPositionId, cancellationToken);
            }
            else if (SelectedMode == "edit")
            {
                if (!CanEdit)
                {
                    SelectedMode = "details";
                    return;
                }
                if (!keepInput) Input = UserGroupFormInput.From(Selected);
            }
            else
            {
                SelectedMode = "details";
            }
            return;
        }

        SelectedMode = string.Empty;
    }

    private void SetFlash(UserGroupOperationResult result)
    {
        if (result.Succeeded) SuccessMessage = result.Message;
        else ErrorMessage = result.Message;
    }

    private long? GetUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ? userId : null;

    public sealed class UserGroupFormInput
    {
        public long? Id { get; set; }

        [Required(ErrorMessage = "Name is required.")]
        [StringLength(200, ErrorMessage = "Name must be 200 characters or fewer.")]
        public string? GroupName { get; set; }

        [Required(ErrorMessage = "Code is required.")]
        [StringLength(100)]
        public string? GroupCode { get; set; }

        [StringLength(500, ErrorMessage = "Description must be 500 characters or fewer.")]
        public string? Description { get; set; }

        public bool IsActive { get; set; } = true;
        public string? RowVersion { get; set; }

        public static UserGroupFormInput From(UserGroupDetail detail) => new()
        {
            Id = detail.Id,
            GroupName = detail.GroupName,
            GroupCode = detail.GroupCode,
            Description = detail.Description,
            IsActive = detail.IsActive,
            RowVersion = detail.RowVersion
        };
    }
}
