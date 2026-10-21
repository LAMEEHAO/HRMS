using System.Security.Claims;

namespace HrmsLogin.Services;

/// <summary>Stage-specific rights for retained recruitment forms and service handlers.</summary>
public static class RecruitmentStageAccess
{
    public static bool HasCompanyScope(ModuleAccess? access) => access != null && (access.IsSystemAccount || access.DataScope is "COMPANY" or "ORGANIZATION");

    public static string ForSection(string section) => section switch
    {
        "requisitions" or "hiring-requests" => RecruitmentModuleSlugs.Requisitions,
        "job-vacancies" or "job-postings" or "invitations" => RecruitmentModuleSlugs.Vacancies,
        "candidates-applicants" or "employee-fill-up-forms" or "decisions" => RecruitmentModuleSlugs.Candidates,
        "my-interviews" => RecruitmentModuleSlugs.MyInterviews,
        "interviews" => RecruitmentModuleSlugs.Interviews,
        "job-offers" => RecruitmentModuleSlugs.Offers,
        "recruitment-records" or "onboarding-tasks" => RecruitmentModuleSlugs.Onboarding,
        "form-fields" => RecruitmentModuleSlugs.FormFields,
        "email-delivery" => RecruitmentModuleSlugs.RecruitmentEmailDelivery,
        _ => throw new EmployeeRuleException("Unknown recruitment section.")
    };

    public static async Task<ModuleAccess?> GetRecruitmentAccessAsync(this INavigationPermissionService navigation,
        ClaimsPrincipal user, string module, CancellationToken ct)
    {
        var access = await navigation.GetModuleAccessAsync(user, module, ct);
        if (access != null || !RecruitmentModuleSlugs.IsStageSlug(module)) return access;
        // Before the staged migration, honor active legacy grants. Once the legacy modules
        // are retired, these lookups return null; another stage's rights never substitute.
        var legacy = module is RecruitmentModuleSlugs.InterviewTemplatesSetup or RecruitmentModuleSlugs.InterviewApprovalSetup or RecruitmentModuleSlugs.RecruitmentEmailDelivery
            ? RecruitmentModuleSlugs.Tools : RecruitmentModuleSlugs.Canonical;
        return await navigation.GetModuleAccessAsync(user, legacy, ct);
    }
}
