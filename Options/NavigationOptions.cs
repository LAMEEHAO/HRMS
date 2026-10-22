namespace HrmsLogin.Options;

/// <summary>
/// Controls where the dashboard sidebar gets its structure from.
/// </summary>
public sealed class NavigationOptions
{
    public const string SectionName = "Navigation";

    /// <summary>Used when <see cref="SystemAccountRoleCodes"/> is not configured.</summary>
    public static readonly string[] DefaultSystemAccountRoleCodes = ["SYSTEM_DEVELOPER", "SUPER_ADMIN"];

    /// <summary>
    /// When true the sidebar is rendered from <c>dbo.role_module_permissions</c> so
    /// Access Right Setup drives the menu. There is no hardcoded per-group menu any
    /// more, so when false the sidebar is empty (only the Dashboard link). Keep this
    /// on in every environment.
    /// </summary>
    public bool DatabaseDriven { get; set; }

    /// <summary>
    /// Role codes that always see the complete module tree, whatever the permission
    /// table says. This is a visibility-only lockout guard: saved permission rows
    /// still determine Create/Edit/Delete and other actions. System accounts
    /// (<see cref="SystemAccountRoleCodes"/>) already see and do everything, so this
    /// only matters for other roles listed here. Company Directory is excluded from
    /// both automatic visibility paths and requires an explicit saved View grant.
    /// </summary>
    public string[] BypassRoleCodes { get; set; } = ["SYSTEM_DEVELOPER"];

    /// <summary>
    /// User groups whose members are platform "system accounts". A signed-in user
    /// with a currently valid dbo.user_roles membership in one of these sees every
    /// active module with every right the module supports, in every
    /// company workspace they can enter, regardless of role_module_permissions.
    /// The role claim in the sign-in cookie never makes a system account, and the
    /// no-membership claim fallback never resolves to one of these groups (nor earns
    /// <see cref="BypassRoleCodes"/>), so revoking the last membership takes effect at once.
    /// Left null (not configured) it falls back to <see cref="DefaultSystemAccountRoleCodes"/>.
    /// The configuration binder appends to non-null arrays, so the default lives in
    /// <see cref="EffectiveSystemAccountRoleCodes"/> rather than an initializer.
    /// </summary>
    public string[]? SystemAccountRoleCodes { get; set; }

    /// <summary>The configured system-account role codes, or the defaults.</summary>
    public IReadOnlyList<string> EffectiveSystemAccountRoleCodes =>
        SystemAccountRoleCodes?.Where(code => !string.IsNullOrWhiteSpace(code)).Select(code => code.Trim()).ToArray() is { Length: > 0 } codes
            ? codes
            : DefaultSystemAccountRoleCodes;

    /// <summary>
    /// How long a resolved menu is cached per role. Access Right Setup edits show up
    /// after at most this long. Zero disables caching.
    /// </summary>
    public int CacheSeconds { get; set; } = 60;
}
