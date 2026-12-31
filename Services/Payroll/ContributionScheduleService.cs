using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>Employer, employee and total contribution for one wage.</summary>
public sealed record ContributionAmounts(decimal Employer, decimal Employee, decimal Total);

/// <summary>
/// The verified SOCSO and EIS schedules in force on one date (latest verified per scheme).
/// Immutable once built, so one instance can serve every employee in a payroll run.
/// </summary>
public sealed class ContributionScheduleSet
{
    private sealed record Entry(
        int ScheduleId,
        DateTime EffectiveFrom,
        ContributionScheduleBand[] Bands
    );

    private readonly Dictionary<string, Entry> _byScheme = new(StringComparer.OrdinalIgnoreCase);

    internal void Add(
        string scheme,
        int scheduleId,
        DateTime effectiveFrom,
        IEnumerable<ContributionScheduleBand> bands
    ) =>
        _byScheme[scheme] = new Entry(
            scheduleId,
            effectiveFrom,
            bands.OrderBy(b => b.UpperWage).ToArray()
        );

    public bool Has(string scheme) => _byScheme.ContainsKey(scheme);

    /// <summary>The schedule row used, so a payslip can be traced back to its table.</summary>
    public int? ScheduleIdFor(string scheme) =>
        _byScheme.TryGetValue(scheme, out var e) ? e.ScheduleId : null;

    /// <summary>The highest wage in the table (the wage ceiling), or null when not loaded.</summary>
    public decimal? Ceiling(string scheme) =>
        _byScheme.TryGetValue(scheme, out var e) && e.Bands.Length > 0
            ? e.Bands[^1].UpperWage
            : null;

    /// <summary>
    /// Looks the wage up in the scheme's table. Wages above the top band are charged at the top
    /// band (the wage ceiling) and <paramref name="capped"/> is set. Returns false only when the
    /// scheme has no verified schedule for this date.
    /// <paramref name="secondCategory"/> selects the SOCSO Second Category columns.
    /// </summary>
    public bool TryGetAmounts(
        string scheme,
        decimal wage,
        bool secondCategory,
        out ContributionAmounts amounts,
        out bool capped
    )
    {
        amounts = new ContributionAmounts(0m, 0m, 0m);
        capped = false;
        if (!_byScheme.TryGetValue(scheme, out var entry) || entry.Bands.Length == 0)
            return false;

        wage = Math.Round(wage, 2, MidpointRounding.AwayFromZero);
        if (wage <= 0m)
            return true;

        var bands = entry.Bands;
        int lo = 0,
            hi = bands.Length - 1,
            found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (bands[mid].UpperWage >= wage)
            {
                found = mid;
                hi = mid - 1;
            }
            else
            {
                lo = mid + 1;
            }
        }

        if (found < 0)
        {
            found = bands.Length - 1;
            capped = true;
        }

        var b = bands[found];
        amounts = secondCategory
            ? new ContributionAmounts(
                b.SecondEmployerAmount,
                b.SecondEmployeeAmount,
                b.SecondTotalAmount
            )
            : new ContributionAmounts(b.EmployerAmount, b.EmployeeAmount, b.TotalAmount);
        return true;
    }
}

/// <summary>
/// Loads the verified SOCSO and EIS schedules. Register as scoped; results are cached per date
/// for the lifetime of the instance, so a payroll run does one query, not one per employee.
/// </summary>
public sealed class ContributionScheduleService
{
    private readonly HrmsDbContext _context;
    private readonly Dictionary<DateTime, ContributionScheduleSet> _cache = new();

    public ContributionScheduleService(HrmsDbContext context) => _context = context;

    /// <summary>
    /// First Category = employment injury + invalidity; Second Category = employment injury only.
    /// CONFIRM this mapping against PERKESO's rules before going live: it assumes employees
    /// aged 60 and above are Second Category. Rules for foreign workers also differ.
    /// </summary>
    public static bool UsesSecondCategory(bool age60Above) => age60Above;

    public async Task<ContributionScheduleSet> LoadAsync(
        DateTime asAt,
        CancellationToken ct = default
    )
    {
        var key = asAt.Date;
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        var candidates = await _context
            .ContributionSchedules.AsNoTracking()
            .Where(s => s.IsVerified && s.EffectiveFrom <= key)
            .Select(s => new
            {
                s.Id,
                s.Scheme,
                s.EffectiveFrom,
            })
            .ToListAsync(ct);

        var chosen = candidates
            .GroupBy(x => x.Scheme)
            .Select(g =>
                g.OrderByDescending(x => x.EffectiveFrom).ThenByDescending(x => x.Id).First()
            )
            .ToList();

        var ids = chosen.Select(x => x.Id).ToList();
        var bands =
            ids.Count == 0
                ? new List<ContributionScheduleBand>()
                : await _context
                    .ContributionScheduleBands.AsNoTracking()
                    .Where(b => ids.Contains(b.ScheduleId))
                    .ToListAsync(ct);

        var set = new ContributionScheduleSet();
        foreach (var c in chosen)
            set.Add(c.Scheme, c.Id, c.EffectiveFrom, bands.Where(b => b.ScheduleId == c.Id));

        _cache[key] = set;
        return set;
    }
}

/* 
   Payroll usage:
     var set = await schedules.LoadAsync(periodEnd, ct);
     if (set.TryGetAmounts(ContributionSchemes.Socso, wage,
             ContributionScheduleService.UsesSecondCategory(isAge60Above), out var socso, out var capped)) { ... }
     if (set.TryGetAmounts(ContributionSchemes.Eis, wage, false, out var eis, out _)) { ... }
*/