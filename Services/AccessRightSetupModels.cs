namespace HrmsLogin.Services;

/// <summary>The seven permission columns on dbo.role_module_permissions.</summary>
public sealed class ModulePermissionFlags
{
    public bool CanView { get; set; }
    public bool CanCreate { get; set; }
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    public bool CanApprove { get; set; }
    public bool CanExport { get; set; }
    public bool CanViewSensitive { get; set; }

    public bool GrantsAnything =>
        CanView || CanCreate || CanEdit || CanDelete || CanApprove || CanExport || CanViewSensitive;

    /// <summary>
    /// A row may not grant an action without also granting view, and may not grant
    /// an action the module does not support. Applied before saving.
    /// </summary>
    public void Normalize(AccessRightRow row)
    {
        if (!row.SupportsCreate) CanCreate = false;
        if (!row.SupportsEdit) CanEdit = false;
        if (!row.SupportsDelete) CanDelete = false;
        if (!row.SupportsApprove) CanApprove = false;
        if (!row.SupportsExport) CanExport = false;
        if (!row.IsSensitive) CanViewSensitive = false;

        // Any granted action implies view.
        if (CanCreate || CanEdit || CanDelete || CanApprove || CanExport || CanViewSensitive)
        {
            CanView = true;
        }

        if (!CanView)
        {
            CanCreate = CanEdit = CanDelete = CanApprove = CanExport = CanViewSensitive = false;
        }
    }

    public ModulePermissionFlags Clone() => new()
    {
        CanView = CanView,
        CanCreate = CanCreate,
        CanEdit = CanEdit,
        CanDelete = CanDelete,
        CanApprove = CanApprove,
        CanExport = CanExport,
        CanViewSensitive = CanViewSensitive
    };

    public override string ToString()
    {
        if (!GrantsAnything) return "none";
        var parts = new List<string>();
        if (CanView) parts.Add("view");
        if (CanCreate) parts.Add("create");
        if (CanEdit) parts.Add("edit");
        if (CanDelete) parts.Add("delete");
        if (CanApprove) parts.Add("approve");
        if (CanExport) parts.Add("export");
        if (CanViewSensitive) parts.Add("sensitive");
        return string.Join("+", parts);
    }
}

/// <summary>One module row in the access-right matrix.</summary>
public sealed class AccessRightRow
{
    public long ModuleId { get; init; }
    public long? ParentModuleId { get; init; }
    public string ModuleCode { get; init; } = string.Empty;
    public string ModuleName { get; init; } = string.Empty;
    public string ModuleType { get; init; } = ModuleSetupConstants.TypePage;
    public string WorkspaceScope { get; init; } = ModuleSetupConstants.ScopeCompany;
    public string DataScope { get; init; } = ModuleSetupConstants.DataScopeCompany;
    public string? RouteSlug { get; init; }
    public int Depth { get; init; }
    public bool IsModuleActive { get; init; }
    public bool IsDisabledByParent { get; init; }

    public bool SupportsCreate { get; init; }
    public bool SupportsEdit { get; init; }
    public bool SupportsDelete { get; init; }
    public bool SupportsApprove { get; init; }
    public bool SupportsExport { get; init; }
    public bool IsSensitive { get; init; }
    public bool IsLockedSoleFullAccess { get; init; }
    public bool IsStructuralContainer { get; init; }

    public bool IsGroup => ModuleType == ModuleSetupConstants.TypeGroup;

    public ModulePermissionFlags Flags { get; set; } = new();
    public IReadOnlyList<AccessRightActionItem> Actions { get; set; } = [];
}

/// <summary>One named action available on a module.</summary>
public sealed class AccessRightActionItem
{
    public long ActionId { get; init; }
    public string ActionCode { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsAllowed { get; set; }
}

/// <summary>The whole matrix for one user group.</summary>
public sealed class AccessRightMatrix
{
    public long GroupId { get; init; }
    public string GroupCode { get; init; } = string.Empty;
    public string GroupName { get; init; } = string.Empty;
    public bool IsGroupActive { get; init; }
    public bool IsProtected { get; init; }
    public bool HasSoleFullAccessRight { get; init; }
    public int EligibleAdminCount { get; init; }
    public int MemberCount { get; init; }
    public IReadOnlyList<AccessRightRow> Rows { get; init; } = [];

    public int ManageableCount => Rows.Count(r => !r.IsStructuralContainer);
    public int ViewableCount => Rows.Count(r => !r.IsStructuralContainer && r.Flags.CanView);
    public int GrantedRowCount => Rows.Count(r => !r.IsStructuralContainer && r.Flags.GrantsAnything);
}

/// <summary>One posted row from the matrix form.</summary>
public sealed class AccessRightPostedRow
{
    public long ModuleId { get; set; }
    public bool CanView { get; set; }
    public bool CanCreate { get; set; }
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    public bool CanApprove { get; set; }
    public bool CanExport { get; set; }
    public bool CanViewSensitive { get; set; }
    public List<long> AllowedActionIds { get; set; } = [];
}

/// <summary>Result of saving the matrix.</summary>
public sealed class AccessRightSaveResult
{
    public bool Succeeded { get; private init; }
    public string? Message { get; private init; }
    public int AddedRows { get; private init; }
    public int UpdatedRows { get; private init; }
    public int RemovedRows { get; private init; }
    public IReadOnlyList<string> Changes { get; private init; } = [];

    public static AccessRightSaveResult Ok(
        int added, int updated, int removed, IReadOnlyList<string> changes, string message) =>
        new()
        {
            Succeeded = true,
            AddedRows = added,
            UpdatedRows = updated,
            RemovedRows = removed,
            Changes = changes,
            Message = message
        };

    public static AccessRightSaveResult Fail(string message) =>
        new() { Succeeded = false, Message = message };
}

// ---------------------------------------------------------------------------
// User Access Group Setup: the user-centric view of group membership.
// ---------------------------------------------------------------------------

/// <summary>A user in the "pick a person" list.</summary>
public sealed class UserAccessListItem
{
    public string CompanyRelationship { get; init; } = "Home company";
    public long UserId { get; init; }
    public string Email { get; init; } = string.Empty;
    public string? FullName { get; init; }
    public string? EmployeeNo { get; init; }
    public string? PositionTitle { get; init; }
    public string? Department { get; init; }
    public string? Company { get; init; }
    public bool IsActive { get; init; }
    public int GroupCount { get; init; }
    public string? PrimaryGroupName { get; init; }
    public string DisplayName => string.IsNullOrWhiteSpace(FullName) ? Email : FullName!;
}

/// <summary>One assignable group row for a single user.</summary>
public sealed class UserGroupAssignment
{
    public long GroupId { get; init; }
    public string GroupCode { get; init; } = string.Empty;
    public string GroupName { get; init; } = string.Empty;
    public bool IsGroupActive { get; init; }
    public int ModuleCount { get; init; }
    public bool IsAssigned { get; set; }
    public bool IsPrimary { get; set; }

    /// <summary>
    /// A system-account group (System Developer / Super Admin) viewed by someone who
    /// is not a system account: shown, but it cannot be assigned or removed.
    /// </summary>
    public bool IsLocked { get; init; }
}

/// <summary>Everything the user-centric screen needs for one person.</summary>
public sealed class UserAccessDetail
{
    public long UserId { get; init; }
    public string Email { get; init; } = string.Empty;
    public string? FullName { get; init; }
    public string? EmployeeNo { get; init; }
    public string? PositionTitle { get; init; }
    public string? Department { get; init; }
    public string? Company { get; init; }
    public bool IsActive { get; init; }
    public IReadOnlyList<UserGroupAssignment> Groups { get; init; } = [];

    /// <summary>
    /// The person belongs to a system-account group and the viewer is not a system
    /// account, so their assignments are read-only here.
    /// </summary>
    public bool IsProtectedAccount { get; init; }

    public string DisplayName => string.IsNullOrWhiteSpace(FullName) ? Email : FullName!;
    public int AssignedCount => Groups.Count(g => g.IsAssigned);
    public UserGroupAssignment? Primary => Groups.FirstOrDefault(g => g is { IsAssigned: true, IsPrimary: true });
}

/// <summary>Result of saving a user's group assignments.</summary>
public sealed class UserAccessSaveResult
{
    public bool Succeeded { get; private init; }
    public string? Message { get; private init; }
    public IReadOnlyList<string> Changes { get; private init; } = [];

    public static UserAccessSaveResult Ok(IReadOnlyList<string> changes, string message) =>
        new() { Succeeded = true, Changes = changes, Message = message };

    public static UserAccessSaveResult Fail(string message) =>
        new() { Succeeded = false, Message = message };
}
