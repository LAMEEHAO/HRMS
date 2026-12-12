namespace HrmsLogin.Services;

public static class DashboardIconCatalog
{
    public static string ForModule(string moduleCode, string? configuredIcon)
    {
        var icon = string.IsNullOrWhiteSpace(configuredIcon) ? null : configuredIcon;
        // Replace shared legacy defaults while preserving other configured icons.
        return moduleCode.ToUpperInvariant() switch
        {
            "MY_SPACE" when icon is null or "people" => "personal-space",
            "MY_TEAM" when icon is null or "people" => "team-structure",
            "ACCOUNTING" when icon is null or "wallet" => "ledger",
            "PAYROLL" when icon is null or "wallet" => "calculator",
            _ => icon ?? "settings"
        };
    }
}
