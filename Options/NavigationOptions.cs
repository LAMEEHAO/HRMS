namespace HrmsLogin.Options;

/// <summary>
/// Controls where the dashboard sidebar gets its structure from.
/// </summary>
public sealed class NavigationOptions
{
    public const string SectionName = "Navigation";

    /// <summary>
    /// When false (the default) the sidebar is rendered from the hard-coded
    /// <c>RoleDashboardCatalog</c>, exactly as it always has been. When true it is
    /// rendered from <c>dbo.role_module_permissions</c> so Access Right Setup drives
    /// the menu. Defaulting to false means deploying this code changes nothing until
    /// someone deliberately switches it on.
    /// </summary>
    public bool DatabaseDriven { get; set; }

    /// <summary>
    /// Role codes that always see the complete module tree, whatever the permission
    /// table says. This is a lockout guard: the System Developer maintains Access
    /// Right Setup itself, so a mistake there must never cost them the menu they
    /// need in order to fix it.
    /// </summary>
    public string[] BypassRoleCodes { get; set; } = ["SYSTEM_DEVELOPER"];

    /// <summary>
    /// How long a resolved menu is cached per role. Access Right Setup edits show up
    /// after at most this long. Zero disables caching.
    /// </summary>
    public int CacheSeconds { get; set; } = 60;
}
