namespace HrmsLogin.Services;

public static class SystemSetupMenuHints
{
    public static string? Scope(string slug) => slug switch
    {
        "module-setup" or "user-group-setup" or "platform-access-rights" or "platform-memberships" or "system-parameter-global" or "email-templates" => "Global",
        "access-right-setup" or "user-access-group-setup" or "company-access-setup" or "recruitment-user-groups-setup" or "system-parameter-company" or "company-email-templates" or "recruitment-email-delivery" => "Company",
        _ => null
    };
}
