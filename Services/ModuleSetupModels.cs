using HrmsLogin.Services.Localization;
namespace HrmsLogin.Services;

/// <summary>Constants shared across the Module Setup feature.</summary>
public static class ModuleSetupConstants
{
    public const string TypeGroup = "GROUP";
    public const string TypePage = "PAGE";
    public const string ScopeSystem = "SYSTEM";
    public const string ScopeCompany = "COMPANY";
    public const string DataScopeOrganization = "ORGANIZATION";
    public const string DataScopeCompany = "COMPANY";
    public const string DataScopeTeam = "TEAM";
    public const string DataScopeSelf = "SELF";
    public static readonly string[] WorkspaceScopes = [ScopeSystem, ScopeCompany];
    public static readonly string[] DataScopes = [DataScopeOrganization, DataScopeCompany, DataScopeTeam, DataScopeSelf];
    public const int MaxDepth = 4;

    public static readonly string[] IconKeys =
        ["settings", "people", "briefcase", "assets", "target", "calendar", "wallet", "calculator", "learning",
         "personal-space", "team-structure", "ledger"];
}

/// <summary>A single node in the module tree, with computed display state.</summary>
public sealed class ModuleTreeNode
{
    public long Id { get; init; }
    public string ModuleCode { get; init; } = string.Empty;
    public string ModuleName { get; init; } = string.Empty;
    public long? ParentModuleId { get; init; }
    public string ModuleType { get; init; } = ModuleSetupConstants.TypePage;
    public string WorkspaceScope { get; init; } = ModuleSetupConstants.ScopeCompany;
    public string DataScope { get; init; } = ModuleSetupConstants.DataScopeCompany;
    public string? RouteSlug { get; init; }
    public string? IconKey { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }
    public bool IsSensitive { get; init; }
    public bool IsSystem { get; init; }
    public int Depth { get; init; }
    public DateTimeOffset? DeletedAt { get; init; }
    public bool IsArchived => DeletedAt.HasValue;
    public bool IsFilterContext { get; set; }

    /// <summary>True when this node or any ancestor is inactive (computed, not stored).</summary>
    public bool EffectivelyHidden { get; set; }

    public List<ModuleTreeNode> Children { get; } = [];
}

/// <summary>Full detail for the right-hand form, including read-only info.</summary>
public sealed class ModuleDetail
{
    public long Id { get; init; }
    public string ModuleCode { get; init; } = string.Empty;
    public string ModuleName { get; init; } = string.Empty;
    public long? ParentModuleId { get; init; }
    public string ModuleType { get; init; } = ModuleSetupConstants.TypePage;
    public string WorkspaceScope { get; init; } = ModuleSetupConstants.ScopeCompany;
    public string DataScope { get; init; } = ModuleSetupConstants.DataScopeCompany;
    public string? RouteSlug { get; init; }
    public string? IconKey { get; init; }
    public string? Description { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }
    public bool IsSensitive { get; init; }
    public bool IsSystem { get; init; }
    public bool SupportsCreate { get; init; }
    public bool SupportsEdit { get; init; }
    public bool SupportsDelete { get; init; }
    public bool SupportsApprove { get; init; }
    public bool SupportsExport { get; init; }
    public bool IsTopLevel { get; init; }
    public bool HasChildren { get; init; }
    public int DescendantCount { get; init; }
    public int UsedByRoleCount { get; init; }
    public int ReferencingPermissionCount { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public string RowVersion { get; init; } = string.Empty;
    public DateTimeOffset? DeletedAt { get; init; }
    public bool IsArchived => DeletedAt.HasValue;
    public string? ParentName { get; init; }
    public bool ParentUnavailable { get; init; }
    public string? ProtectionReason { get; init; }
    public IReadOnlyList<string> AffectedModules { get; init; } = [];
    public int RestorableDescendantCount { get; init; }
    public IReadOnlyList<ModuleActionItem> Actions { get; init; } = [];
}

/// <summary>One named action defined for a module.</summary>
public sealed class ModuleActionItem
{
    public long Id { get; init; }
    public string ActionCode { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string? Description { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }
}

/// <summary>Candidate parent for the parent dropdown.</summary>
public sealed record ModuleParentOption(long Id, string Label, int Depth);

/// <summary>Input for create / update. The service enforces which fields a role may change.</summary>
public sealed class ModuleSaveInput
{
    public long? Id { get; set; }
    public string ModuleName { get; set; } = string.Empty;
    public string ModuleCode { get; set; } = string.Empty;
    public string ModuleType { get; set; } = ModuleSetupConstants.TypePage;
    public string WorkspaceScope { get; set; } = ModuleSetupConstants.ScopeCompany;
    public string DataScope { get; set; } = ModuleSetupConstants.DataScopeCompany;
    public long? ParentModuleId { get; set; }
    public string? RouteSlug { get; set; }
    public string? IconKey { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsSensitive { get; set; }
    public bool SupportsCreate { get; set; }
    public bool SupportsEdit { get; set; }
    public bool SupportsDelete { get; set; }
    public bool SupportsApprove { get; set; }
    public bool SupportsExport { get; set; }
    public string? RowVersion { get; set; }
}

/// <summary>Result object returned by the service instead of throwing for business-rule failures.</summary>
public sealed class ModuleOperationResult
{
    public bool Succeeded { get; private init; }
    public long? ModuleId { get; private init; }
    public string? Message { get; private init; }
    public bool IsConcurrencyConflict { get; private init; }
    public IReadOnlyDictionary<string, string> FieldErrors { get; private init; } =
        new Dictionary<string, string>();

    public static ModuleOperationResult Ok(long moduleId, string message) =>
        new() { Succeeded = true, ModuleId = moduleId, Message = message };

    public static ModuleOperationResult Fail(string message) =>
        new() { Succeeded = false, Message = message };

    public static ModuleOperationResult FieldFail(string field, string message) =>
        new()
        {
            Succeeded = false,
            Message = message,
            FieldErrors = new Dictionary<string, string> { [field] = message }
        };

    public static ModuleOperationResult FieldFail(IReadOnlyDictionary<string, string> errors) =>
        new()
        {
            Succeeded = false,
            Message = Loc.T("Please correct the highlighted fields."),
            FieldErrors = errors
        };

    public static ModuleOperationResult Conflict() =>
        new()
        {
            Succeeded = false,
            IsConcurrencyConflict = true,
            Message = Loc.T("Someone else changed this module. Reload the page and try again.")
        };
}

public enum ModuleMoveDirection
{
    Up,
    Down
}
