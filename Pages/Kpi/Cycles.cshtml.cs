using System.ComponentModel.DataAnnotations;
using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Kpi;

[Authorize(Roles = "superadmin,hr_manager")]
public class CyclesModel : PageModel
{
    private readonly HrmsDbContext _db;
    public CyclesModel(HrmsDbContext db) => _db = db;

    [BindProperty] public CycleInput Input { get; set; } = new();
    public List<CycleSummary> Cycles { get; private set; } = [];

    public class CycleInput
    {
        [Required, MaxLength(100)] public string Name { get; set; } = string.Empty;
        [DataType(DataType.Date)] public DateTime StartDate { get; set; } = DateTime.UtcNow.Date;
        [DataType(DataType.Date)] public DateTime EndDate { get; set; } = DateTime.UtcNow.Date.AddYears(1);
    }

    public record CycleSummary(int Id, string Name, DateTime StartDate, DateTime EndDate, int Completed, int InProgress, int NotStarted, int ReminderCount);

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (string.IsNullOrWhiteSpace(Input.Name) || Input.EndDate.Date < Input.StartDate.Date)
        {
            TempData["Toast"] = "Enter a cycle name and an end date on or after the start date.";
            return RedirectToPage();
        }
        var name = Input.Name.Trim();
        if (await _db.AppraisalCycles.AnyAsync(c => c.Name == name))
        {
            TempData["Toast"] = "An appraisal cycle with that name already exists.";
            return RedirectToPage();
        }
        _db.AppraisalCycles.Add(new AppraisalCycle { Name = name, StartDate = Input.StartDate.Date, EndDate = Input.EndDate.Date, Status = "In Progress" });
        await _db.SaveChangesAsync();
        TempData["Toast"] = $"Appraisal cycle “{name}” created.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSendRemindersAsync(int id)
    {
        var pending = await _db.AppraisalReviewers
            .Where(r => r.Status == "Assigned" && r.Appraisal!.CycleID == id && r.Appraisal.Status != "Approved")
            .Select(r => r.AppraisalReviewerID)
            .ToListAsync();
        if (pending.Count == 0)
        {
            TempData["Toast"] = "There are no outstanding reviewer submissions in this cycle.";
            return RedirectToPage();
        }
        var now = DateTime.UtcNow;
        _db.AppraisalReminders.AddRange(pending.Select(reviewerId => new AppraisalReminder { AppraisalReviewerID = reviewerId, SentOn = now }));
        await _db.SaveChangesAsync();
        TempData["Toast"] = $"Queued {pending.Count} reviewer reminder notification(s).";
        return RedirectToPage();
    }

    private async Task LoadAsync()
    {
        ViewData["Title"] = "Appraisal Cycles";
        var cycles = await _db.AppraisalCycles.OrderByDescending(c => c.EndDate).ToListAsync();
        var appraisals = await _db.Appraisals.Where(a => a.Status != "Archived").ToListAsync();
        var reviewerIdsByCycle = await _db.AppraisalReviewers
            .Join(_db.Appraisals, r => r.AppraisalId, a => a.AppraisalID, (r, a) => new { a.CycleID, r.AppraisalReviewerID })
            .ToListAsync();
        var reminderCounts = await _db.AppraisalReminders
            .GroupBy(r => r.AppraisalReviewerID)
            .Select(g => new { ReviewerId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ReviewerId, x => x.Count);
        Cycles = cycles.Select(c =>
        {
            var inCycle = appraisals.Where(a => a.CycleID == c.CycleID).ToList();
            var reviewerIds = reviewerIdsByCycle.Where(r => r.CycleID == c.CycleID).Select(r => r.AppraisalReviewerID);
            return new CycleSummary(c.CycleID, c.Name, c.StartDate, c.EndDate,
                inCycle.Count(a => a.Status == "Approved"),
                inCycle.Count(a => a.Status == "In review"),
                inCycle.Count(a => a.Status is null or "Draft"),
                reviewerIds.Sum(id => reminderCounts.GetValueOrDefault(id)));
        }).ToList();
    }
}
