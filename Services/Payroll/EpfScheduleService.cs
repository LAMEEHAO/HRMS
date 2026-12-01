using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public static class EpfCalculationModes
{
    public const string Formula = "Formula";
    public const string Schedule = "Schedule";

    public static bool IsValid(string? mode) => mode is Formula or Schedule;
}

/// <summary>Employee and employer EPF contribution for one wage.</summary>
public sealed record EpfAmounts(decimal Employee, decimal Employer);

/// <summary>
/// The verified EPF schedules in force on one date: the latest verified schedule per Part.
/// Immutable once built, so it is safe to reuse for every employee in a payroll run.
/// </summary>
public sealed class EpfScheduleSet
{
    private sealed record Entry(int ScheduleId, DateTime EffectiveFrom, EpfScheduleBand[] Bands);

    private readonly Dictionary<string, Entry> _byPart = new(StringComparer.OrdinalIgnoreCase);

    internal void Add(
        string partCode,
        int scheduleId,
        DateTime effectiveFrom,
        IEnumerable<EpfScheduleBand> bands
    ) =>
        _byPart[partCode] = new Entry(
            scheduleId,
            effectiveFrom,
            bands.OrderBy(b => b.UpperWage).ToArray()
        );

    public bool HasPart(string partCode) => _byPart.ContainsKey(partCode);

    /// <summary>The schedule row used for this Part, so a payslip can be traced back to its table.</summary>
    public int? ScheduleIdFor(string partCode) =>
        _byPart.TryGetValue(partCode, out var e) ? e.ScheduleId : null;

    /// <summary>
    /// Looks the wage up in the Part's table. Returns false when the Part is not loaded or the
    /// wage is above the top band (the caller then falls back to the formula).
    /// </summary>
    public bool TryGetAmounts(string partCode, decimal wage, out EpfAmounts amounts)
    {
        amounts = new EpfAmounts(0m, 0m);
        if (!_byPart.TryGetValue(partCode, out var entry))
            return false;

        wage = Math.Round(wage, 2, MidpointRounding.AwayFromZero);
        if (wage <= 0m)
            return true;

        // First band whose upper wage is >= the wage (bands are continuous, sorted by upper wage).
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
            return false; // above the top band

        amounts = new EpfAmounts(bands[found].EmployeeAmount, bands[found].EmployerAmount);
        return true;
    }
}

/// <summary>
/// Loads the verified EPF schedules. Register as scoped; the result is cached per date for the
/// lifetime of the instance, so a payroll run does one query instead of one per employee.
/// </summary>
public sealed class EpfScheduleService
{
    private readonly HrmsDbContext _context;
    private readonly Dictionary<DateTime, EpfScheduleSet> _cache = new();

    public EpfScheduleService(HrmsDbContext context) => _context = context;

    /// <summary>
    /// Maps the employee's EPF flags to the Part of the Third Schedule.
    /// CONFIRM this against the schedule text before going live: it assumes
    /// A = citizens/PR under 60, B = non-citizens under 60, C = citizens/PR 60+, D = non-citizens 60+.
    /// Note that Part A also covers non-citizens who elected before 1 Aug 1998 (see your screenshot);
    /// if IsMalaysianOrPr does not capture them, add that flag here.
    /// </summary>
    public static string ResolvePart(bool isMalaysianOrPr, bool age60Above) =>
        (isMalaysianOrPr, age60Above) switch
        {
            (true, false) => "A",
            (false, false) => "B",
            (true, true) => "C",
            (false, true) => "D",
        };

    /// <summary>The latest verified schedule per Part whose effective date is on or before <paramref name="asAt"/>.</summary>
    public async Task<EpfScheduleSet> LoadAsync(DateTime asAt, CancellationToken ct = default)
    {
        var key = asAt.Date;
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        var candidates = await _context
            .EpfSchedules.AsNoTracking()
            .Where(s => s.IsVerified && s.EffectiveFrom <= key)
            .Select(s => new
            {
                s.Id,
                s.PartCode,
                s.EffectiveFrom,
            })
            .ToListAsync(ct);

        var chosen = candidates
            .GroupBy(x => x.PartCode)
            .Select(g =>
                g.OrderByDescending(x => x.EffectiveFrom).ThenByDescending(x => x.Id).First()
            )
            .ToList();

        var ids = chosen.Select(x => x.Id).ToList();
        var bands =
            ids.Count == 0
                ? new List<EpfScheduleBand>()
                : await _context
                    .EpfScheduleBands.AsNoTracking()
                    .Where(b => ids.Contains(b.ScheduleId))
                    .ToListAsync(ct);

        var set = new EpfScheduleSet();
        foreach (var c in chosen)
            set.Add(c.PartCode, c.Id, c.EffectiveFrom, bands.Where(b => b.ScheduleId == c.Id));

        _cache[key] = set;
        return set;
    }
}
