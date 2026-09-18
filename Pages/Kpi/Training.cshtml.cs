using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Kpi;

[Authorize(Roles = "superadmin,hr_manager,building_manager")]
public class TrainingModel : PageModel
{
    private readonly HrmsDbContext _db;
    public TrainingModel(HrmsDbContext db) => _db = db;
    public List<TrainingRecommendation> Rows { get; set; } = [];

    public async Task OnGetAsync()
    {
        ViewData["Title"] = "AI Training Recs";
        Rows = await _db.TrainingRecommendations.OrderBy(r => r.RecommendationID).ToListAsync();
    }

    public async Task<IActionResult> OnPostAssignAsync(int id)
    {
        var row = await _db.TrainingRecommendations.FindAsync(id);
        if (row is not null)
        {
            row.Status = "Assigned";
            await _db.SaveChangesAsync();
            TempData["Toast"] = $"Assigned “{row.Course}”";
        }
        return RedirectToPage();
    }
}
