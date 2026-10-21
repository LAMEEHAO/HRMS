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
    public string? Department { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Location { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? EmploymentType { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageIndex { get; set; } = 1;

    public int PageSize => 20;
    public int TotalCount { get; private set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling((double)TotalCount / PageSize));

    public IReadOnlyList<PublicCareerJobView> Jobs { get; private set; } = [];
    public IReadOnlyList<PublicCareerFilterOption> Companies { get; private set; } = [];
    public IReadOnlyList<PublicCareerFilterOption> Departments { get; private set; } = [];
    public IReadOnlyList<PublicCareerFilterOption> Locations { get; private set; } = [];
    public IReadOnlyList<PublicCareerFilterOption> EmploymentTypes { get; private set; } = [];
    public CompanyCareerSettings? CompanySettings { get; private set; }
    public bool IsCompanyNotFound { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Response.Headers["X-Frame-Options"] = "DENY";

        var (jobs, totalCount, companies, departments, locations, employmentTypes, companySettings) =
            await portalService.GetPublicJobsAsync(
                CompanySlug,
                Department,
                Location,
                EmploymentType,
                Search,
                PageIndex,
                PageSize,
                ct);

        if (!string.IsNullOrWhiteSpace(CompanySlug) && companySettings == null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            IsCompanyNotFound = true;
            return Page();
        }

        Jobs = jobs;
        TotalCount = totalCount;
        Companies = companies;
        Departments = departments;
        Locations = locations;
        EmploymentTypes = employmentTypes;
        CompanySettings = companySettings;

        return Page();
    }
}
