namespace HrmsLogin.Models;

public sealed record PublicCareerJobView(
    string CompanySlug,
    string CompanyName,
    string? CompanyLogoUrl,
    string JobSlug,
    string Title,
    string Department,
    string? BranchOrSite,
    string? EmploymentType,
    string? PublicSummary,
    string? Description,
    string? Requirements,
    string? Benefits,
    DateOnly OpeningDate,
    DateOnly? ClosingDate,
    int Openings,
    decimal? SalaryMinimum,
    decimal? SalaryMaximum,
    bool ShowSalary,
    string AccentColour,
    string? ContactEmail,
    string? PrivacyNoticeUrl,
    DateTimeOffset PostedDate
);

public sealed record PublicCareerFilterOption(string Code, string Name, int Count);

public sealed record PublicCareerCompanyBrand(string Name, string? LogoUrl);

public sealed record PublicCareerCompanyCard(
    string Slug,
    string Name,
    string? LogoUrl,
    string AccentColour,
    int OpenJobCount
);

public sealed record PublicCareerCompanyItem(
    string Slug,
    string Name,
    string? Headline,
    string? IntroText,
    string AccentColour,
    int OpenJobCount
);
