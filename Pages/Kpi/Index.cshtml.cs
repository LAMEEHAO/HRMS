using System.ComponentModel.DataAnnotations;
using HQHRMS.Data;
using HQHRMS.Models;
using HQHRMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Kpi;

[Authorize(Roles = "superadmin,hr_manager,building_manager,staff")]
public class IndexModel : PageModel
{
    private readonly HrmsDbContext _db;
    public IndexModel(HrmsDbContext db) => _db = db;

    public record SiteRow(int Rank, string Name, int Score, double[] Trend);
    public record Card(string Label, string Value, string Delta, bool Up, string Icon, string Tone);

    public List<SiteRow> Sites { get; set; } = [];
    public List<Card> Cards { get; set; } = [];
    public string LineChart { get; set; } = "";
    public bool HasCollectionRateHistory { get; set; }
    public string BarChart { get; set; } = "";
    public List<(string Icon, string Title, string Text)> Insights { get; set; } = [];

    public bool CanManage { get; set; }
    public List<CorporateKpi> Register { get; set; } = [];
    public bool ShowForm { get; set; }

    [BindProperty(SupportsGet = true)] public int? Edit { get; set; }
    [BindProperty(SupportsGet = true)] public bool New { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }

    [BindProperty] public KpiInput Input { get; set; } = new();

    public class KpiInput
    {
        public int? Id { get; set; }
        [Required, MaxLength(200)] public string Name { get; set; } = "";
        [Required, MaxLength(80)] public string Category { get; set; } = "Finance";
        [Required, MaxLength(20)] public string Unit { get; set; } = "%";
        public decimal? TargetValue { get; set; }
        public decimal? CurrentValue { get; set; }
        [MaxLength(40)] public string? Period { get; set; } = "Sep 2026";
        [MaxLength(150)] public string? Owner { get; set; }
        [MaxLength(500)] public string? Description { get; set; }
        [MaxLength(30)] public string Status { get; set; } = "Active";
    }

    public static readonly string[] Categories = ["Finance", "People", "Operations", "Service", "Compliance", "Safety"];
    public static readonly string[] Units = ["%", "score", "days", "count", "RM"];

    public async Task OnGetAsync()
    {
        ViewData["Title"] = "Corporate KPI";
        CanManage = KpiAuth.CanManage(User);
        await LoadDashboardAsync();
        await LoadRegisterAsync();

        ShowForm = CanManage && (New || Edit.HasValue);
        if (CanManage && Edit is int id)
        {
            var row = await _db.CorporateKpis.FindAsync(id);
            if (row is not null)
            {
                Input = new KpiInput
                {
                    Id = row.CorporateKpiID,
                    Name = row.Name,
                    Category = row.Category,
                    Unit = row.Unit,
                    TargetValue = row.TargetValue,
                    CurrentValue = row.CurrentValue,
                    Period = row.Period,
                    Owner = row.Owner,
                    Description = row.Description,
                    Status = row.Status
                };
            }
            else
            {
                ShowForm = New;
            }
        }
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (!KpiAuth.CanManage(User))
        {
            TempData["Toast"] = "Only Super Admin and HR Manager can change corporate KPIs.";
            return RedirectToPage();
        }
        if (string.IsNullOrWhiteSpace(Input.Name))
        {
            TempData["Toast"] = "KPI name is required.";
            return RedirectToPage(new { New = true });
        }

        if (Input.Id is int id)
        {
            var row = await _db.CorporateKpis.FindAsync(id);
            if (row is null)
            {
                TempData["Toast"] = "That KPI was not found.";
                return RedirectToPage();
            }
            Apply(row, Input);
            row.UpdatedAt = DateTime.UtcNow;
            TempData["Toast"] = $"Updated {row.Name}";
        }
        else
        {
            var row = new CorporateKpi { CreatedAt = DateTime.UtcNow };
            Apply(row, Input);
            _db.CorporateKpis.Add(row);
            TempData["Toast"] = $"Added {row.Name}";
        }
        await _db.SaveChangesAsync();
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeactivateAsync(int id)
    {
        if (!KpiAuth.CanManage(User)) return RedirectToPage();
        var row = await _db.CorporateKpis.FindAsync(id);
        if (row is not null)
        {
            row.Status = row.Status == "Active" ? "Inactive" : "Active";
            row.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["Toast"] = row.Status == "Active" ? $"Reactivated {row.Name}" : $"Deactivated {row.Name}";
        }
        return RedirectToPage(new { Status });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!KpiAuth.CanManage(User)) return RedirectToPage();
        var row = await _db.CorporateKpis.FindAsync(id);
        if (row is not null)
        {
            _db.CorporateKpis.Remove(row);
            await _db.SaveChangesAsync();
            TempData["Toast"] = $"Deleted {row.Name}";
        }
        return RedirectToPage(new { Status });
    }

    public async Task<IActionResult> OnGetMonthlyReportAsync()
    {
        CanManage = KpiAuth.CanManage(User);
        await LoadDashboardAsync();
        await LoadRegisterAsync();

        var report = MonthlyReportPdf.Create(Cards, Sites, Register, Insights);
        var fileName = $"monthly-kpi-report-{DateTime.UtcNow:yyyy-MM-dd}.pdf";
        return File(report, "application/pdf", fileName);
    }

    static void Apply(CorporateKpi row, KpiInput input)
    {
        row.Name = input.Name.Trim();
        row.Category = string.IsNullOrWhiteSpace(input.Category) ? "Finance" : input.Category;
        row.Unit = string.IsNullOrWhiteSpace(input.Unit) ? "%" : input.Unit;
        row.TargetValue = input.TargetValue;
        row.CurrentValue = input.CurrentValue;
        row.Period = input.Period;
        row.Owner = input.Owner;
        row.Description = input.Description;
        row.Status = input.Status is "Inactive" ? "Inactive" : "Active";
    }

    async Task LoadRegisterAsync()
    {
        var q = _db.CorporateKpis.AsQueryable();
        if (string.Equals(Status, "Active", StringComparison.OrdinalIgnoreCase))
            q = q.Where(k => k.Status == "Active");
        else if (string.Equals(Status, "Inactive", StringComparison.OrdinalIgnoreCase))
            q = q.Where(k => k.Status == "Inactive");
        Register = await q.OrderBy(k => k.Category).ThenBy(k => k.Name).ToListAsync();
    }

    async Task LoadDashboardAsync()
    {
        var sites = await _db.Sites.OrderBy(s => s.SiteId).ToListAsync();
        var snaps = await _db.SiteKpiSnapshots.OrderBy(s => s.PeriodMonth).ToListAsync();
        var activeOpKpis = await _db.SiteOperationalKpis.Where(k => k.Status == "Active").ToListAsync();
        var opKpisBySite = activeOpKpis.GroupBy(k => k.SiteId).ToDictionary(g => g.Key, g => g.ToList());

        var scored = sites.Select(s =>
        {
            var hist = snaps.Where(x => x.SiteId == s.SiteId).OrderBy(x => x.PeriodMonth).ToList();

            // Prefer the live score derived from each site's operational KPI
            // register (populated from the Site Operational KPI page); fall
            // back to the historical snapshot table when a site has no KPIs
            // entered yet, so older data keeps working.
            var opScore = opKpisBySite.TryGetValue(s.SiteId, out var kpis) ? KpiScoring.SiteScore(kpis) : null;
            int score;
            if (opScore is int fromKpis)
            {
                score = fromKpis;
            }
            else
            {
                var last = hist.LastOrDefault();
                score = last is null ? 0 : (int)Math.Round(
                    ((last.CollectionRatePercent ?? 0) * 0.4m) +
                    ((last.ComplaintSlaPercent ?? 0) * 0.3m) +
                    ((last.GuardPatrolSuccessPercent ?? 0) * 0.2m) +
                    ((last.ResidentSatisfactionScore ?? 0) * 2m));
            }

            var trend = hist.Where(h => h.CollectionRatePercent.HasValue)
                .Select(h => (double)h.CollectionRatePercent!.Value).ToArray();
            return new SiteRow(0, s.Name, Math.Clamp(score, 0, 100), trend);
        }).OrderByDescending(s => s.Score).Select((s, i) => s with { Rank = i + 1 }).ToList();
        Sites = scored;

        var registerActive = await _db.CorporateKpis.Where(k => k.Status == "Active").ToListAsync();
        if (registerActive.Count > 0)
        {
            Cards = registerActive.Take(5).Select(k =>
            {
                var up = (k.CurrentValue ?? 0) >= (k.TargetValue ?? 0);
                if (k.Name.Contains("Turnover", StringComparison.OrdinalIgnoreCase))
                    up = (k.CurrentValue ?? 0) <= (k.TargetValue ?? 0);
                return new Card(k.Name, Format(k.CurrentValue, k.Unit), $"Target {Format(k.TargetValue, k.Unit)}", up, IconFor(k.Category), ToneFor(k.Category));
            }).ToList();
        }
        // Do not manufacture dashboard values when there are no saved KPIs.

        // Collection Rate Trend is intentionally based only on saved collection
        // results. Snapshot rows for another metric must not become fake 0% points.
        var collectionRateSnapshots = snaps.Where(s => s.CollectionRatePercent.HasValue).ToList();
        var months = collectionRateSnapshots.Select(s => s.PeriodMonth).Distinct().OrderBy(d => d).TakeLast(6).ToList();
        var labels = months.Select(m => m.ToString("MMM")).ToList();
        var values = months.Select(m => collectionRateSnapshots.Where(s => s.PeriodMonth == m).Average(s => (double)s.CollectionRatePercent!.Value)).ToList();
        HasCollectionRateHistory = labels.Count > 0;
        if (HasCollectionRateHistory)
            LineChart = ChartSvg.LineChart(labels, values, "#16a34a");
        BarChart = ChartSvg.BarChart(
            Sites.Select(s => s.Name.Split(' ')[0]).ToList(),
            Sites.Select(s => (double)s.Score).ToList(),
            "#4f46e5");

        Insights = [];
    }

    public static string Format(decimal? value, string unit) => unit switch
    {
        "%" => $"{value ?? 0:0.##}%",
        "score" => $"{value ?? 0:0.0}",
        "RM" => $"RM {value ?? 0:0.##}",
        _ => $"{value ?? 0:0.##} {unit}"
    };

    static string IconFor(string category) => category switch
    {
        "Finance" => "$",
        "People" => "↔",
        "Service" => "★",
        "Safety" => "✓",
        "Compliance" => "◉",
        _ => "▣"
    };

    static string ToneFor(string category) => category switch
    {
        "Finance" => "green",
        "People" => "blue",
        "Service" => "amber",
        "Safety" => "indigo",
        "Compliance" => "violet",
        _ => "indigo"
    };
}
