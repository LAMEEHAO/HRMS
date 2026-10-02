namespace HrmsLogin.Services;

/// <summary>
/// Defines which database module rows belong to the administrator-managed module
/// catalogue. Module Setup and Access Right Setup must use this same policy so a
/// internal implementation detail can never be presented as a separate menu page.
/// </summary>
public static class ModuleCatalogPolicy
{
    private static readonly HashSet<string> InternalSelfServiceCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        // My Profile is one product page. These rows remain internal authorization
        // boundaries for its tabs and are intentionally not configurable as eight
        // separate menu pages.
        "SELF_SERVICE",
        "MY_EMPLOYMENT_INFORMATION",
        "MY_PERSONAL_INFORMATION",
        "MY_CONTACT_INFORMATION",
        "MY_EMERGENCY_CONTACTS",
        "MY_BANK_INFORMATION",
        "MY_STATUTORY_INFORMATION",
        "MY_DEPENDANTS",
        "MY_DOCUMENTS"
    };

    public static bool IsVisibleInSetup(string? moduleCode) =>
        moduleCode is not null
        && !InternalSelfServiceCodes.Contains(moduleCode);
}
