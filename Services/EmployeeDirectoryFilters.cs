using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>Read-only directory organisation, applied after company/team authorization.</summary>
public static class EmployeeDirectoryFilters
{
    private static readonly string[] EndedStatuses = ["RESIGNED", "TERMINATED", "ENDED", "RETIRED", "DECEASED", "INACTIVE"];

    public static string NormalizeView(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "all" => "all", "former" => "former", "new-joiners" => "new-joiners", _ => "current"
    };

    public static string NormalizeLogin(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "with-account" => "with-account", "no-account" => "no-account", "disabled" => "disabled", "archived" => "archived", _ => "all"
    };

    public static IQueryable<Employee> ApplyView(IQueryable<Employee> query, string? view, DateOnly? today = null)
    {
        var end = today ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var start = end.AddDays(-30);
        return NormalizeView(view) switch
    {
        "new-joiners" => query.Where(e => e.DateOfJoining >= start && e.DateOfJoining <= end),
        "current" => query.Where(e => e.IsActive && (e.EmploymentStatus == null || !EndedStatuses.Contains(e.EmploymentStatus.ValueCode))),
        "former" => query.Where(e => !e.IsActive || (e.EmploymentStatus != null && EndedStatuses.Contains(e.EmploymentStatus.ValueCode))),
        _ => query
        };
    }

    internal sealed record DirectoryCounts(int Total, int Current, int Active, int NewJoiners);

    internal static async Task<DirectoryCounts> CountViewsAsync(
        IQueryable<Employee> query, DateOnly today, CancellationToken ct)
    {
        var start = today.AddDays(-30);
        var counts = await query.GroupBy(_ => 1)
            .Select(group => new DirectoryCounts(
                group.Count(),
                group.Count(e => e.IsActive && (e.EmploymentStatus == null || !EndedStatuses.Contains(e.EmploymentStatus.ValueCode))),
                group.Count(e => e.IsActive),
                group.Count(e => e.DateOfJoining >= start && e.DateOfJoining <= today)))
            .SingleOrDefaultAsync(ct);
        return counts ?? new(0, 0, 0, 0);
    }

    public static IQueryable<Employee> ApplyLogin(IQueryable<Employee> query, IQueryable<UserAccount> users, string? login) => NormalizeLogin(login) switch
    {
        "with-account" => query.Where(e => users.Any(u => u.EmployeeId == e.Id && u.DeletedAt == null)),
        "no-account" => query.Where(e => !users.Any(u => u.EmployeeId == e.Id)),
        "archived" => query.Where(e => users.Any(u => u.EmployeeId == e.Id && u.DeletedAt != null)
            && !users.Any(u => u.EmployeeId == e.Id && u.DeletedAt == null)),
        // Use the same preferred account as the profile card: active first, then ID.
        "disabled" => query.Where(e => users.Where(u => u.EmployeeId == e.Id && u.DeletedAt == null)
            .OrderByDescending(u => u.IsActive).ThenBy(u => u.Id).Select(u => (bool?)(!u.IsActive || u.LockedAt != null)).FirstOrDefault() == true),
        _ => query
    };
}
