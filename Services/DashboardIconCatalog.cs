namespace HrmsLogin.Services;

public static class DashboardIconCatalog
{
    public static string ForModule(string moduleCode, string? configuredIcon)
    {
        // Existing installations share the legacy wallet default between both finance groups.
        // Give Payroll its own calculation symbol without changing module records or custom icons.
        if (moduleCode.Equals("PAYROLL", StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(configuredIcon) || configuredIcon == "wallet")) return "calculator";
        return string.IsNullOrWhiteSpace(configuredIcon) ? "settings" : configuredIcon;
    }
}
