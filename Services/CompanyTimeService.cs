using System.Globalization;
using HrmsLogin.Data;
using HrmsLogin.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

public sealed record TimeZoneOption(string Id, string Label);

public interface ICompanyTimeService
{
    Task<TimeZoneInfo> GetTimeZoneAsync(CancellationToken cancellationToken = default);
    Task<DateTimeOffset> GetNowAsync(CancellationToken cancellationToken = default);
    Task<DateOnly> GetTodayAsync(CancellationToken cancellationToken = default);
    Task<DateOnly> GetTodayForCompanyAsync(long? companyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Resolves business dates from the selected company's configured IANA/Windows time zone.
/// Stored timestamps remain UTC; only date-bound business rules use local company time.
/// </summary>
public sealed class CompanyTimeService(
    HrmsDbContext db,
    ICurrentCompanyContext companyContext,
    IMemoryCache? cache = null,
    ISettingsCacheSignal? settingsCacheSignal = null,
    IOptions<NavigationOptions>? navigationOptions = null) : ICompanyTimeService
{
    public const string DefaultTimeZoneId = "Asia/Kuala_Lumpur";
    public const int MaxTimeZoneIdLength = 100;

    private static readonly (string Id, string CityLabel)[] CuratedDefinitions =
    [
        ("Pacific/Honolulu", "Honolulu, USA"),
        ("America/Los_Angeles", "Los Angeles, USA"),
        ("America/Vancouver", "Vancouver, Canada"),
        ("America/Denver", "Denver, USA"),
        ("America/Chicago", "Chicago, USA"),
        ("America/New_York", "New York, USA"),
        ("America/Toronto", "Toronto, Canada"),
        ("America/Sao_Paulo", "São Paulo, Brazil"),
        ("UTC", "Coordinated Universal Time"),
        ("Europe/London", "London, United Kingdom"),
        ("Europe/Dublin", "Dublin, Ireland"),
        ("Europe/Amsterdam", "Amsterdam, Netherlands"),
        ("Europe/Berlin", "Berlin, Germany"),
        ("Europe/Paris", "Paris, France"),
        ("Europe/Zurich", "Zurich, Switzerland"),
        ("Africa/Cairo", "Cairo, Egypt"),
        ("Africa/Johannesburg", "Johannesburg, South Africa"),
        ("Europe/Athens", "Athens, Greece"),
        ("Asia/Riyadh", "Riyadh, Saudi Arabia"),
        ("Asia/Dubai", "Dubai, UAE"),
        ("Asia/Karachi", "Karachi, Pakistan"),
        ("Asia/Kolkata", "Kolkata / Mumbai, India"),
        ("Asia/Colombo", "Colombo, Sri Lanka"),
        ("Asia/Dhaka", "Dhaka, Bangladesh"),
        ("Asia/Bangkok", "Bangkok, Thailand"),
        ("Asia/Ho_Chi_Minh", "Ho Chi Minh City, Vietnam"),
        ("Asia/Jakarta", "Jakarta, Indonesia — WIB"),
        ("Asia/Kuala_Lumpur", "Kuala Lumpur, Malaysia"),
        ("Asia/Singapore", "Singapore"),
        ("Asia/Brunei", "Bandar Seri Begawan, Brunei"),
        ("Asia/Makassar", "Makassar, Indonesia — WITA"),
        ("Asia/Manila", "Manila, Philippines"),
        ("Asia/Hong_Kong", "Hong Kong"),
        ("Asia/Shanghai", "Beijing / Shanghai, China"),
        ("Asia/Taipei", "Taipei, Taiwan"),
        ("Australia/Perth", "Perth, Australia"),
        ("Asia/Jayapura", "Jayapura, Indonesia — WIT"),
        ("Asia/Seoul", "Seoul, South Korea"),
        ("Asia/Tokyo", "Tokyo, Japan"),
        ("Australia/Adelaide", "Adelaide, Australia"),
        ("Australia/Sydney", "Sydney, Australia"),
        ("Pacific/Auckland", "Auckland, New Zealand")
    ];

    private sealed record CuratedEntry(TimeZoneOption Option, TimeSpan BaseUtcOffset);

    private static readonly Lazy<IReadOnlyList<CuratedEntry>> CuratedEntries = new(BuildCuratedEntries);
    private static readonly Lazy<IReadOnlyDictionary<string, TimeZoneOption>> CuratedById = new(() =>
        CuratedEntries.Value.ToDictionary(entry => entry.Option.Id, entry => entry.Option, StringComparer.OrdinalIgnoreCase));

    private readonly Dictionary<long, TimeZoneInfo> _companyZones = [];

    public Task<TimeZoneInfo> GetTimeZoneAsync(CancellationToken cancellationToken = default) =>
        GetTimeZoneForCompanyAsync(companyContext.CompanyId, cancellationToken);

    public async Task<DateTimeOffset> GetNowAsync(CancellationToken cancellationToken = default)
    {
        var zone = await GetTimeZoneAsync(cancellationToken);
        return TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone);
    }

    public async Task<DateOnly> GetTodayAsync(CancellationToken cancellationToken = default) =>
        DateOnly.FromDateTime((await GetNowAsync(cancellationToken)).DateTime);

    public async Task<DateOnly> GetTodayForCompanyAsync(long? companyId, CancellationToken cancellationToken = default)
    {
        var zone = await GetTimeZoneForCompanyAsync(companyId, cancellationToken);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
    }

    private async Task<TimeZoneInfo> GetTimeZoneForCompanyAsync(long? companyId, CancellationToken cancellationToken)
    {
        if (!companyId.HasValue) return Resolve(DefaultTimeZoneId);
        if (_companyZones.TryGetValue(companyId.Value, out var cached)) return cached;

        var cacheSeconds = navigationOptions?.Value.CacheSeconds ?? 60;
        var cacheKey = cache is not null && cacheSeconds > 0
            ? $"hrms:company-tz:v{settingsCacheSignal?.Version ?? 0}:{companyId.Value.ToString(CultureInfo.InvariantCulture)}"
            : null;
        if (cacheKey is not null && cache!.TryGetValue(cacheKey, out TimeZoneInfo? memCached) && memCached is not null)
        {
            _companyZones[companyId.Value] = memCached;
            return memCached;
        }

        var configured = await db.Companies.AsNoTracking()
            .Where(value => value.Id == companyId.Value && value.DeletedAt == null)
            .Select(value => value.Timezone)
            .SingleOrDefaultAsync(cancellationToken);
        var resolved = Resolve(configured);
        _companyZones[companyId.Value] = resolved;
        if (cacheKey is not null)
        {
            cache!.Set(cacheKey, resolved, TimeSpan.FromSeconds(Math.Clamp(cacheSeconds, 1, 300)));
        }
        return resolved;
    }

    public static TimeZoneInfo Resolve(string? timeZoneId) =>
        TryFindZone(string.IsNullOrWhiteSpace(timeZoneId) ? DefaultTimeZoneId : timeZoneId, out var zone)
            ? zone
            : TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZoneId);

    public static string FormatOffset(TimeSpan offset)
    {
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        return $"UTC{sign}{abs.Hours:00}:{abs.Minutes:00}";
    }

    public static bool IsValidTimeZoneId(string? timeZoneId) => TryFindZone(timeZoneId, out _);

    public static string NormalizeTimeZoneId(string timeZoneId)
    {
        var trimmed = timeZoneId.Trim();
        return CuratedById.Value.TryGetValue(trimmed, out var option) ? option.Id : trimmed;
    }

    public static string FormatDisplayLabel(string? timeZoneId)
    {
        var candidate = string.IsNullOrWhiteSpace(timeZoneId) ? DefaultTimeZoneId : timeZoneId.Trim();
        if (CuratedById.Value.TryGetValue(candidate, out var curated))
        {
            return curated.Label;
        }
        if (TryFindZone(candidate, out var zone))
        {
            return $"({FormatOffset(zone.BaseUtcOffset)}) {candidate}";
        }
        return CuratedById.Value.TryGetValue(DefaultTimeZoneId, out var fallback)
            ? fallback.Label
            : $"({FormatOffset(TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZoneId).BaseUtcOffset)}) {DefaultTimeZoneId}";
    }

    public static IReadOnlyList<TimeZoneOption> GetSelectableOptions(string? currentTimeZoneId = null)
    {
        var entries = CuratedEntries.Value;
        var trimmed = currentTimeZoneId?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || CuratedById.Value.ContainsKey(trimmed)
            || !TryFindZone(trimmed, out var customZone))
        {
            return entries.Select(entry => entry.Option).ToArray();
        }

        var custom = new CuratedEntry(
            new TimeZoneOption(trimmed, FormatDisplayLabel(trimmed)),
            customZone.BaseUtcOffset);
        return entries
            .Append(custom)
            .OrderBy(entry => entry.BaseUtcOffset)
            .ThenBy(entry => string.Equals(entry.Option.Id, DefaultTimeZoneId, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(entry => entry.Option.Id, StringComparer.Ordinal)
            .Select(entry => entry.Option)
            .ToArray();
    }

    private static IReadOnlyList<CuratedEntry> BuildCuratedEntries()
    {
        var list = new List<CuratedEntry>(CuratedDefinitions.Length);
        foreach (var (id, cityLabel) in CuratedDefinitions)
        {
            if (!TryFindZone(id, out var zone)) continue;
            list.Add(new CuratedEntry(
                new TimeZoneOption(id, $"({FormatOffset(zone.BaseUtcOffset)}) {id} — {cityLabel}"),
                zone.BaseUtcOffset));
        }
        return list
            .OrderBy(entry => entry.BaseUtcOffset)
            .ThenBy(entry => string.Equals(entry.Option.Id, DefaultTimeZoneId, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(entry => entry.Option.Id, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool TryFindZone(string? timeZoneId, out TimeZoneInfo zone)
    {
        zone = TimeZoneInfo.Utc;
        if (string.IsNullOrWhiteSpace(timeZoneId)) return false;
        var trimmed = timeZoneId.Trim();
        if (trimmed.Length > MaxTimeZoneIdLength) return false;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(trimmed);
            return true;
        }
        catch (TimeZoneNotFoundException) { return false; }
        catch (InvalidTimeZoneException) { return false; }
    }
}
