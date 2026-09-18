using System.ComponentModel.DataAnnotations;
using System.Globalization;
using HQHRMS.Data;
using HQHRMS.Models;
using HQHRMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages.Kpi;

[Authorize(Roles = "superadmin,hr_manager,building_manager,staff")]
public class SiteModel : PageModel
{
    private readonly HrmsDbContext _db;
    public SiteModel(HrmsDbContext db) => _db = db;

    [BindProperty(SupportsGet = true)] public string? Site { get; set; }
    [BindProperty(SupportsGet = true)] public int? Edit { get; set; }
    [BindProperty(SupportsGet = true)] public bool New { get; set; }
    [BindProperty(SupportsGet = true)] public bool RecordCollectionRate { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }

    public List<string> SiteNames { get; set; } = [];
    public List<HQHRMS.Models.Site> AllSites { get; set; } = [];
    public string SiteName { get; set; } = "";
    public int SelectedSiteId { get; set; }
    public int Score { get; set; }
    public int Rank { get; set; }
    public int SiteCount { get; set; }
    public List<(string Category, string Metric, string Value, string Unit, string Status, string Icon)> Kpis { get; set; } = [];
    public string[] Flow { get; } = ["Task Completed", "System Captures Data", "KPI Engine Calculates", "Dashboard Updated", "Management Review"];

    public bool CanManage { get; set; }
    public List<SiteOperationalKpi> Register { get; set; } = [];
    public bool ShowForm { get; set; }
    public bool ShowCollectionRateResultForm => CanManage && RecordCollectionRate;
    public bool HasCollectionRateKpi { get; set; }
    public decimal? CollectionRateTarget { get; set; }
    public List<CollectionRateHistoryItem> CollectionRateHistory { get; set; } = [];

    [BindProperty] public OpInput Input { get; set; } = new();
    [BindProperty] public CollectionRateResultInput CollectionRateResult { get; set; } = new();

    public class OpInput
    {
        public int? Id { get; set; }
        public int SiteId { get; set; }
        [Required, MaxLength(200)] public string MetricName { get; set; } = "";
        [Required, MaxLength(80)] public string Category { get; set; } = "Security";
        [Required, MaxLength(20)] public string Unit { get; set; } = "%";
        public decimal? TargetValue { get; set; }
        public decimal? ActualValue { get; set; }
        [MaxLength(40)] public string? Period { get; set; } = "Sep 2026";
        [MaxLength(500)] public string? Description { get; set; }
        [MaxLength(30)] public string Status { get; set; } = "Active";
    }
    public class CollectionRateResultInput
    {
        public int SiteId { get; set; }
        [Required] public string PeriodMonth { get; set; } = "";
        [Range(0, 100)] public decimal? ActualValue { get; set; }
    }
    public record CollectionRateHistoryItem(DateTime PeriodMonth, decimal ActualValue);

    public static readonly string[] Categories = ["Security", "Maintenance", "Finance", "Helpdesk", "Housekeeping", "Facility", "Visitor", "Safety", "Operations"];
    public static readonly string[] Units = ["%", "score", "days", "count", "sec", "RM"];

    public async Task OnGetAsync()
    {
        ViewData["Title"] = "Site Operational KPI";
        CanManage = KpiAuth.CanManage(User);
        await LoadSiteAsync();
        await LoadRegisterAsync();

        ShowForm = CanManage && (New || Edit.HasValue);
        if (CanManage && Edit is int id)
        {
            var row = await _db.SiteOperationalKpis.FindAsync(id);
            if (row is not null)
            {
                Input = new OpInput
                {
                    Id = row.SiteOperationalKpiID,
                    SiteId = row.SiteId,
                    MetricName = row.MetricName,
                    Category = row.Category,
                    Unit = row.Unit,
                    TargetValue = row.TargetValue,
                    ActualValue = row.ActualValue,
                    Period = row.Period,
                    Description = row.Description,
                    Status = row.Status
                };
            }
            else ShowForm = New;
        }
        else if (ShowForm)
        {
            Input.SiteId = SelectedSiteId;
        }
        if (ShowCollectionRateResultForm)
        {
            CollectionRateResult.SiteId = SelectedSiteId;
            CollectionRateResult.PeriodMonth = DateTime.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        }
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (!KpiAuth.CanManage(User))
        {
            TempData["Toast"] = "Only Super Admin and HR Manager can change site KPIs.";
            return RedirectToPage(new { site = Site });
        }
        if (string.IsNullOrWhiteSpace(Input.MetricName))
        {
            TempData["Toast"] = "Metric name is required.";
            return RedirectToPage(new { site = Site, New = true });
        }

        string? siteName = null;
        SiteOperationalKpi savedRow;
        if (Input.Id is int id)
        {
            var row = await _db.SiteOperationalKpis.Include(k => k.Site).FirstOrDefaultAsync(k => k.SiteOperationalKpiID == id);
            if (row is null)
            {
                TempData["Toast"] = "That KPI was not found.";
                return RedirectToPage(new { site = Site });
            }
            Apply(row, Input);
            row.UpdatedAt = DateTime.UtcNow;
            siteName = row.Site?.Name;
            TempData["Toast"] = $"Updated {row.MetricName}";
            savedRow = row;
        }
        else
        {
            var row = new SiteOperationalKpi { CreatedAt = DateTime.UtcNow };
            Apply(row, Input);
            _db.SiteOperationalKpis.Add(row);
            TempData["Toast"] = $"Added {row.MetricName}";
            savedRow = row;
        }
        await _db.SaveChangesAsync();
        if (siteName is null)
        {
            var s = await _db.Sites.FindAsync(Input.SiteId);
            siteName = s?.Name ?? Site;
        }

        // Feed the monthly trend history table so charts like "Collection Rate
        // Trend" have real data points to plot, without adding a new table.
        await SiteSnapshotSync.SyncAsync(_db, savedRow);

        return RedirectToPage(new { site = siteName });
    }

    public async Task<IActionResult> OnPostSaveCollectionRateResultAsync()
    {
        if (!KpiAuth.CanManage(User)) return Forbid();

        var site = await _db.Sites.FindAsync(CollectionRateResult.SiteId);
        if (site is null) return BadRequest();
        var collectionRateKpi = await _db.SiteOperationalKpis
            .Where(k => k.SiteId == site.SiteId && k.Status == "Active" && k.MetricName.Contains("collection rate"))
            .OrderByDescending(k => k.UpdatedAt ?? k.CreatedAt)
            .FirstOrDefaultAsync();
        if (collectionRateKpi is null)
        {
            TempData["Toast"] = "Create an active Collection Rate KPI for this site before recording results.";
            return RedirectToPage(new { site = site.Name, RecordCollectionRate = true });
        }
        if (CollectionRateResult.ActualValue is null || CollectionRateResult.ActualValue is < 0 or > 100 ||
            !DateTime.TryParseExact(CollectionRateResult.PeriodMonth, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var period))
        {
            TempData["Toast"] = "Enter a reporting month and a Collection Rate between 0 and 100%.";
            return RedirectToPage(new { site = site.Name, RecordCollectionRate = true });
        }

        var periodMonth = new DateTime(period.Year, period.Month, 1);
        await SiteSnapshotSync.RecordCollectionRateAsync(_db, site.SiteId, periodMonth, CollectionRateResult.ActualValue.Value);

        // Keep the live KPI card in step with the newest saved result, but do
        // not overwrite it when an administrator is backfilling an older month.
        var latestSavedMonth = await _db.SiteKpiSnapshots
            .Where(s => s.SiteId == site.SiteId && s.CollectionRatePercent.HasValue)
            .Select(s => (DateTime?)s.PeriodMonth)
            .MaxAsync();
        if (latestSavedMonth == periodMonth)
        {
            collectionRateKpi.ActualValue = CollectionRateResult.ActualValue.Value;
            collectionRateKpi.Period = periodMonth.ToString("MMM yyyy", CultureInfo.InvariantCulture);
            collectionRateKpi.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }

        TempData["Toast"] = $"Saved Collection Rate {CollectionRateResult.ActualValue:0.##}% for {periodMonth.ToString("MMM yyyy", CultureInfo.InvariantCulture)}. The trend has been updated.";
        return RedirectToPage(new { site = site.Name });
    }

    public async Task<IActionResult> OnPostDeactivateAsync(int id)
    {
        if (!KpiAuth.CanManage(User)) return RedirectToPage(new { site = Site });
        var row = await _db.SiteOperationalKpis.FindAsync(id);
        if (row is not null)
        {
            row.Status = row.Status == "Active" ? "Inactive" : "Active";
            row.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["Toast"] = row.Status == "Active" ? $"Reactivated {row.MetricName}" : $"Deactivated {row.MetricName}";
        }
        return RedirectToPage(new { site = Site, Status });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!KpiAuth.CanManage(User)) return RedirectToPage(new { site = Site });
        var row = await _db.SiteOperationalKpis.FindAsync(id);
        if (row is not null)
        {
            _db.SiteOperationalKpis.Remove(row);
            await _db.SaveChangesAsync();
            TempData["Toast"] = $"Deleted {row.MetricName}";
        }
        return RedirectToPage(new { site = Site, Status });
    }

    static void Apply(SiteOperationalKpi row, OpInput input)
    {
        row.SiteId = input.SiteId;
        row.MetricName = input.MetricName.Trim();
        row.Category = string.IsNullOrWhiteSpace(input.Category) ? "Operations" : input.Category;
        row.Unit = string.IsNullOrWhiteSpace(input.Unit) ? "%" : input.Unit;
        row.TargetValue = input.TargetValue;
        row.ActualValue = input.ActualValue;
        row.Period = input.Period;
        row.Description = input.Description;
        row.Status = input.Status is "Inactive" ? "Inactive" : "Active";
    }

    async Task LoadRegisterAsync()
    {
        var q = _db.SiteOperationalKpis.Include(k => k.Site).Where(k => k.SiteId == SelectedSiteId);
        if (string.Equals(Status, "Active", StringComparison.OrdinalIgnoreCase))
            q = q.Where(k => k.Status == "Active");
        else if (string.Equals(Status, "Inactive", StringComparison.OrdinalIgnoreCase))
            q = q.Where(k => k.Status == "Inactive");
        Register = await q.OrderBy(k => k.Category).ThenBy(k => k.MetricName).ToListAsync();
    }

    async Task LoadSiteAsync()
    {
        var sites = await _db.Sites.OrderBy(s => s.Name).ToListAsync();
        AllSites = sites;
        SiteNames = sites.Select(s => s.Name).ToList();
        SiteName = SiteNames.Contains(Site ?? "") ? Site! : SiteNames.FirstOrDefault() ?? "—";
        SelectedSiteId = sites.FirstOrDefault(s => s.Name == SiteName)?.SiteId ?? 0;
        var snaps = await _db.SiteKpiSnapshots.Include(s => s.Site).ToListAsync();
        var latest = snaps.Select(s => s.PeriodMonth).DefaultIfEmpty().Max();
        var activeOpKpis = await _db.SiteOperationalKpis.Where(k => k.Status == "Active").ToListAsync();
        var opKpisBySite = activeOpKpis.GroupBy(k => k.SiteId).ToDictionary(g => g.Key, g => g.ToList());

        var ranked = sites.Select(s =>
        {
            // Prefer the live score derived from this site's own operational KPI
            // register; only fall back to the historical snapshot table if the
            // site has not had any KPIs entered yet.
            var opScore = opKpisBySite.TryGetValue(s.SiteId, out var kpis) ? KpiScoring.SiteScore(kpis) : null;
            int score;
            if (opScore is int fromKpis)
            {
                score = fromKpis;
            }
            else
            {
                var last = snaps.Where(x => x.SiteId == s.SiteId && x.PeriodMonth == latest).FirstOrDefault();
                score = last is null ? 0 : (int)Math.Round(
                    ((last.CollectionRatePercent ?? 0) * 0.4m) +
                    ((last.ComplaintSlaPercent ?? 0) * 0.3m) +
                    ((last.GuardPatrolSuccessPercent ?? 0) * 0.2m) +
                    ((last.ResidentSatisfactionScore ?? 0) * 2m));
            }
            return (s.Name, Score: Math.Clamp(score, 0, 100));
        }).OrderByDescending(x => x.Score).ToList();
        SiteCount = ranked.Count;
        var row = ranked.Select((x, i) => (x.Name, x.Score, Rank: i + 1)).FirstOrDefault(x => x.Name == SiteName);
        Score = row.Score;
        Rank = row.Rank == 0 ? 1 : row.Rank;

        var live = await _db.SiteOperationalKpis.Where(k => k.SiteId == SelectedSiteId && k.Status == "Active").ToListAsync();
        var collectionRateKpi = live
            .OrderByDescending(k => k.UpdatedAt ?? k.CreatedAt)
            .FirstOrDefault(k => k.MetricName.Contains("collection rate", StringComparison.OrdinalIgnoreCase));
        HasCollectionRateKpi = collectionRateKpi is not null;
        CollectionRateTarget = collectionRateKpi?.TargetValue;
        CollectionRateHistory = await _db.SiteKpiSnapshots
            .Where(s => s.SiteId == SelectedSiteId && s.CollectionRatePercent.HasValue)
            .OrderByDescending(s => s.PeriodMonth)
            .Select(s => new CollectionRateHistoryItem(s.PeriodMonth, s.CollectionRatePercent!.Value))
            .ToListAsync();
        if (live.Count > 0)
        {
            Kpis = live.Select(k =>
            {
                var onTarget = (k.ActualValue ?? 0) >= (k.TargetValue ?? 0);
                return (k.Category, k.MetricName, Format(k.ActualValue, k.Unit).TrimEnd('%').Replace(" sec", ""), k.Unit == "%" ? "%" : k.Unit == "sec" ? " sec" : k.Unit == "days" ? " d" : "", onTarget ? "green" : "amber", IconFor(k.Category));
            }).ToList();
        }
    }

    public static string Format(decimal? value, string unit) => unit switch
    {
        "%" => $"{value ?? 0:0.##}%",
        "score" => $"{value ?? 0:0.0}",
        "sec" => $"{value ?? 0:0} sec",
        "days" => $"{value ?? 0:0} d",
        "RM" => $"RM {value ?? 0:0.##}",
        _ => $"{value ?? 0:0.##} {unit}"
    };

    static string IconFor(string category) => category switch
    {
        "Finance" => "$",
        "Security" => "✓",
        "Helpdesk" => "◉",
        "Facility" => "▣",
        "Visitor" => "↔",
        "Safety" => "✓",
        _ => "✓"
    };
}
