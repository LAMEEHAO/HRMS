namespace HrmsLogin.Services;

public sealed record CompanyBrowseView(CompanyBrowseResult Results, string Role, bool Directory, string? Search, string? Status,
    bool CanViewCompany = false, bool CanEditCompany = false);
