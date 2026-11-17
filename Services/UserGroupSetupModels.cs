using HrmsLogin.Services.Localization;
namespace HrmsLogin.Services;

/// <summary>Constants shared across the User Group Setup feature.</summary>
public static class UserGroupSetupConstants
{
    public const int CodeMinLength = 3;
    public const int CodeMaxLength = 100;
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 500;
}

/// <summary>A user group (dbo.roles row) as shown in the list.</summary>
public sealed class UserGroupListItem
{
    public long Id { get; init; }
    public string GroupCode { get; init; } = string.Empty;
    public string GroupName { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsSystem { get; init; }
    public bool IsActive { get; init; }
    public int AssignedUserCount { get; init; }
    public int ModuleCount { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public string RowVersion { get; init; } = string.Empty;
}

/// <summary>Full detail for the editor panel, including read-only usage info.</summary>
public sealed class UserGroupDetail
{
    public long Id { get; init; }
    public string GroupCode { get; init; } = string.Empty;
    public string GroupName { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsSystem { get; init; }
    public bool IsActive { get; init; }
    public int AssignedUserCount { get; init; }
    public int ActiveAssignedUserCount { get; init; }
    public int ModuleCount { get; init; }
    public int PermissionRowCount { get; init; }

    /// <summary>
    /// Current memberships not listed on this page: accounts without an employee
    /// record or users of another company. Deleting the group removes their access.
    /// </summary>
    public int HiddenActiveMemberCount { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public string RowVersion { get; init; } = string.Empty;

    /// <summary>A few member names, for reassurance before deactivating or deleting.</summary>
    public IReadOnlyList<string> SampleMembers { get; init; } = [];

    public bool CanBeDeleted => !IsSystem && AssignedUserCount == 0;
}

/// <summary>Input for create / update. The service enforces which fields a role may change.</summary>
public sealed class UserGroupSaveInput
{
    public long? Id { get; set; }
    public string GroupCode { get; set; } = string.Empty;
    public string GroupName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public string? RowVersion { get; set; }
}

/// <summary>Result object returned instead of throwing for business-rule failures.</summary>
public sealed class UserGroupOperationResult
{
    public bool Succeeded { get; private init; }
    public long? GroupId { get; private init; }
    public string? Message { get; private init; }
    public bool IsConcurrencyConflict { get; private init; }
    public IReadOnlyDictionary<string, string> FieldErrors { get; private init; } =
        new Dictionary<string, string>();

    public static UserGroupOperationResult Ok(long groupId, string message) =>
        new() { Succeeded = true, GroupId = groupId, Message = message };

    public static UserGroupOperationResult Fail(string message) =>
        new() { Succeeded = false, Message = message };

    public static UserGroupOperationResult FieldFail(string field, string message) =>
        new()
        {
            Succeeded = false,
            Message = message,
            FieldErrors = new Dictionary<string, string> { [field] = message }
        };

    public static UserGroupOperationResult FieldFail(IReadOnlyDictionary<string, string> errors) =>
        new()
        {
            Succeeded = false,
            Message = Loc.T("Please correct the highlighted fields."),
            FieldErrors = errors
        };

    public static UserGroupOperationResult Conflict() =>
        new()
        {
            Succeeded = false,
            IsConcurrencyConflict = true,
            Message = Loc.T("Someone else changed this user group. Reload the page and try again.")
        };
}

// ---------------------------------------------------------------------------
// Member management. Group membership is stored in dbo.user_roles, which keys
// on user_id, so only employees that have a login account can be members.
// Employees without a login are still listed (so the picker is complete) but
// cannot be selected.
// ---------------------------------------------------------------------------

/// <summary>One employee in the "add members" picker.</summary>
public sealed class MemberCandidate
{
    public long EmployeeId { get; init; }
    public string EmployeeNo { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string JobGrade { get; init; } = string.Empty;
    public string Department { get; init; } = string.Empty;
    public string Company { get; init; } = string.Empty;

    /// <summary>Null when the employee has no login account.</summary>
    public long? UserId { get; init; }
    public string? Email { get; init; }

    /// <summary>True when this user is already in the group.</summary>
    public bool IsAlreadyMember { get; init; }

    /// <summary>Other groups this user already belongs to.</summary>
    public IReadOnlyList<string> CurrentGroups { get; init; } = [];

    public bool CanBeSelected => UserId is not null && !IsAlreadyMember;

    public string BlockedReason =>
        UserId is null ? Loc.T("No login account")
        : IsAlreadyMember ? Loc.T("Already a member")
        : string.Empty;
}

/// <summary>Candidates grouped under the position they hold.</summary>
public sealed class PositionCandidateGroup
{
    public long PositionId { get; init; }
    public string PositionTitle { get; init; } = string.Empty;
    public string PositionCode { get; init; } = string.Empty;
    public string Department { get; init; } = string.Empty;
    public string Company { get; init; } = string.Empty;
    public IReadOnlyList<MemberCandidate> Candidates { get; init; } = [];

    public int SelectableCount => Candidates.Count(c => c.CanBeSelected);
}

/// <summary>A current member of the group.</summary>
public sealed class GroupMember
{
    public long UserId { get; init; }
    public string Email { get; init; } = string.Empty;
    public long? EmployeeId { get; init; }
    public string? FullName { get; init; }
    public string? EmployeeNo { get; init; }
    public string? PositionTitle { get; init; }
    public string? Department { get; init; }
    public bool IsPrimary { get; init; }
    public DateOnly? ValidFrom { get; init; }
    public DateOnly? ValidUntil { get; init; }

    /// <summary>True when this group is the member's only group.</summary>
    public bool IsOnlyGroup { get; init; }
}

/// <summary>How to apply a member assignment.</summary>
public enum MemberAssignMode
{
    /// <summary>Keep the user's existing groups and add this one.</summary>
    Add,

    /// <summary>Remove the user's other groups so this becomes their only one.</summary>
    Replace
}

/// <summary>Outcome of adding members, including per-user skips.</summary>
public sealed class MemberAssignResult
{
    public bool Succeeded { get; private init; }
    public string? Message { get; private init; }
    public int AddedCount { get; private init; }
    public int SkippedCount { get; private init; }
    public IReadOnlyList<string> Skipped { get; private init; } = [];

    public static MemberAssignResult Ok(int added, int skipped, IReadOnlyList<string> skippedDetails, string message) =>
        new()
        {
            Succeeded = true,
            AddedCount = added,
            SkippedCount = skipped,
            Skipped = skippedDetails,
            Message = message
        };

    public static MemberAssignResult Fail(string message) =>
        new() { Succeeded = false, Message = message };
}
