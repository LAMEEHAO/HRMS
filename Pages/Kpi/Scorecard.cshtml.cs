using HQHRMS.Data;
using HQHRMS.Models;
using HQHRMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Kpi;

public record EmployeeChoice(int Id, string Name, string Position);

[Authorize(Roles = "superadmin,hr_manager,building_manager,staff")]
public class ScorecardModel : PageModel
{
    private readonly HrmsDbContext _db;
    public ScorecardModel(HrmsDbContext db) => _db = db;

    [BindProperty(SupportsGet = true, Name = "id")] public int? ScorecardId { get; set; }
    [BindProperty] public ScorecardAssignmentInput Assignment { get; set; } = new();
    [BindProperty] public KpiInput NewKpi { get; set; } = new();
    [BindProperty] public List<MetricInput> MetricInputs { get; set; } = [];

    public List<EmployeeChoice> Employees { get; private set; } = [];
    public List<ScorecardListItem> Scorecards { get; private set; } = [];
    public StaffScorecard? Current { get; private set; }
    public List<KpiMetric> Metrics { get; private set; } = [];
    public decimal OverallScore { get; private set; }
    public bool CanEdit { get; private set; }
    public string Grade => OverallScore >= 90 ? "Exceeds expectations" : OverallScore >= 75 ? "Meets expectations" : "Needs development";
    public bool IsApproved => Current?.Status == "Approved";

    public class ScorecardAssignmentInput { public int EmployeeId { get; set; } }
    public class KpiInput { public string Name { get; set; } = string.Empty; public decimal Weight { get; set; } = 10; }
    public class MetricInput { public int MetricId { get; set; } public decimal? Score { get; set; } public string? Comments { get; set; } }
    public record ScorecardListItem(int Id, string Employee, string Position, string Status, decimal Score);

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostAssignAsync()
    {
        var currentEmployee = await KpiAuth.CurrentEmployeeAsync(_db, User);
        if (!KpiAuth.CanEditPerformance(User)) return Forbid();
        var employee = await _db.Employees.FindAsync(Assignment.EmployeeId);
        if (employee is null || !KpiAuth.CanAccessEmployee(User, currentEmployee, employee.EmployeeID, employee.SiteId)) return Forbid();

        var cycle = await CurrentCycleAsync();
        var scorecard = new StaffScorecard { CycleID = cycle.CycleID, EmployeeID = employee.EmployeeID, Status = "Draft" };
        _db.StaffScorecards.Add(scorecard);
        await _db.SaveChangesAsync();
        _db.KpiMetrics.AddRange(TemplateFor(employee.Position).Select(k => new KpiMetric
        {
            StaffScorecardID = scorecard.ScorecardID, MetricName = k.Name, WeightPercentage = k.Weight, Score = k.Score, Comments = k.Comment
        }));
        await _db.SaveChangesAsync();
        TempData["Toast"] = $"KPI scorecard assigned to {employee.FullName}";
        return RedirectToPage("/Kpi/Scorecard", new { id = scorecard.ScorecardID });
    }

    public async Task<IActionResult> OnPostSaveScoresAsync()
    {
        var scorecard = await FindScorecardAsync();
        if (scorecard is null) return NotFound();
        if (!KpiAuth.CanEditPerformance(User)) return Forbid();
        if (scorecard.Status == "Approved")
        {
            TempData["Toast"] = "This scorecard is already approved and locked.";
            return RedirectToPage("/Kpi/Scorecard", new { id = scorecard.ScorecardID });
        }

        var metrics = await _db.KpiMetrics.Where(m => m.StaffScorecardID == scorecard.ScorecardID).ToListAsync();
        foreach (var input in MetricInputs)
        {
            var metric = metrics.FirstOrDefault(m => m.MetricID == input.MetricId);
            if (metric is null) continue;
            metric.Score = input.Score is null ? null : Math.Clamp(input.Score.Value, 0, 100);
            metric.Comments = input.Comments?.Trim();
        }
        scorecard.ManagerScore = Calculate(metrics);
        scorecard.FinalScore = scorecard.ManagerScore;
        scorecard.Status = "Pending approval";
        await _db.SaveChangesAsync();
        TempData["Toast"] = "Scores and comments saved; the overall score was recalculated.";
        return RedirectToPage("/Kpi/Scorecard", new { id = scorecard.ScorecardID });
    }

    public async Task<IActionResult> OnPostAddKpiAsync()
    {
        var scorecard = await FindScorecardAsync();
        if (scorecard is null) return NotFound();
        if (!KpiAuth.CanEditPerformance(User)) return Forbid();
        if (scorecard.Status == "Approved")
        {
            TempData["Toast"] = "This scorecard is already approved and locked.";
            return RedirectToPage("/Kpi/Scorecard", new { id = scorecard.ScorecardID });
        }
        if (string.IsNullOrWhiteSpace(NewKpi.Name) || NewKpi.Weight is <= 0 or > 100)
        {
            TempData["Toast"] = "Enter a KPI name and a weight between 1 and 100.";
            return RedirectToPage("/Kpi/Scorecard", new { id = scorecard.ScorecardID });
        }
        _db.KpiMetrics.Add(new KpiMetric { StaffScorecardID = scorecard.ScorecardID, MetricName = NewKpi.Name.Trim(), WeightPercentage = NewKpi.Weight, Score = null });
        await _db.SaveChangesAsync();
        TempData["Toast"] = "KPI added to the scorecard.";
        return RedirectToPage("/Kpi/Scorecard", new { id = scorecard.ScorecardID });
    }

    public async Task<IActionResult> OnPostApproveAsync()
    {
        var scorecard = await FindScorecardAsync();
        if (scorecard is null) return NotFound();
        if (!KpiAuth.CanEditPerformance(User)) return Forbid();
        if (scorecard.Status == "Approved")
        {
            TempData["Toast"] = "This scorecard is already approved and locked.";
            return RedirectToPage("/Kpi/Scorecard", new { id = scorecard.ScorecardID });
        }
        var metrics = await _db.KpiMetrics.Where(m => m.StaffScorecardID == scorecard.ScorecardID).ToListAsync();
        var totalWeight = metrics.Sum(m => m.WeightPercentage);
        if (totalWeight != 100m)
        {
            TempData["Toast"] = $"Cannot approve: KPI weights currently total {totalWeight:0.##}%; they must total 100%.";
            return RedirectToPage("/Kpi/Scorecard", new { id = scorecard.ScorecardID });
        }
        scorecard.ManagerScore = Calculate(metrics);
        scorecard.FinalScore = scorecard.ManagerScore;
        scorecard.Status = "Approved";
        await _db.SaveChangesAsync();
        TempData["Toast"] = "Scorecard approved.";
        return RedirectToPage("/Kpi/Scorecard", new { id = scorecard.ScorecardID });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!KpiAuth.CanEditPerformance(User)) return Forbid();

        var scorecard = await FindScorecardByIdAsync(id);
        if (scorecard is null) return NotFound();

        var metrics = await _db.KpiMetrics.Where(m => m.StaffScorecardID == id).ToListAsync();
        _db.KpiMetrics.RemoveRange(metrics);
        _db.StaffScorecards.Remove(scorecard);
        await _db.SaveChangesAsync();
        TempData["Toast"] = $"Deleted the scorecard for {scorecard.Employee?.FullName ?? "the selected employee"}.";
        return RedirectToPage("/Kpi/Scorecard");
    }

    public async Task<IActionResult> OnPostClearAllAsync()
    {
        if (!KpiAuth.CanEditPerformance(User)) return Forbid();

        var currentEmployee = await KpiAuth.CurrentEmployeeAsync(_db, User);
        var scorecards = await ScopedScorecards(currentEmployee).ToListAsync();
        if (scorecards.Count == 0)
        {
            TempData["Toast"] = "There are no scorecards to clear in your scope.";
            return RedirectToPage("/Kpi/Scorecard");
        }

        var ids = scorecards.Select(s => s.ScorecardID).ToList();
        var metrics = await _db.KpiMetrics.Where(m => m.StaffScorecardID.HasValue && ids.Contains(m.StaffScorecardID.Value)).ToListAsync();
        _db.KpiMetrics.RemoveRange(metrics);
        _db.StaffScorecards.RemoveRange(scorecards);
        await _db.SaveChangesAsync();
        TempData["Toast"] = $"Cleared {scorecards.Count} assigned scorecard(s) from your permitted scope.";
        return RedirectToPage("/Kpi/Scorecard");
    }

    public IActionResult OnPostResetList()
    {
        TempData["Toast"] = "The scorecard list was refreshed and the current selection was reset.";
        return RedirectToPage("/Kpi/Scorecard");
    }

    private async Task LoadAsync()
    {
        ViewData["Title"] = "Staff Scorecard";
        var currentEmployee = await KpiAuth.CurrentEmployeeAsync(_db, User);
        CanEdit = KpiAuth.CanEditPerformance(User);
        var employees = _db.Employees.Where(e => e.Status == "Active");
        if (KpiAuth.IsBuildingManager(User)) employees = employees.Where(e => currentEmployee != null && e.SiteId == currentEmployee.SiteId);
        else if (KpiAuth.IsStaff(User)) employees = employees.Where(e => currentEmployee != null && e.EmployeeID == currentEmployee.EmployeeID);
        Employees = await employees.OrderBy(e => e.FullName).Select(e => new EmployeeChoice(e.EmployeeID, e.FullName, e.Position ?? "Employee")).ToListAsync();

        var scorecards = ScopedScorecards(currentEmployee);
        var listed = await scorecards.OrderByDescending(s => s.ScorecardID).ToListAsync();
        Scorecards = listed.Where(s => s.Employee is not null).Select(s => new ScorecardListItem(s.ScorecardID, s.Employee!.FullName, s.Employee.Position ?? "Employee", s.Status, s.FinalScore ?? s.ManagerScore ?? 0)).ToList();
        if (ScorecardId is null) ScorecardId = Scorecards.FirstOrDefault()?.Id;
        if (ScorecardId is null) return;
        Current = await FindScorecardAsync();
        if (Current is null) return;
        Metrics = await _db.KpiMetrics.Where(m => m.StaffScorecardID == Current.ScorecardID).OrderBy(m => m.MetricID).ToListAsync();
        MetricInputs = Metrics.Select(m => new MetricInput { MetricId = m.MetricID, Score = m.Score, Comments = m.Comments }).ToList();
        OverallScore = Calculate(Metrics);
    }

    private async Task<StaffScorecard?> FindScorecardAsync()
    {
        if (ScorecardId is null) return null;
        var scorecard = await _db.StaffScorecards.Include(s => s.Employee).FirstOrDefaultAsync(s => s.ScorecardID == ScorecardId);
        var currentEmployee = await KpiAuth.CurrentEmployeeAsync(_db, User);
        return scorecard is not null && KpiAuth.CanAccessEmployee(User, currentEmployee, scorecard.EmployeeID, scorecard.Employee?.SiteId) ? scorecard : null;
    }

    private async Task<StaffScorecard?> FindScorecardByIdAsync(int id)
    {
        var scorecard = await _db.StaffScorecards.Include(s => s.Employee).FirstOrDefaultAsync(s => s.ScorecardID == id);
        var currentEmployee = await KpiAuth.CurrentEmployeeAsync(_db, User);
        return scorecard is not null && KpiAuth.CanAccessEmployee(User, currentEmployee, scorecard.EmployeeID, scorecard.Employee?.SiteId) ? scorecard : null;
    }

    private IQueryable<StaffScorecard> ScopedScorecards(Employee? currentEmployee = null)
    {
        var scorecards = _db.StaffScorecards.Include(s => s.Employee).AsQueryable();
        if (KpiAuth.IsBuildingManager(User))
            scorecards = scorecards.Where(s => currentEmployee != null && s.Employee!.SiteId == currentEmployee.SiteId);
        else if (KpiAuth.IsStaff(User))
            scorecards = scorecards.Where(s => currentEmployee != null && s.EmployeeID == currentEmployee.EmployeeID);
        return scorecards;
    }

    private async Task<AppraisalCycle> CurrentCycleAsync()
    {
        var today = DateTime.UtcNow.Date;
        var cycle = await _db.AppraisalCycles.OrderByDescending(c => c.StartDate <= today && c.EndDate >= today).ThenByDescending(c => c.EndDate).FirstOrDefaultAsync();
        if (cycle is not null) return cycle;
        cycle = new AppraisalCycle { Name = "Current performance cycle", StartDate = today, EndDate = today.AddYears(1), Status = "In Progress" };
        _db.AppraisalCycles.Add(cycle);
        await _db.SaveChangesAsync();
        return cycle;
    }

    private static decimal Calculate(IEnumerable<KpiMetric> metrics)
    {
        var rows = metrics.Where(m => m.WeightPercentage > 0).ToList();
        var weight = rows.Sum(m => m.WeightPercentage);
        return weight == 0 ? 0 : Math.Round(rows.Sum(m => (m.Score ?? 0) * m.WeightPercentage) / weight, 1);
    }

    private static IReadOnlyList<(string Name, decimal Weight, decimal Score, string Comment)> TemplateFor(string? position) => position?.Contains("Security", StringComparison.OrdinalIgnoreCase) == true ? [("Patrol completion", 40, 0, ""), ("Attendance", 20, 0, ""), ("Incident reporting", 20, 0, ""), ("Visitor compliance", 20, 0, "")] : position?.Contains("Technician", StringComparison.OrdinalIgnoreCase) == true ? [("Preventive maintenance", 35, 0, ""), ("Repair response time", 30, 0, ""), ("Complaint resolution", 20, 0, ""), ("Attendance", 15, 0, "")] : [("Collection rate", 25, 0, ""), ("Complaint SLA", 20, 0, ""), ("Staff attendance", 10, 0, ""), ("Resident satisfaction", 25, 0, ""), ("Audit compliance", 20, 0, "")];
}
