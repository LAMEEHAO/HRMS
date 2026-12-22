using System.Text.Encodings.Web;
using System.Text.Json;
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
public sealed class DetailModel(CareerPortalService portalService) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string CompanySlug { get; set; } = "";

    [BindProperty(SupportsGet = true)]
    public string JobSlug { get; set; } = "";

    public PublicCareerJobView? Job { get; private set; }
    public bool IsGone { get; private set; }
    public bool IsNotFound { get; private set; }
    public string JsonLd { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Response.Headers["X-Frame-Options"] = "DENY";

        var (job, wasEverPublished) = await portalService.GetPublicJobDetailAsync(CompanySlug, JobSlug, ct);

        if (job == null)
        {
            if (wasEverPublished)
            {
                Response.StatusCode = StatusCodes.Status410Gone;
                IsGone = true;
                return Page();
            }

            Response.StatusCode = StatusCodes.Status404NotFound;
            IsNotFound = true;
            return Page();
        }

        Job = job;
        JsonLd = BuildJsonLd(job);
        return Page();
    }

    private static string BuildJsonLd(PublicCareerJobView job)
    {
        var dict = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org/",
            ["@type"] = "JobPosting",
            ["title"] = job.Title,
            ["description"] = job.Description ?? job.PublicSummary ?? job.Title,
            ["datePosted"] = job.PostedDate.ToString("yyyy-MM-dd"),
            ["validThrough"] = job.ClosingDate?.ToString("yyyy-MM-dd"),
            ["employmentType"] = job.EmploymentType,
            ["hiringOrganization"] = new Dictionary<string, object?>
            {
                ["@type"] = "Organization",
                ["name"] = job.CompanyName,
                ["logo"] = job.CompanyLogoUrl
            },
            ["jobLocation"] = new Dictionary<string, object?>
            {
                ["@type"] = "Place",
                ["address"] = new Dictionary<string, object?>
                {
                    ["@type"] = "PostalAddress",
                    ["addressLocality"] = job.BranchOrSite ?? "Kuala Lumpur",
                    ["addressCountry"] = "MY"
                }
            }
        };

        if (job.ShowSalary && job.SalaryMinimum.HasValue)
        {
            var salaryDict = new Dictionary<string, object?>
            {
                ["@type"] = "MonetaryAmount",
                ["currency"] = "MYR",
                ["value"] = new Dictionary<string, object?>
                {
                    ["@type"] = "QuantitativeValue",
                    ["minValue"] = job.SalaryMinimum.Value,
                    ["maxValue"] = job.SalaryMaximum ?? job.SalaryMinimum.Value,
                    ["unitText"] = "MONTH"
                }
            };
            dict["baseSalary"] = salaryDict;
        }

        var json = JsonSerializer.Serialize(dict, new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.Default,
            WriteIndented = false
        });

        // Ensure JSON-LD cannot break out of script tag
        return json.Replace("</script>", "\\u003c/script\\u003e", StringComparison.OrdinalIgnoreCase);
    }
}
