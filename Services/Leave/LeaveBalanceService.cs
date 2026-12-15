using System.Data;
using System.Data.Common;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface ILeaveBalanceService
{
    Task EnsureBalancesAsync(long employeeId, int year, CancellationToken ct = default);
    Task<int> RecalculateEntitlementsAsync(
        long companyId,
        int year,
        CancellationToken ct = default
    );
    Task EnsureBalancesForActiveEmployeesAsync(
        long companyId,
        int year,
        CancellationToken ct = default
    );

    Task<int> GenerateForCompanyAsync(long companyId, int year, CancellationToken ct = default);

    Task<List<LeaveBalanceRecord>> GetBalancesAsync(
        long employeeId,
        int year,
        CancellationToken ct = default
    );

    Task AdjustBalanceAsync(
        long employeeId,
        int leaveTypeId,
        int year,
        decimal adjustmentDays,
        string adjustedBy,
        string adjustmentRemark,
        CancellationToken ct = default
    );
}

/// <summary>
/// Result returned by dbo.usp_GetLeaveBalances.
/// Keep this separate from the EF LeaveBalance entity because the procedure
/// returns calculated fields and leave-type metadata as well.
/// </summary>
public sealed class LeaveBalanceRecord
{
    public int BalanceId { get; set; }
    public long? EmployeeId { get; set; }
    public int? LeaveTypeId { get; set; }
    public string? LeaveTypeName { get; set; }
    public string? ColorCode { get; set; }
    public bool? IsPaid { get; set; }
    public bool? CarryForwardAllowed { get; set; }
    public int Year { get; set; }
    public decimal TotalDays { get; set; }
    public decimal UsedDays { get; set; }
    public decimal RemainingDays { get; set; }
    public decimal? CarriedForwardDays { get; set; }
    public decimal? ForfeitedDays { get; set; }
    public bool IsManuallyAdjusted { get; set; }
    public string? AdjustedBy { get; set; }
    public DateTime? AdjustedAt { get; set; }
    public string? AdjustmentRemark { get; set; }
    public bool? LeaveTypeIsActive { get; set; }
    public string? AccrualMethod { get; set; }
    public int? MaxCarryForwardDays { get; set; }
    public int? DefaultDays { get; set; }
    public string? ProrationBasis { get; set; }
    public int? ProrationFixedDays { get; set; }
}

public sealed class LeaveBalanceService : ILeaveBalanceService
{
    private readonly HrmsDbContext _context;
    private readonly LeaveYearService _years;

    public LeaveBalanceService(HrmsDbContext context, LeaveYearService years)
    {
        _context = context;
        _years = years;
    }

    public async Task EnsureBalancesAsync(long employeeId, int year, CancellationToken ct = default)
    {
        var companyId = await _context
            .Employees.AsNoTracking()
            .Where(e => e.Id == employeeId)
            .Select(e => (long?)e.CompanyId)
            .FirstOrDefaultAsync(ct);
        var period =
            companyId != null ? await _years.EnsureLabelAsync(companyId.Value, year, ct) : null;

        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            EXEC dbo.usp_EnsureLeaveBalances
                @Year = {year},
                @EmployeeId = {employeeId}
            """,
            ct
        );
        // A balance generated before rollover may have provisional carry-forward.
        // Refresh the current leave year's carry from the prior period's latest balance.
        if (
            companyId is long company
            && period is not null
            && DateTime.Today >= period.Start
            && DateTime.Today <= period.End
        )
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_RecalculateCarryForward @Year = {year}, @CompanyId = {company}, @EmployeeId = {employeeId}",
                ct
            );
    }

    public static int CompletedYears(DateOnly start, DateOnly asAt)
    {
        var years = asAt.Year - start.Year;

        if (asAt < start.AddYears(years))
            years--;

        return Math.Max(0, years);
    }

    // HR's Generate Balances operation. Returns the number of newly created rows.
    public async Task<int> GenerateForCompanyAsync(
        long companyId,
        int year,
        CancellationToken ct = default
    )
    {
        var employeeIds = await _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive)
            .Select(e => (long?)e.Id)
            .ToListAsync(ct);

        if (employeeIds.Count == 0)
            return 0;

        var before = await _context.LeaveBalances.CountAsync(
            b => b.Year == year && employeeIds.Contains(b.EmployeeID),
            ct
        );

        await EnsureBalancesForActiveEmployeesAsync(companyId, year, ct);

        var after = await _context.LeaveBalances.CountAsync(
            b => b.Year == year && employeeIds.Contains(b.EmployeeID),
            ct
        );

        return Math.Max(0, after - before);
    }

    public async Task EnsureBalancesForActiveEmployeesAsync(
        long companyId,
        int year,
        CancellationToken ct = default
    )
    {
        await _years.EnsureLabelAsync(companyId, year, ct);
        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            EXEC dbo.usp_EnsureLeaveBalances
                @Year = {year},
                @CompanyId = {companyId}
            """,
            ct
        );
    }

    public async Task<List<LeaveBalanceRecord>> GetBalancesAsync(
        long employeeId,
        int year,
        CancellationToken ct = default
    )
    {
        var results = new List<LeaveBalanceRecord>();
        var connection = _context.Database.GetDbConnection();
        var closeConnection = connection.State != ConnectionState.Open;

        if (closeConnection)
            await connection.OpenAsync(ct);

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "dbo.usp_GetLeaveBalances";
            command.CommandType = CommandType.StoredProcedure;

            var employeeParameter = command.CreateParameter();
            employeeParameter.ParameterName = "@EmployeeId";
            employeeParameter.DbType = DbType.Int64;
            employeeParameter.Value = employeeId;
            command.Parameters.Add(employeeParameter);

            var yearParameter = command.CreateParameter();
            yearParameter.ParameterName = "@Year";
            yearParameter.DbType = DbType.Int32;
            yearParameter.Value = year;
            command.Parameters.Add(yearParameter);

            await using var reader = await command.ExecuteReaderAsync(ct);

            var balanceId = reader.GetOrdinal("BalanceID");
            var employeeIdColumn = reader.GetOrdinal("EmployeeID");
            var leaveTypeId = reader.GetOrdinal("LeaveTypeID");
            var leaveTypeName = reader.GetOrdinal("LeaveTypeName");
            var colorCode = reader.GetOrdinal("ColorCode");
            var isPaid = reader.GetOrdinal("IsPaid");
            var carryForwardAllowed = reader.GetOrdinal("CarryForwardAllowed");
            var balanceYear = reader.GetOrdinal("Year");
            var totalDays = reader.GetOrdinal("TotalDays");
            var usedDays = reader.GetOrdinal("UsedDays");
            var remainingDays = reader.GetOrdinal("RemainingDays");
            var carriedForwardDays = reader.GetOrdinal("CarriedForwardDays");
            var forfeitedDays = reader.GetOrdinal("ForfeitedDays");
            var isManuallyAdjusted = reader.GetOrdinal("IsManuallyAdjusted");
            var adjustedBy = reader.GetOrdinal("AdjustedBy");
            var adjustedAt = reader.GetOrdinal("AdjustedAt");
            var adjustmentRemark = reader.GetOrdinal("AdjustmentRemark");
            var leaveTypeIsActive = reader.GetOrdinal("LeaveTypeIsActive");
            var accrualMethod = reader.GetOrdinal("AccrualMethod");
            var maxCarryForwardDays = reader.GetOrdinal("MaxCarryForwardDays");
            var defaultDays = reader.GetOrdinal("DefaultDays");
            var prorationBasis = reader.GetOrdinal("ProrationBasis");
            var prorationFixedDays = reader.GetOrdinal("ProrationFixedDays");

            while (await reader.ReadAsync(ct))
            {
                results.Add(
                    new LeaveBalanceRecord
                    {
                        BalanceId = reader.GetInt32(balanceId),
                        EmployeeId = reader.IsDBNull(employeeIdColumn)
                            ? null
                            : reader.GetInt64(employeeIdColumn),
                        LeaveTypeId = reader.IsDBNull(leaveTypeId)
                            ? null
                            : reader.GetInt32(leaveTypeId),
                        LeaveTypeName = reader.IsDBNull(leaveTypeName)
                            ? null
                            : reader.GetString(leaveTypeName),
                        ColorCode = reader.IsDBNull(colorCode) ? null : reader.GetString(colorCode),
                        IsPaid = reader.IsDBNull(isPaid) ? null : reader.GetBoolean(isPaid),
                        CarryForwardAllowed = reader.IsDBNull(carryForwardAllowed)
                            ? null
                            : reader.GetBoolean(carryForwardAllowed),
                        Year = reader.GetInt32(balanceYear),
                        TotalDays = reader.GetDecimal(totalDays),
                        UsedDays = reader.GetDecimal(usedDays),
                        RemainingDays = reader.GetDecimal(remainingDays),
                        CarriedForwardDays = reader.IsDBNull(carriedForwardDays)
                            ? null
                            : reader.GetDecimal(carriedForwardDays),

                        ForfeitedDays = reader.IsDBNull(forfeitedDays)
                            ? null
                            : reader.GetDecimal(forfeitedDays),
                        IsManuallyAdjusted = reader.GetBoolean(isManuallyAdjusted),
                        AdjustedBy = reader.IsDBNull(adjustedBy)
                            ? null
                            : reader.GetString(adjustedBy),
                        AdjustedAt = reader.IsDBNull(adjustedAt)
                            ? null
                            : reader.GetDateTime(adjustedAt),
                        AdjustmentRemark = reader.IsDBNull(adjustmentRemark)
                            ? null
                            : reader.GetString(adjustmentRemark),
                        LeaveTypeIsActive = reader.IsDBNull(leaveTypeIsActive)
                            ? null
                            : reader.GetBoolean(leaveTypeIsActive),

                        AccrualMethod = reader.IsDBNull(accrualMethod)
                            ? null
                            : reader.GetString(accrualMethod),

                        MaxCarryForwardDays = reader.IsDBNull(maxCarryForwardDays)
                            ? null
                            : reader.GetInt32(maxCarryForwardDays),

                        DefaultDays = reader.IsDBNull(defaultDays)
                            ? null
                            : reader.GetInt32(defaultDays),

                        ProrationBasis = reader.IsDBNull(prorationBasis)
                            ? null
                            : reader.GetString(prorationBasis),

                        ProrationFixedDays = reader.IsDBNull(prorationFixedDays)
                            ? null
                            : reader.GetInt32(prorationFixedDays),
                    }
                );
            }
        }
        finally
        {
            if (closeConnection)
                await connection.CloseAsync();
        }

        return results;
    }

    public async Task<int> RecalculateEntitlementsAsync(
        long companyId,
        int year,
        CancellationToken ct = default
    )
    {
        await _years.EnsureLabelAsync(companyId, year, ct);
        var changed = (
            await _context
                .Database.SqlQuery<int>(
                    $"EXEC dbo.usp_RecalculateEntitlements @Year = {year}, @CompanyId = {companyId}"
                )
                .ToListAsync(ct)
        ).Single();

        // This year's unused days feed next year's carry-forward, so refresh it if next year's balances exist.
        var period = await _years.GetByLabelAsync(companyId, year, ct);
        if (period != null)
        {
            var next = await _years.GetPeriodAsync(companyId, period.End.AddDays(1), ct);
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_RecalculateCarryForward @Year = {next.Label}, @CompanyId = {companyId}",
                ct
            );
        }
        return changed;
    }

    public async Task AdjustBalanceAsync(
        long employeeId,
        int leaveTypeId,
        int year,
        decimal adjustmentDays,
        string adjustedBy,
        string adjustmentRemark,
        CancellationToken ct = default
    )
    {
        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            EXEC dbo.usp_AdjustLeaveBalance
                @EmployeeId = {employeeId},
                @LeaveTypeId = {leaveTypeId},
                @Year = {year},
                @AdjustmentDays = {adjustmentDays},
                @AdjustedBy = {adjustedBy},
                @AdjustmentRemark = {adjustmentRemark}
            """,
            ct
        );
    }

    // Most specific wins: a rule naming the grade, then one naming the contract, then the band that starts latest.
    public static LeaveEntitlementRule? MatchRule(
        IEnumerable<LeaveEntitlementRule> rules,
        decimal years,
        string? grade,
        string? employmentType
    ) =>
        rules
            .Where(r =>
                r.IsActive
                && years >= r.MinYearsService
                && (r.MaxYearsService == null || years < r.MaxYearsService)
                && (
                    string.IsNullOrWhiteSpace(r.Grade)
                    || string.Equals(
                        r.Grade.Trim(),
                        grade?.Trim(),
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                && (
                    string.IsNullOrWhiteSpace(r.EmploymentType)
                    || string.Equals(
                        r.EmploymentType.Trim(),
                        employmentType?.Trim(),
                        StringComparison.OrdinalIgnoreCase
                    )
                )
            )
            .OrderByDescending(r => !string.IsNullOrWhiteSpace(r.Grade))
            .ThenByDescending(r => !string.IsNullOrWhiteSpace(r.EmploymentType))
            .ThenByDescending(r => r.MinYearsService)
            .FirstOrDefault();

    public static decimal ProRateEntitlement(
        decimal days,
        DateOnly joined,
        int year,
        string rounding
    ) =>
        ProRateEntitlement(
            days,
            joined,
            new DateOnly(year, 1, 1),
            new DateOnly(year, 12, 31),
            rounding
        );

    public static decimal ProRateEntitlement(
        decimal days,
        DateOnly joined,
        DateOnly yearStart,
        DateOnly yearEnd,
        string rounding
    )
    {
        if (joined <= yearStart || joined > yearEnd)
            return days;

        var remaining = yearEnd.DayNumber - joined.DayNumber + 1;
        var total = yearEnd.DayNumber - yearStart.DayNumber + 1;
        var raw = days * remaining / total;

        return rounding switch
        {
            "Up" => Math.Ceiling(raw),
            "Down" => Math.Floor(raw),
            "Nearest" => Math.Round(raw, 0, MidpointRounding.AwayFromZero),
            _ => Math.Round(raw * 2m, 0, MidpointRounding.AwayFromZero) / 2m,
        };
    }
}
