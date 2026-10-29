using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface ILeaveBalanceService
{
    Task EnsureBalancesAsync(long employeeId, int year, CancellationToken ct = default);

    Task EnsureBalancesForActiveEmployeesAsync(
        long companyId,
        int year,
        CancellationToken ct = default
    );
    Task<int> GenerateForCompanyAsync(long companyId, int year, CancellationToken ct = default);
}

public sealed class LeaveBalanceService : ILeaveBalanceService
{
    private readonly HrmsDbContext _context;

    public LeaveBalanceService(HrmsDbContext context)
    {
        _context = context;
    }

    public async Task EnsureBalancesAsync(long employeeId, int year, CancellationToken ct = default)
    {
        var employee = await _context.Employees.FirstOrDefaultAsync(
            e => e.Id == employeeId && e.DeletedAt == null,
            ct
        );

        if (employee == null)
            return;

        // Use the employee's own company.
        var companyId = employee.CompanyId;

        await EnsureEmployeeBalancesAsync(employee.Id, companyId, year, ct);
    }

    public static int CompletedYears(DateOnly start, DateOnly asAt)
    {
        var years = asAt.Year - start.Year;
        if (asAt < start.AddYears(years))
            years--;
        return Math.Max(0, years);
    }

    // Highest tier the employee has reached, otherwise the leave type's default.
    public static decimal EntitlementFor(
        IEnumerable<LeaveEntitlementTier> tiers,
        int defaultDays,
        int yearsOfService
    ) =>
        tiers
            .Where(t => t.MinYearsOfService <= yearsOfService)
            .OrderByDescending(t => t.MinYearsOfService)
            .Select(t => t.Days)
            .DefaultIfEmpty(defaultDays)
            .First();

    // HR's "Generate balances" button. Returns how many balance rows were created.
    public async Task<int> GenerateForCompanyAsync(
        long companyId,
        int year,
        CancellationToken ct = default
    )
    {
        var ids = await _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive)
            .Select(e => (long?)e.Id)
            .ToListAsync(ct);

        var before = await _context.LeaveBalances.CountAsync(
            b => b.Year == year && ids.Contains(b.EmployeeID),
            ct
        );
        await EnsureBalancesForActiveEmployeesAsync(companyId, year, ct);
        var after = await _context.LeaveBalances.CountAsync(
            b => b.Year == year && ids.Contains(b.EmployeeID),
            ct
        );
        return after - before;
    }

    public async Task EnsureBalancesForActiveEmployeesAsync(
        long companyId,
        int year,
        CancellationToken ct = default
    )
    {
        var employeeIds = await _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive)
            .Select(e => e.Id)
            .ToListAsync(ct);

        foreach (var employeeId in employeeIds)
        {
            await EnsureEmployeeBalancesAsync(employeeId, companyId, year, ct);
        }
    }

    private async Task EnsureEmployeeBalancesAsync(
        long employeeId,
        long companyId,
        int year,
        CancellationToken ct
    )
    {
        // Only the employee's own company's leave types get balances.
        var leaveTypes = await _context
            .LeaveTypes.Where(t => t.CompanyId == companyId && t.IsActive)
            .ToListAsync(ct);

        if (leaveTypes.Count == 0)
            return;
        var serviceStart = await _context
            .Employees.AsNoTracking()
            .Where(e => e.Id == employeeId)
            .Select(e => e.ServiceContinuityDate ?? e.DateOfJoining)
            .FirstAsync(ct);
        var years = CompletedYears(serviceStart, new DateOnly(year, 1, 1));

        var typeIds = leaveTypes.Select(t => t.LeaveTypeID).ToList();
        var tiers = await _context
            .LeaveEntitlementTiers.AsNoTracking()
            .Where(t => typeIds.Contains(t.LeaveTypeID))
            .ToListAsync(ct);
        var balances = await _context
            .LeaveBalances.Where(b => b.EmployeeID == employeeId && b.Year == year)
            .ToListAsync(ct);

        var previousBalances = await _context
            .LeaveBalances.Where(b => b.EmployeeID == employeeId && b.Year == year - 1)
            .ToListAsync(ct);

        foreach (var leaveType in leaveTypes)
        {
            var balance = balances.FirstOrDefault(b => b.LeaveTypeID == leaveType.LeaveTypeID);

            // =====================================================
            // BALANCE DOES NOT EXIST
            // =====================================================
            if (balance == null)
            {
                decimal carryForwardDays = 0m;

                if (leaveType.CarryForwardAllowed)
                {
                    var previous = previousBalances.FirstOrDefault(b =>
                        b.LeaveTypeID == leaveType.LeaveTypeID
                    );

                    if (previous != null)
                    {
                        var unusedDays = Math.Max(
                            previous.TotalDays - (previous.UsedDays ?? 0m),
                            0m
                        );

                        carryForwardDays = Math.Min(unusedDays, leaveType.MaxCarryForwardDays);
                    }
                }

                balance = new LeaveBalance
                {
                    EmployeeID = employeeId,
                    LeaveTypeID = leaveType.LeaveTypeID,
                    Year = year,
                    TotalDays =
                        EntitlementFor(
                            tiers.Where(t => t.LeaveTypeID == leaveType.LeaveTypeID),
                            leaveType.DefaultDays,
                            years
                        ) + carryForwardDays,
                    UsedDays = 0m,
                };

                _context.LeaveBalances.Add(balance);

                // Add to local list so this method does not
                // accidentally create another balance for the
                // same leave type during this execution.
                balances.Add(balance);

                continue;
            }

            // =====================================================
            // BALANCE ALREADY EXISTS
            // =====================================================
            //
            // Existing balances should NOT recalculate last year's
            // carry-forward every time this service runs.
            //
            // The carry-forward was already included when the
            // current-year balance was initially created.
            //
            // Here we only make sure the entitlement is not lower
            // than the employee's leave already used.
            // =====================================================

            var usedDays = balance.UsedDays ?? 0m;

            // Unpaid leave may exceed its entitlement (it is never blocked by balance), so its
            // entitlement must not be inflated to match the days taken.
            if (leaveType.IsPaid && balance.TotalDays < usedDays)
            {
                balance.TotalDays = usedDays;
            }
        }

        await SaveChangesSafelyAsync(ct);
    }

    private async Task SaveChangesSafelyAsync(CancellationToken ct)
    {
        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another request may have created the same balance
            // concurrently. Detach newly-added balances so the
            // current DbContext remains usable.

            foreach (
                var entry in _context
                    .ChangeTracker.Entries<LeaveBalance>()
                    .Where(e => e.State == EntityState.Added)
                    .ToList()
            )
            {
                entry.State = EntityState.Detached;
            }
        }
    }
}
