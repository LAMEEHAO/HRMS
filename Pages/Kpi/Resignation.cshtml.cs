using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HQHRMS.Pages.Kpi;

[Authorize(Roles = "hr_manager")]
public class ResignationModel : PageModel
{
    public record Factor(string Name, int Weight);
    public record Risk(string Name, string Initials, string Position, string Site, string Level, int Probability, string Tone, Factor[] Factors, string[] Actions);

    public List<Risk> Risks { get; } = [];

    public void OnGet() => ViewData["Title"] = "AI Resignation Risk";
}
