namespace HrmsLogin.Services;

/// <summary>
/// Single place that decides what a role may do on the User Group Setup page.
/// For this phase the decision is by role code from the auth cookie claims.
/// When Access Right Setup exists this can be swapped for a database-driven
/// permission check without touching the page or the service.
/// </summary>
public static class UserGroupSetupPermissions
{
    public const string SystemDeveloper = "SYSTEM_DEVELOPER";
    public const string SuperAdmin = "SUPER_ADMIN";

    /// <summary>Roles allowed to open the page at all.</summary>
    public static readonly string[] AllowedRoles = [SystemDeveloper, SuperAdmin];

    public static bool CanOpen(string? roleCode) =>
        Level(roleCode) is not UserGroupSetupAccessLevel.None;

    /// <summary>
    /// Full = System Developer (everything). Manage = Super Admin (edit name,
    /// description and active status of existing groups only). None = no access.
    /// </summary>
    public static UserGroupSetupAccessLevel Level(string? roleCode) => roleCode switch
    {
        SystemDeveloper => UserGroupSetupAccessLevel.Full,
        SuperAdmin => UserGroupSetupAccessLevel.Manage,
        _ => UserGroupSetupAccessLevel.None
    };

    public static bool CanManage(string? roleCode) =>
        Level(roleCode) is not UserGroupSetupAccessLevel.None;

    /// <summary>
    /// Create, delete, and edit structural fields (code and the cross-company flag).
    /// </summary>
    public static bool CanEditStructure(string? roleCode) =>
        Level(roleCode) is UserGroupSetupAccessLevel.Full;
}

public enum UserGroupSetupAccessLevel
{
    None = 0,
    Manage = 1,
    Full = 2
}
