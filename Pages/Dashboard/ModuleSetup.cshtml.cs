using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class ModuleSetupModel(
    IModuleSetupService moduleService,
    INavigationPermissionService navigation,
    IRoleDashboardResolver dashboardResolver) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;

    public IReadOnlyList<ModuleTreeNode> Tree { get; private set; } = [];
    public IReadOnlyList<ModuleTreeNode> CatalogRows { get; private set; } = [];
    public IReadOnlyDictionary<long, int> ChildCounts { get; private set; } = new Dictionary<long, int>();
    public ModuleDetail? Selected { get; private set; }
    public IReadOnlyList<ModuleParentOption> ParentOptions { get; private set; } = [];
    public IReadOnlyList<string> IconKeys => ModuleSetupConstants.IconKeys;

    public bool CanEditStructure { get; private set; }
    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanArchive { get; private set; }
    public ModuleSetupAccessLevel AccessLevel { get; private set; }

    /// <summary>add / edit / details / empty</summary>
    public string SelectedMode { get; private set; } = string.Empty;

    [BindProperty(SupportsGet = true)]
    public long? SelectedId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Mode { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; } = "active";

    [BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    [BindProperty]
    public ModuleFormInput Input { get; set; } = new();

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

        var save = new ModuleSaveInput
        {
            Id = Input.Id,
            ModuleName = Input.ModuleName ?? string.Empty,
            ModuleCode = Input.ModuleCode ?? string.Empty,
            ModuleType = Input.ModuleType ?? ModuleSetupConstants.TypePage,
            WorkspaceScope = Input.WorkspaceScope ?? ModuleSetupConstants.ScopeCompany,
            DataScope = Input.DataScope ?? ModuleSetupConstants.DataScopeCompany,
            ParentModuleId = Input.ParentModuleId,
            RouteSlug = Input.RouteSlug,
            IconKey = Input.IconKey,
            Description = Input.Description,
            IsActive = Input.IsActive,
            IsSensitive = Input.IsSensitive,
            SupportsCreate = Input.SupportsCreate,
            SupportsEdit = Input.SupportsEdit,
            SupportsDelete = Input.SupportsDelete,
            SupportsApprove = Input.SupportsApprove,
            SupportsExport = Input.SupportsExport,
            RowVersion = Input.RowVersion
        };

        var userId = GetUserId();
        var result = Input.Id.HasValue
            ? await moduleService.UpdateAsync(save, userId, CanEditStructure, cancellationToken)
            : await moduleService.CreateAsync(save, userId, CanCreate, cancellationToken);

        if (result.Succeeded)
        {
            SuccessMessage = result.Message;
            return RedirectToPage("/Dashboard/ModuleSetup",
                new { roleDashboard, selectedId = result.ModuleId, status = Status, q = Q });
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

    public async Task<IActionResult> OnPostMoveAsync(
        string roleDashboard, long id, string direction, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanEdit) return Forbid();

        var dir = string.Equals(direction, "up", StringComparison.OrdinalIgnoreCase)
            ? ModuleMoveDirection.Up
            : ModuleMoveDirection.Down;

        var result = await moduleService.MoveAsync(id, dir, GetUserId(), cancellationToken);
        SetFlash(result);
        return RedirectToPage("/Dashboard/ModuleSetup", new { roleDashboard, selectedId = id, status = Status, q = Q });
    }

    public async Task<IActionResult> OnPostAddActionAsync(string roleDashboard, long moduleId, string actionCode, string label, string? description, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanEdit) return Forbid();

        var result = await moduleService.SaveActionAsync(moduleId, actionCode, label, description, GetUserId(), cancellationToken);
        SetFlash(result);
        return RedirectToPage("/Dashboard/ModuleSetup", new { roleDashboard, status = Status, q = Q, selectedId = moduleId });
    }

    public async Task<IActionResult> OnPostDeleteActionAsync(string roleDashboard, long actionId, long selectedId, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanEdit) return Forbid();

        var result = await moduleService.DeleteActionAsync(actionId, GetUserId(), cancellationToken);
        SetFlash(result);
        return RedirectToPage("/Dashboard/ModuleSetup", new { roleDashboard, status = Status, q = Q, selectedId });
    }

    public async Task<IActionResult> OnPostMoveToParentAsync(
        string roleDashboard, long id, long? newParentId, CancellationToken cancellationToken, long? afterModuleId = null)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;

        if (!CanEditStructure) return Forbid();

        var result = await moduleService.MoveToParentAsync(id, newParentId, GetUserId(), CanEditStructure, cancellationToken, afterModuleId);
        SetFlash(result);
        return RedirectToPage("/Dashboard/ModuleSetup", new { roleDashboard, selectedId = id, status = Status, q = Q });
    }

    public async Task<IActionResult> OnPostToggleActiveAsync(
        string roleDashboard, long id, bool activate, string? rowVersion, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanEdit) return Forbid();

        var result = await moduleService.SetActiveAsync(id, activate, rowVersion, GetUserId(), cancellationToken);
        SetFlash(result);
        return RedirectToPage("/Dashboard/ModuleSetup", new { roleDashboard, selectedId = id, status = Status, q = Q });
    }

    public async Task<IActionResult> OnPostArchiveAsync(
        string roleDashboard, long id, string? rowVersion, bool moveChildren,
        long? destinationParentId, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanArchive) return Forbid();
        var result = await moduleService.ArchiveAsync(id, rowVersion, GetUserId(), CanArchive,
            moveChildren, destinationParentId, CanEditStructure, cancellationToken);
        SetFlash(result);
        return RedirectToPage("/Dashboard/ModuleSetup",
            new { roleDashboard, selectedId = id, status = result.Succeeded ? "archived" : Status, q = Q });
    }

    public async Task<IActionResult> OnPostRestoreAsync(
        string roleDashboard, long id, string? rowVersion, bool restoreDescendants,
        bool replaceParent, long? newParentId, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanArchive) return Forbid();
        var result = await moduleService.RestoreAsync(id, rowVersion, GetUserId(), CanArchive,
            restoreDescendants, replaceParent, newParentId, CanEditStructure, cancellationToken);
        SetFlash(result);
        return RedirectToPage("/Dashboard/ModuleSetup",
            new { roleDashboard, selectedId = id, status = result.Succeeded ? "disabled" : Status, q = Q });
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

        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(User, "module-setup", cancellationToken);
            if (access is null) return Forbid();

            CanCreate = access.CanCreate;
            CanEdit = access.CanEdit;
            CanArchive = access.CanEdit;
            CanEditStructure = CanEdit;
            AccessLevel = CanCreate || CanEdit || CanArchive
                ? ModuleSetupAccessLevel.Full
                : ModuleSetupAccessLevel.Manage;
            return null;
        }

        AccessLevel = ModuleSetupPermissions.Level(roleCode);
        if (AccessLevel is ModuleSetupAccessLevel.None) return Forbid();

        CanCreate = ModuleSetupPermissions.CanEditStructure(roleCode);
        CanEdit = ModuleSetupPermissions.CanManage(roleCode);
        CanArchive = ModuleSetupPermissions.CanManage(roleCode);
        CanEditStructure = ModuleSetupPermissions.CanEditStructure(roleCode);
        return null;
    }

    private async Task LoadAsync(CancellationToken cancellationToken, bool keepInput = false)
    {
        Status = (Status ?? "active").Trim().ToLowerInvariant();
        if (Status is not ("active" or "disabled" or "archived" or "all")) Status = "active";
        var catalog = await moduleService.GetTreeAsync(cancellationToken);
        CatalogRows = FlattenTree(catalog).ToArray();
        ChildCounts = CatalogRows.ToDictionary(node => node.Id, node => node.Children.Count);
        Tree = FilterTree(catalog);

        SelectedMode = (Mode ?? string.Empty).Trim().ToLowerInvariant();

        if (SelectedMode == "add")
        {
            if (!CanCreate)
            {
                SelectedMode = string.Empty;
                return;
            }
            ParentOptions = await moduleService.GetParentOptionsAsync(null, cancellationToken);
            if (!keepInput)
            {
                Input = new ModuleFormInput
                {
                    ModuleType = ModuleSetupConstants.TypePage,
                    IsActive = true,
                    ParentModuleId = SelectedId
                };
            }
            return;
        }

        if (SelectedId is { } id)
        {
            Selected = await moduleService.GetAsync(id, cancellationToken);
            if (Selected is null)
            {
                SelectedMode = string.Empty;
                return;
            }

            if (SelectedMode == "edit" && !Selected.IsArchived)
            {
                if (!CanEdit)
                {
                    SelectedMode = "details";
                    return;
                }
                ParentOptions = await moduleService.GetParentOptionsAsync(id, cancellationToken);
                if (!keepInput) Input = ModuleFormInput.From(Selected);
            }
            else
            {
                if (CanEdit)
                {
                    ParentOptions = await moduleService.GetParentOptionsAsync(id, cancellationToken);
                }
                SelectedMode = "details";
            }
            return;
        }

        SelectedMode = string.Empty;
    }

    private static IEnumerable<ModuleTreeNode> FlattenTree(IEnumerable<ModuleTreeNode> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in FlattenTree(node.Children)) yield return child;
        }
    }

    private IReadOnlyList<ModuleTreeNode> FilterTree(IReadOnlyList<ModuleTreeNode> nodes)
    {
        var result = new List<ModuleTreeNode>();
        foreach (var node in nodes)
        {
            var children = FilterTree(node.Children);
            var matches = Status switch
            {
                "archived" => node.IsArchived,
                "disabled" => !node.IsArchived && (!node.IsActive || node.EffectivelyHidden),
                "all" => true,
                _ => !node.IsArchived && node.IsActive && !node.EffectivelyHidden
            };
            node.IsFilterContext = !matches;
            node.Children.Clear();
            node.Children.AddRange(children);
            if (matches || children.Count > 0) result.Add(node);
        }
        return result;
    }

    private void SetFlash(ModuleOperationResult result)
    {
        if (result.Succeeded) SuccessMessage = result.Message;
        else ErrorMessage = result.Message;
    }

    private long? GetUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ? userId : null;

    public sealed class ModuleFormInput
    {
        public long? Id { get; set; }

        [Required(ErrorMessage = "Name is required.")]
        [StringLength(200, ErrorMessage = "Name must be 200 characters or fewer.")]
        public string? ModuleName { get; set; }

        [Required(ErrorMessage = "Code is required.")]
        [StringLength(100)]
        public string? ModuleCode { get; set; }

        public string? ModuleType { get; set; } = ModuleSetupConstants.TypePage;
        public string? WorkspaceScope { get; set; } = ModuleSetupConstants.ScopeCompany;
        public string? DataScope { get; set; } = ModuleSetupConstants.DataScopeCompany;
        public long? ParentModuleId { get; set; }
        public string? RouteSlug { get; set; }
        public string? IconKey { get; set; }

        [StringLength(500, ErrorMessage = "Description must be 500 characters or fewer.")]
        public string? Description { get; set; }

        public bool IsActive { get; set; } = true;
        public bool IsSensitive { get; set; }
        public bool SupportsCreate { get; set; }
        public bool SupportsEdit { get; set; }
        public bool SupportsDelete { get; set; }
        public bool SupportsApprove { get; set; }
        public bool SupportsExport { get; set; }
        public string? RowVersion { get; set; }

        public static ModuleFormInput From(ModuleDetail detail) => new()
        {
            Id = detail.Id,
            ModuleName = detail.ModuleName,
            ModuleCode = detail.ModuleCode,
            ModuleType = detail.ModuleType,
            WorkspaceScope = detail.WorkspaceScope,
            DataScope = detail.DataScope,
            ParentModuleId = detail.ParentModuleId,
            RouteSlug = detail.RouteSlug,
            IconKey = detail.IconKey,
            Description = detail.Description,
            IsActive = detail.IsActive,
            IsSensitive = detail.IsSensitive,
            SupportsCreate = detail.SupportsCreate,
            SupportsEdit = detail.SupportsEdit,
            SupportsDelete = detail.SupportsDelete,
            SupportsApprove = detail.SupportsApprove,
            SupportsExport = detail.SupportsExport,
            RowVersion = detail.RowVersion
        };
    }
}
