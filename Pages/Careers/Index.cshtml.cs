using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.RateLimiting;

namespace HrmsLogin.Pages.Careers;

[AllowAnonymous, EnableRateLimiting("careers-browse")]
[OutputCache(PolicyName = "careers-cache")]
public sealed class IndexModel(CareerPortalService portalService) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? CompanySlug { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Company { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Department { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Location { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? EmploymentType { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true, Name = "page")]
    public int PageIndex { get; set; } = 1;

    public int PageSize => 20;
    public int TotalCount { get; private set; }
    public int TotalOpenRoles { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling((double)TotalCount / PageSize));

    public IReadOnlyList<PublicCareerJobView> Jobs { get; private set; } = [];
    public IReadOnlyList<PublicCareerFilterOption> Companies { get; private set; } = [];
    public IReadOnlyList<PublicCareerCompanyCard> CompanyCards { get; private set; } = [];
    public IReadOnlyList<PublicCareerFilterOption> Departments { get; private set; } = [];
    public IReadOnlyList<PublicCareerFilterOption> Locations { get; private set; } = [];
    public IReadOnlyList<PublicCareerFilterOption> EmploymentTypes { get; private set; } = [];
    public CompanyCareerSettings? CompanySettings { get; private set; }
    public string? CompanyDisplayName { get; private set; }
    public string? CompanyLogoUrl { get; private set; }
    public bool IsCompanyNotFound { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Response.Headers["X-Frame-Options"] = "DENY";

        var (jobs, totalCount, totalOpenRoles, companies, companyCards, departments, locations, employmentTypes, companySettings) =
            await portalService.GetPublicJobsAsync(
                CompanySlug,
                Department,
                Location,
                EmploymentType,
                Search,
                PageIndex,
                PageSize,
                ct,
                companyFilter: string.IsNullOrWhiteSpace(CompanySlug) ? Company : null);

        if (!string.IsNullOrWhiteSpace(CompanySlug) && companySettings == null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            IsCompanyNotFound = true;
            return Page();
        }

        if (companySettings != null)
        {
            var brand = await portalService.GetActiveCompanyBrandAsync(companySettings.CompanyId, companySettings.PublicSlug, ct);
            if (brand == null || string.IsNullOrWhiteSpace(brand.Name))
            {
                Response.StatusCode = StatusCodes.Status404NotFound;
                IsCompanyNotFound = true;
                return Page();
            }
            CompanyDisplayName = brand.Name;
            CompanyLogoUrl = brand.LogoUrl;
        }

        Jobs = jobs;
        TotalCount = totalCount;
        TotalOpenRoles = totalOpenRoles;
        Companies = companies;
        CompanyCards = companyCards;
        Departments = departments;
        Locations = locations;
        EmploymentTypes = employmentTypes;
        CompanySettings = companySettings;

        return Page();
    }
}
