using HQHRMS.Data;
using HQHRMS.Models;
using HQHRMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Kpi;

[Authorize(Roles = "superadmin,hr_manager,building_manager,staff")]
public class AppraisalModel : PageModel
{
    private readonly HrmsDbContext _db;
    public AppraisalModel(HrmsDbContext db) => _db = db;

    [BindProperty(SupportsGet = true, Name = "id")] public int? AppraisalId { get; set; }
    [BindProperty] public CreateInput Create { get; set; } = new();
    [BindProperty] public ReviewerInput ReviewerSelection { get; set; } = new();
    [BindProperty] public ReviewInput Review { get; set; } = new();
    public List<EmployeeChoice> Employees { get; private set; } = [];
    public List<AppraisalCycle> Cycles { get; private set; } = [];
    public List<AppraisalListItem> Appraisals { get; private set; } = [];
    public Appraisal? Current { get; private set; }
    public List<KpiMetric> Components { get; private set; } = [];
    public List<ReviewerView> Reviews { get; private set; } = [];
    public AppraisalReviewer? CurrentReviewer { get; private set; }
    public decimal OverallScore { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanAssignReviewers => CanEdit && !IsApproved;
    public bool IsApproved => Current?.Status == "Approved";
    public string Grade => OverallScore >= 90 ? "Exceeds expectations" : OverallScore >= 75 ? "Meets expectations" : "Needs development";

    public class CreateInput { public int EmployeeId { get; set; } public int? CycleId { get; set; } }
    public class ReviewerInput { public int? SupervisorReviewerId { get; set; } public int? PeerReviewer1Id { get; set; } public int? PeerReviewer2Id { get; set; } }
    public class ReviewInput { public decimal? Score { get; set; } public string? Comments { get; set; } }
    public record AppraisalListItem(int Id, string Employee, string Position, string Status, decimal Score);
    public record ReviewerView(string Type, string Name, string Status, decimal? Score, string? Comments, DateTime? SubmittedOn);

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        var currentEmployee = await KpiAuth.CurrentEmployeeAsync(_db, User);
        if (!KpiAuth.CanEditPerformance(User)) return Forbid();
        var employee = await _db.Employees.FindAsync(Create.EmployeeId);
        if (employee is null || !KpiAuth.CanAccessEmployee(User, currentEmployee, employee.EmployeeID, employee.SiteId)) return Forbid();
        var cycle = Create.CycleId is int cycleId ? await _db.AppraisalCycles.FindAsync(cycleId) : await CurrentCycleAsync();
        if (cycle is null) return BadRequest();

        var appraisal = new Appraisal { CycleID = cycle.CycleID, EmployeeID = employee.EmployeeID, Status = "Draft" };
        _db.Appraisals.Add(appraisal);
        await _db.SaveChangesAsync();
        _db.KpiMetrics.AddRange(
            new KpiMetric { AppraisalID = appraisal.AppraisalID, MetricName = "KPI performance", WeightPercentage = 40, Score = 0, Comments = "Scorecard result" },
            new KpiMetric { AppraisalID = appraisal.AppraisalID, MetricName = "Supervisor assessment", WeightPercentage = 25, Score = 0, Comments = "Awaiting supervisor review" },
            new KpiMetric { AppraisalID = appraisal.AppraisalID, MetricName = "Peer feedback", WeightPercentage = 20, Score = 0, Comments = "Awaiting peer review" },
            new KpiMetric { AppraisalID = appraisal.AppraisalID, MetricName = "Self assessment", WeightPercentage = 15, Score = 0, Comments = "Awaiting self review" });
        _db.AppraisalReviewers.Add(new AppraisalReviewer { AppraisalId = appraisal.AppraisalID, EmployeeId = employee.EmployeeID, ReviewerType = "Self", Status = "Assigned" });
        await _db.SaveChangesAsync();
        TempData["Toast"] = $"360° appraisal created for {employee.FullName}";
        return RedirectToPage("/Kpi/Appraisal", new { id = appraisal.AppraisalID });
    }

    public async Task<IActionResult> OnPostAssignReviewersAsync()
    {
        var appraisal = await FindAppraisalAsync();
        if (appraisal is null) return NotFound();
        if (!KpiAuth.CanEditPerformance(User)) return Forbid();
        if (appraisal.Status == "Approved") return Locked(appraisal.AppraisalID);

        var reviewerIds = new[] { ReviewerSelection.SupervisorReviewerId, ReviewerSelection.PeerReviewer1Id, ReviewerSelection.PeerReviewer2Id }
            .Where(id => id.HasValue).Select(id => id!.Value).ToList();
        if (reviewerIds.Distinct().Count() != reviewerIds.Count || reviewerIds.Contains(appraisal.EmployeeID ?? 0))
        {
            TempData["Toast"] = "Choose different reviewers and do not assign the employee under review.";
            return RedirectToPage("/Kpi/Appraisal", new { id = appraisal.AppraisalID });
        }
        var validIds = await _db.Employees.Where(e => reviewerIds.Contains(e.EmployeeID) && e.Status == "Active").Select(e => e.EmployeeID).ToListAsync();
        if (validIds.Count != reviewerIds.Count) return BadRequest();

        var assigned = await _db.AppraisalReviewers.Where(r => r.AppraisalId == appraisal.AppraisalID && r.ReviewerType != "Self").ToListAsync();
        _db.AppraisalReviewers.RemoveRange(assigned);
        if (ReviewerSelection.SupervisorReviewerId is int supervisorId)
            _db.AppraisalReviewers.Add(new AppraisalReviewer { AppraisalId = appraisal.AppraisalID, EmployeeId = supervisorId, ReviewerType = "Supervisor", Status = "Assigned" });
        foreach (var peerId in new[] { ReviewerSelection.PeerReviewer1Id, ReviewerSelection.PeerReviewer2Id }.Where(id => id.HasValue).Select(id => id!.Value))
            _db.AppraisalReviewers.Add(new AppraisalReviewer { AppraisalId = appraisal.AppraisalID, EmployeeId = peerId, ReviewerType = "Peer", Status = "Assigned" });
        appraisal.Status = "In review";
        await _db.SaveChangesAsync();
        TempData["Toast"] = "Reviewer assignments saved.";
        return RedirectToPage("/Kpi/Appraisal", new { id = appraisal.AppraisalID });
    }

    public Task<IActionResult> OnPostSupervisorAsync() => SubmitReviewAsync("Supervisor");
    public Task<IActionResult> OnPostPeerAsync() => SubmitReviewAsync("Peer");
    public Task<IActionResult> OnPostSelfAsync() => SubmitReviewAsync("Self");

    public async Task<IActionResult> OnPostApproveAsync()
    {
        var appraisal = await FindAppraisalAsync();
        if (appraisal is null) return NotFound();
        if (!KpiAuth.CanEditPerformance(User)) return Forbid();
        if (appraisal.Status == "Approved") return Locked(appraisal.AppraisalID);
        var metrics = await _db.KpiMetrics.Where(m => m.AppraisalID == appraisal.AppraisalID).ToListAsync();
        var totalWeight = metrics.Sum(m => m.WeightPercentage);
        if (totalWeight != 100m)
        {
            TempData["Toast"] = $"Cannot approve: appraisal weights currently total {totalWeight:0.##}%; they must total 100%.";
            return RedirectToPage("/Kpi/Appraisal", new { id = appraisal.AppraisalID });
        }
        if (!await _db.AppraisalReviewers.AnyAsync(r => r.AppraisalId == appraisal.AppraisalID && r.ReviewerType != "Self"))
        {
            TempData["Toast"] = "Assign at least one supervisor or peer reviewer before approving the appraisal.";
            return RedirectToPage("/Kpi/Appraisal", new { id = appraisal.AppraisalID });
        }
        appraisal.FinalScore = Calculate(metrics);
        appraisal.Status = "Approved";
        await _db.SaveChangesAsync();
        TempData["Toast"] = "360° appraisal approved and locked.";
        return RedirectToPage("/Kpi/Appraisal", new { id = appraisal.AppraisalID });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!KpiAuth.CanEditPerformance(User)) return Forbid();

        var appraisal = await FindAppraisalByIdAsync(id);
        if (appraisal is null) return NotFound();

        var metrics = await _db.KpiMetrics.Where(m => m.AppraisalID == id).ToListAsync();
        var reviewers = await _db.AppraisalReviewers.Where(r => r.AppraisalId == id).ToListAsync();
        _db.KpiMetrics.RemoveRange(metrics);
        _db.AppraisalReviewers.RemoveRange(reviewers);
        _db.Appraisals.Remove(appraisal);
        await _db.SaveChangesAsync();
        TempData["Toast"] = $"Deleted the appraisal for {appraisal.Employee?.FullName ?? "the selected employee"}.";
        return RedirectToPage("/Kpi/Appraisal");
    }

    public async Task<IActionResult> OnPostClearAllAsync()
    {
        if (!KpiAuth.CanEditPerformance(User)) return Forbid();

        var currentEmployee = await KpiAuth.CurrentEmployeeAsync(_db, User);
        var appraisals = await ScopedAppraisals(currentEmployee).ToListAsync();
        if (appraisals.Count == 0)
        {
            TempData["Toast"] = "There are no appraisals to clear in your scope.";
            return RedirectToPage("/Kpi/Appraisal");
        }

        var ids = appraisals.Select(a => a.AppraisalID).ToList();
        var metrics = await _db.KpiMetrics.Where(m => m.AppraisalID.HasValue && ids.Contains(m.AppraisalID.Value)).ToListAsync();
        var reviewers = await _db.AppraisalReviewers.Where(r => ids.Contains(r.AppraisalId)).ToListAsync();
        _db.KpiMetrics.RemoveRange(metrics);
        _db.AppraisalReviewers.RemoveRange(reviewers);
        _db.Appraisals.RemoveRange(appraisals);
        await _db.SaveChangesAsync();
        TempData["Toast"] = $"Cleared {appraisals.Count} appraisal record(s) from your permitted scope.";
        return RedirectToPage("/Kpi/Appraisal");
    }

    public IActionResult OnPostResetList()
    {
        TempData["Toast"] = "The appraisal register was refreshed and the current selection was reset.";
        return RedirectToPage("/Kpi/Appraisal");
    }

    public bool CanSubmitReview(string reviewerType) => !IsApproved && CurrentReviewer?.ReviewerType == reviewerType;

    private async Task<IActionResult> SubmitReviewAsync(string reviewerType)
    {
        var appraisal = await FindAppraisalAsync();
        if (appraisal is null) return NotFound();
        if (appraisal.Status == "Approved") return Locked(appraisal.AppraisalID);
        var currentEmployee = await KpiAuth.CurrentEmployeeAsync(_db, User);
        if (currentEmployee is null) return Forbid();

        if (KpiAuth.IsStaff(User))
        {
            if (reviewerType == "Supervisor") return Forbid();
            if (reviewerType == "Self" && appraisal.EmployeeID != currentEmployee.EmployeeID) return Forbid();
        }

        var reviewer = await _db.AppraisalReviewers.FirstOrDefaultAsync(r => r.AppraisalId == appraisal.AppraisalID && r.EmployeeId == currentEmployee.EmployeeID && r.ReviewerType == reviewerType);
        if (reviewer is null) return Forbid();
        if (Review.Score is null || Review.Score is < 0 or > 100)
        {
            TempData["Toast"] = "Enter a score between 0 and 100.";
            return RedirectToPage("/Kpi/Appraisal", new { id = appraisal.AppraisalID });
        }
        reviewer.Score = Math.Clamp(Review.Score.Value, 0, 100);
        reviewer.Comments = Review.Comments?.Trim();
        reviewer.Status = "Submitted";
        reviewer.SubmittedOn = DateTime.UtcNow;
        appraisal.Status = "In review";
        await RecalculateReviewerMetricsAsync(appraisal);
        await _db.SaveChangesAsync();
        TempData["Toast"] = $"{reviewerType} review submitted.";
        return RedirectToPage("/Kpi/Appraisal", new { id = appraisal.AppraisalID });
    }

    private async Task RecalculateReviewerMetricsAsync(Appraisal appraisal)
    {
        var reviewers = await _db.AppraisalReviewers.Where(r => r.AppraisalId == appraisal.AppraisalID && r.Status == "Submitted").ToListAsync();
        var metrics = await _db.KpiMetrics.Where(m => m.AppraisalID == appraisal.AppraisalID).ToListAsync();
        SetMetric(metrics, "Supervisor assessment", reviewers.Where(r => r.ReviewerType == "Supervisor").Select(r => r.Score).FirstOrDefault(), reviewers.Where(r => r.ReviewerType == "Supervisor").Select(r => r.Comments).FirstOrDefault());
        var peers = reviewers.Where(r => r.ReviewerType == "Peer" && r.Score.HasValue).ToList();
        SetMetric(metrics, "Peer feedback", peers.Count == 0 ? null : peers.Average(r => r.Score!.Value), peers.Count == 0 ? null : string.Join(" | ", peers.Select(r => r.Comments).Where(c => !string.IsNullOrWhiteSpace(c))));
        SetMetric(metrics, "Self assessment", reviewers.Where(r => r.ReviewerType == "Self").Select(r => r.Score).FirstOrDefault(), reviewers.Where(r => r.ReviewerType == "Self").Select(r => r.Comments).FirstOrDefault());
        appraisal.ManagerScore = metrics.FirstOrDefault(m => m.MetricName == "Supervisor assessment")?.Score;
        appraisal.SelfScore = metrics.FirstOrDefault(m => m.MetricName == "Self assessment")?.Score;
    }

    private static void SetMetric(List<KpiMetric> metrics, string name, decimal? score, string? comments)
    {
        var metric = metrics.FirstOrDefault(m => m.MetricName == name);
        if (metric is null) return;
        metric.Score = score ?? 0;
        metric.Comments = string.IsNullOrWhiteSpace(comments) ? "No comments submitted." : comments;
    }

    private async Task LoadAsync()
    {
        ViewData["Title"] = "360° Appraisal";
        var currentEmployee = await KpiAuth.CurrentEmployeeAsync(_db, User);
        CanEdit = KpiAuth.CanEditPerformance(User);
        var employees = _db.Employees.Where(e => e.Status == "Active");
        if (KpiAuth.IsBuildingManager(User)) employees = employees.Where(e => currentEmployee != null && e.SiteId == currentEmployee.SiteId);
        else if (KpiAuth.IsStaff(User)) employees = employees.Where(e => currentEmployee != null && e.EmployeeID == currentEmployee.EmployeeID);
        Employees = await employees.OrderBy(e => e.FullName).Select(e => new EmployeeChoice(e.EmployeeID, e.FullName, e.Position ?? "Employee")).ToListAsync();
        Cycles = await _db.AppraisalCycles.OrderByDescending(c => c.EndDate).ToListAsync();

        var appraisals = ScopedAppraisals(currentEmployee);
        var listed = await appraisals.OrderByDescending(a => a.AppraisalID).ToListAsync();
        Appraisals = listed.Where(a => a.Employee is not null).Select(a => new AppraisalListItem(a.AppraisalID, a.Employee!.FullName, a.Employee.Position ?? "Employee", a.Status ?? "Draft", a.FinalScore ?? 0)).ToList();
        if (AppraisalId is null) AppraisalId = Appraisals.FirstOrDefault()?.Id;
        if (AppraisalId is null) return;
        Current = await FindAppraisalAsync();
        if (Current is null) return;
        Components = await _db.KpiMetrics.Where(m => m.AppraisalID == Current.AppraisalID).OrderBy(m => m.MetricID).ToListAsync();
        OverallScore = Calculate(Components);
        var reviewers = await _db.AppraisalReviewers.Include(r => r.Employee).Where(r => r.AppraisalId == Current.AppraisalID).OrderBy(r => r.ReviewerType).ThenBy(r => r.AppraisalReviewerID).ToListAsync();
        Reviews = reviewers.Where(r => r.Employee is not null).Select(r => new ReviewerView(r.ReviewerType, r.Employee!.FullName, r.Status, r.Score, r.Comments, r.SubmittedOn)).ToList();
        var peerIds = reviewers.Where(r => r.ReviewerType == "Peer").Select(r => (int?)r.EmployeeId).ToList();
        ReviewerSelection.SupervisorReviewerId = reviewers.FirstOrDefault(r => r.ReviewerType == "Supervisor")?.EmployeeId;
        ReviewerSelection.PeerReviewer1Id = peerIds.ElementAtOrDefault(0);
        ReviewerSelection.PeerReviewer2Id = peerIds.ElementAtOrDefault(1);
        CurrentReviewer = currentEmployee is null ? null : reviewers.FirstOrDefault(r => r.EmployeeId == currentEmployee.EmployeeID);
        if (CurrentReviewer is not null) Review = new ReviewInput { Score = CurrentReviewer.Score, Comments = CurrentReviewer.Comments };
    }

    private async Task<Appraisal?> FindAppraisalAsync()
    {
        if (AppraisalId is null) return null;
        var appraisal = await _db.Appraisals.Include(a => a.Employee).FirstOrDefaultAsync(a => a.AppraisalID == AppraisalId);
        var currentEmployee = await KpiAuth.CurrentEmployeeAsync(_db, User);
        if (appraisal is null) return null;

        var canAccessSelfOrManaged = KpiAuth.CanAccessEmployee(User, currentEmployee, appraisal.EmployeeID, appraisal.Employee?.SiteId);
        var isAssignedReviewer = currentEmployee is not null && await _db.AppraisalReviewers.AnyAsync(r => r.AppraisalId == appraisal.AppraisalID && r.EmployeeId == currentEmployee.EmployeeID);

        return canAccessSelfOrManaged || (KpiAuth.IsStaff(User) && isAssignedReviewer) ? appraisal : null;
    }

    private async Task<Appraisal?> FindAppraisalByIdAsync(int id)
    {
        var appraisal = await _db.Appraisals.Include(a => a.Employee).FirstOrDefaultAsync(a => a.AppraisalID == id);
        var currentEmployee = await KpiAuth.CurrentEmployeeAsync(_db, User);
        return appraisal is not null && KpiAuth.CanAccessEmployee(User, currentEmployee, appraisal.EmployeeID, appraisal.Employee?.SiteId) ? appraisal : null;
    }

    private IQueryable<Appraisal> ScopedAppraisals(Employee? currentEmployee = null)
    {
        var appraisals = _db.Appraisals.Include(a => a.Employee).AsQueryable();
        if (KpiAuth.IsBuildingManager(User))
            appraisals = appraisals.Where(a => currentEmployee != null && a.Employee!.SiteId == currentEmployee.SiteId);
        else if (KpiAuth.IsStaff(User))
            appraisals = appraisals.Where(a =>
                currentEmployee != null &&
                (a.EmployeeID == currentEmployee.EmployeeID ||
                 _db.AppraisalReviewers.Any(r => r.AppraisalId == a.AppraisalID && r.EmployeeId == currentEmployee.EmployeeID)));
        return appraisals;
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

    private IActionResult Locked(int appraisalId)
    {
        TempData["Toast"] = "This appraisal is already approved and locked.";
        return RedirectToPage("/Kpi/Appraisal", new { id = appraisalId });
    }

    private static decimal Calculate(IEnumerable<KpiMetric> metrics)
    {
        var rows = metrics.Where(m => m.WeightPercentage > 0).ToList();
        var total = rows.Sum(m => m.WeightPercentage);
        return total == 0 ? 0 : Math.Round(rows.Sum(m => (m.Score ?? 0) * m.WeightPercentage) / total, 1);
    }
}
