namespace HrmsLogin.Services;

/// <summary>
/// Single place that decides what a role may do on the Module Setup page.
/// For this phase the decision is by role code from the auth cookie claims.
/// When Access Right Setup exists this can be swapped for a database-driven
/// permission check without touching the page or the service.
/// </summary>
public static class ModuleSetupPermissions
{
    public const string SystemDeveloper = "SYSTEM_DEVELOPER";
    public const string SuperAdmin = "SUPER_ADMIN";

    /// <summary>Roles allowed to open the page at all.</summary>
    public static readonly string[] AllowedRoles = [SystemDeveloper, SuperAdmin];

    public static bool CanOpen(string? roleCode) =>
        Level(roleCode) is not ModuleSetupAccessLevel.None;

    /// <summary>
    /// Full = System Developer (everything). Manage = Super Admin (edit name,
    /// description, icon, sort order, active only). None = no access.
    /// </summary>
    public static ModuleSetupAccessLevel Level(string? roleCode) => roleCode switch
    {
        SystemDeveloper => ModuleSetupAccessLevel.Full,
        SuperAdmin => ModuleSetupAccessLevel.Manage,
        _ => ModuleSetupAccessLevel.None
    };

    public static bool CanManage(string? roleCode) =>
        Level(roleCode) is not ModuleSetupAccessLevel.None;

    /// <summary>Create, move between parents, and edit structural fields
    /// (code, slug, type, parent, sensitive flag, supported actions). Deletion is
    /// intentionally granted to every role that can open Module Setup.</summary>
    public static bool CanEditStructure(string? roleCode) =>
        Level(roleCode) is ModuleSetupAccessLevel.Full;
}

public enum ModuleSetupAccessLevel
{
    None = 0,
    Manage = 1,
    Full = 2
}
