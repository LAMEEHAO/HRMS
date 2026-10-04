using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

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
public sealed class CompanyTimeService(HrmsDbContext db, ICurrentCompanyContext companyContext) : ICompanyTimeService
{
    public const string DefaultTimeZoneId = "Asia/Kuala_Lumpur";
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

        var configured = await db.Companies.AsNoTracking()
            .Where(value => value.Id == companyId.Value && value.DeletedAt == null)
            .Select(value => value.Timezone)
            .SingleOrDefaultAsync(cancellationToken);
        var resolved = Resolve(configured);
        _companyZones[companyId.Value] = resolved;
        return resolved;
    }

    public static TimeZoneInfo Resolve(string? timeZoneId)
    {
        var candidate = string.IsNullOrWhiteSpace(timeZoneId) ? DefaultTimeZoneId : timeZoneId.Trim();
        try { return TimeZoneInfo.FindSystemTimeZoneById(candidate); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZoneId); }
        catch (InvalidTimeZoneException) { return TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZoneId); }
    }
}
