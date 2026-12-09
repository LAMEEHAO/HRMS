using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// Defines which database module rows belong to the administrator-managed module
/// catalogue. Module Setup and Access Right Setup must use this same policy so a
/// internal implementation detail can never be presented as a separate menu page.
/// </summary>
public static class ModuleCatalogPolicy
{
    private static readonly HashSet<string> InternalModuleCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        // Employee creation is controlled by Employee List.
        "ADD_EMPLOYEE",
        "EMPLOYEE_NEW_HIRE",
        // Own company assignments are always available, like the company chooser.
        "MY_COMPANIES",
        // The unused self-service tax-relief page was removed. Keep historic grants.
        "MY_TAX_RELIEFS",
        // Consolidated into My Team > Employee List; retain rows and grants for history.
        "TEAM_EMPLOYMENT_INFORMATION",
        "TEAM_CONTACT_INFORMATION",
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
        && !InternalModuleCodes.Contains(moduleCode);
    public static bool IsVisibleInSetup(string? moduleCode,bool companyAuthorizationEnabled) =>
        IsVisibleInSetup(moduleCode) && (companyAuthorizationEnabled || (moduleCode!="EMAIL_TEMPLATES_COMPANY" && moduleCode!="COMPENSATION_REVIEWS"));

    /// <summary>
    /// Ids of the modules a group's "module count" may include: not deleted, visible
    /// in Access Right Setup, split by workspace scope. A permission row only counts
    /// when its company_id matches its module's scope (NULL for SYSTEM, the active
    /// company for COMPANY) - exactly the rows Access Right Setup shows and can clear.
    /// Anything else (hidden My Profile tabs, deleted modules, legacy rows saved
    /// with the wrong scope) is not editable there and must not be counted.
    /// </summary>
    public static async Task<ConfigurableModuleIds> LoadConfigurableModuleIdsAsync(
        HrmsDbContext db, CancellationToken cancellationToken = default)
    {
        var modules = await db.Modules.AsNoTracking()
            .Where(module => module.DeletedAt == null)
            .Select(module => new { module.Id, module.ModuleCode, module.WorkspaceScope })
            .ToListAsync(cancellationToken);
        var configurable = modules.Where(module => IsVisibleInSetup(module.ModuleCode,db.CompanyAuthorizationEnabled)).ToList();

        return new ConfigurableModuleIds(
            configurable.Where(module => module.WorkspaceScope == ModuleSetupConstants.ScopeSystem)
                .Select(module => module.Id).ToArray(),
            configurable.Where(module => module.WorkspaceScope == ModuleSetupConstants.ScopeCompany)
                .Select(module => module.Id).ToArray());
    }
}

public sealed record ConfigurableModuleIds(long[] SystemModuleIds, long[] CompanyModuleIds);
