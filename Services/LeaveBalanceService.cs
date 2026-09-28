using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface ILeaveBalanceService
{
    Task EnsureBalancesAsync(long employeeId, int year, CancellationToken ct = default);
}

public sealed class LeaveBalanceService : ILeaveBalanceService
{
    private readonly HrmsDbContext _context;
    public LeaveBalanceService(HrmsDbContext context) => _context = context;

    public async Task EnsureBalancesAsync(long employeeId, int year, CancellationToken ct = default)
    {
        var types = await _context.LeaveTypes.Where(t => t.IsActive).ToListAsync(ct);

        var existing = await _context.LeaveBalances
            .Where(b => b.EmployeeID == employeeId && b.Year == year && b.LeaveTypeID != null)
            .Select(b => b.LeaveTypeID!.Value)
            .ToListAsync(ct);

        var missing = types.Where(t => !existing.Contains(t.LeaveTypeID)).ToList();
        if (missing.Count == 0) return;

        var previous = await _context.LeaveBalances
            .Where(b => b.EmployeeID == employeeId && b.Year == year - 1)
            .ToListAsync(ct);

        foreach (var type in missing)
        {
            decimal carried = 0m;

            if (type.CarryForwardAllowed)
            {
                var prev = previous.FirstOrDefault(p => p.LeaveTypeID == type.LeaveTypeID);
                if (prev != null)
                {
                    var unused = Math.Max(prev.TotalDays - (prev.UsedDays ?? 0m), 0m);
                    carried = Math.Min(unused, type.MaxCarryForwardDays);
                }
            }

            _context.LeaveBalances.Add(new LeaveBalance
            {
                EmployeeID = employeeId,
                LeaveTypeID = type.LeaveTypeID,
                Year = year,
                TotalDays = type.DefaultDays + carried,
                UsedDays = 0m
            });
        }

        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another request created the same rows first (unique index protects us).
            foreach (var e in _context.ChangeTracker.Entries<LeaveBalance>()
                         .Where(e => e.State == EntityState.Added).ToList())
                e.State = EntityState.Detached;
        }
    }
}