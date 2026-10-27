namespace HrmsLogin.Options;

/// <summary>
/// Controls where the dashboard sidebar gets its structure from.
/// </summary>
public sealed class NavigationOptions
{
    public const string SectionName = "Navigation";

    /// <summary>
    /// Default system-account codes used only when <see cref="SystemAccountRoleCodes"/> is unconfigured
    /// (such as in legacy test fixtures). In application runtime, appsettings.json configures this to empty
    /// ("SystemAccountRoleCodes": []) to enforce real-account auditing.
    /// </summary>
    public static readonly string[] DefaultSystemAccountRoleCodes = ["SYSTEM_DEVELOPER", "SUPER_ADMIN"];

    /// <summary>
    /// When true the sidebar is rendered from <c>dbo.role_module_permissions</c> so
    /// Access Right Setup drives the menu. There is no hardcoded per-group menu any
    /// more, so when false the sidebar is empty (only the Dashboard link). Keep this
    /// on in every environment.
    /// </summary>
    public bool DatabaseDriven { get; set; } = true;

    /// <summary>
    /// Role codes that bypass module tree visibility. In appsettings.json this is configured to [].
    /// </summary>
    public string[] BypassRoleCodes { get; set; } = ["SYSTEM_DEVELOPER"];

    /// <summary>
    /// Configured system-account role codes. In appsettings.json this is set to [] so all accounts
    /// are real accounts tracked in audit logs.
    /// </summary>
    public string[]? SystemAccountRoleCodes { get; set; }

    /// <summary>The configured system-account role codes, or the defaults when unconfigured.</summary>
    public IReadOnlyList<string> EffectiveSystemAccountRoleCodes =>
        SystemAccountRoleCodes?.Where(code => !string.IsNullOrWhiteSpace(code)).Select(code => code.Trim()).ToArray() is { } codes
            ? codes
            : DefaultSystemAccountRoleCodes;

    /// <summary>
    /// How long a resolved menu is cached per role. Access Right Setup edits show up
    /// after at most this long. Zero disables caching.
    /// </summary>
    public int CacheSeconds { get; set; } = 60;
}
