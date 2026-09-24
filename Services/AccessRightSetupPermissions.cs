namespace HrmsLogin.Services;

/// <summary>
/// Single place that decides who may edit access rights. The navigation catalogue
/// grants both System Developer and Super Admin "Full" on Access Right Setup and
/// User Access Group Setup, so both may edit. Swap this for a database-driven
/// check once the matrix itself drives authorisation.
/// </summary>
public static class AccessRightSetupPermissions
{
    public const string SystemDeveloper = "SYSTEM_DEVELOPER";
    public const string SuperAdmin = "SUPER_ADMIN";

    public static readonly string[] AllowedRoles = [SystemDeveloper, SuperAdmin];

    public static bool CanOpen(string? roleCode) =>
        roleCode is SystemDeveloper or SuperAdmin;

    public static bool CanEdit(string? roleCode) =>
        roleCode is SystemDeveloper or SuperAdmin;

    /// <summary>
    /// Built-in groups that must always keep full access, so an administrator
    /// cannot lock the platform out of its own setup screens.
    /// </summary>
    public static bool IsProtectedGroup(string? groupCode) =>
        groupCode is SystemDeveloper;
}
