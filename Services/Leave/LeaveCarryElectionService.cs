using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class LeaveCarryElectionService(
    HrmsDbContext db,
    LeaveYearService years,
    ILeaveBalanceService balances,
    IHrmsAuditWriter audit
)
{
    public const string Carry = "Carry";
    public const string Forfeit = "Forfeit";

    public sealed record Card(
        int LeaveTypeId,
        string LeaveType,
        decimal Unused,
        int Cap,
        decimal WouldCarry,
        decimal WouldForfeit,
        string? Choice
    );

    public sealed record Window(
        bool Enabled,
        bool Open,
        int Label,
        int NextLabel,
        DateTime End,
        DateTime OpensOn,
        string DefaultChoice,
        List<Card> Cards
    );

    public async Task<Window> GetAsync(
        long companyId,
        long employeeId,
        bool previewWhenClosed = false,
        CancellationToken ct = default
    )
    {
        var s = await db.Set<FiscalYearSetting>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
        var enabled = s?.CarryElectionEnabled == true;
        var openDays = s?.CarryElectionOpenDays ?? 60;
        var defaultChoice = s?.CarryDefaultChoice ?? Carry;

        var period = await years.GetPeriodAsync(companyId, DateTime.Today, ct);
        var next = await years.GetPeriodAsync(companyId, period.End.AddDays(1), ct);
        var opens = period.End.Date.AddDays(-openDays);
        var open = enabled && DateTime.Today >= opens && DateTime.Today <= period.End.Date;

        var window = new Window(
            enabled,
            open,
            period.Label,
            next.Label,
            period.End,
            opens,
            defaultChoice,
            new List<Card>()
        );
        if (!open && !previewWhenClosed)
            return window;

        var elections = await db.Set<LeaveCarryForwardElection>()
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.EmployeeId == employeeId && e.FromYear == period.Label)
            .ToListAsync(ct);

        foreach (
            var b in (await balances.GetBalancesAsync(employeeId, period.Label, ct)).Where(b =>
                b.LeaveTypeId.HasValue
                && b.LeaveTypeIsActive == true
                && b.IsPaid == true
                && b.CarryForwardAllowed == true
                && (b.MaxCarryForwardDays ?? 0) > 0
                && b.RemainingDays > 0
            )
        )
        {
            var cap = b.MaxCarryForwardDays ?? 0;
            var carry = Math.Min(b.RemainingDays, cap);
            window.Cards.Add(
                new Card(
                    b.LeaveTypeId!.Value,
                    b.LeaveTypeName ?? "",
                    b.RemainingDays,
                    cap,
                    carry,
                    b.RemainingDays - carry,
                    elections.FirstOrDefault(e => e.LeaveTypeId == b.LeaveTypeId)?.Choice
                )
            );
        }
        return window;
    }

    public async Task<(bool Ok, string Message)> ElectAsync(
        long companyId,
        long employeeId,
        long userId,
        int leaveTypeId,
        string? choice,
        CancellationToken ct = default
    )
    {
        if (choice is not (Carry or Forfeit))
            return (false, "Choose whether to carry the days forward or forfeit them.");

        var w = await GetAsync(companyId, employeeId, ct: ct);
        if (!w.Enabled)
            return (false, "Carry-forward choices are not turned on for your company.");
        if (!w.Open)
            return (
                false,
                $"You can choose from {w.OpensOn:dd MMM yyyy} until {w.End:dd MMM yyyy}."
            );

        var card = w.Cards.FirstOrDefault(c => c.LeaveTypeId == leaveTypeId);
        if (card == null)
            return (false, "That leave type has no unused days that can be carried forward.");

        try
        {
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var existing = await db.Set<LeaveCarryForwardElection>()
                    .FirstOrDefaultAsync(
                        e =>
                            e.CompanyId == companyId
                            && e.EmployeeId == employeeId
                            && e.LeaveTypeId == leaveTypeId
                            && e.FromYear == w.Label,
                        ct
                    );
                var before = existing?.Choice;
                var creating = existing == null;
                if (existing == null)
                {
                    existing = new LeaveCarryForwardElection
                    {
                        CompanyId = companyId,
                        EmployeeId = employeeId,
                        LeaveTypeId = leaveTypeId,
                        FromYear = w.Label,
                    };
                    db.Add(existing);
                }
                existing.Choice = choice;
                existing.UnusedDays = card.Unused;
                existing.CapDays = card.Cap;
                existing.ElectedAt = DateTime.UtcNow;
                existing.ElectedBy = userId;

                await db.SaveChangesAsync(ct);

                audit.RecordChanges(
                    "LeaveCarryForwardElection",
                    creating ? AuditAction.Create : AuditAction.Update,
                    existing.Id,
                    $"{card.LeaveType}: chose to {(choice == Carry ? "carry forward" : "forfeit")} unused days from {w.Label}.",
                    "Leave Carry-Forward",
                    new List<AuditChange>
                    {
                        new()
                        {
                            Field = "Choice",
                            OldValue = before,
                            NewValue = choice,
                        },
                        new()
                        {
                            Field = "Unused days",
                            OldValue = null,
                            NewValue = card.Unused,
                        },
                    }
                );
                await db.SaveChangesAsync(ct);

                // If next year's balance already exists (generated early), bring it in line.
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"EXEC dbo.usp_RecalculateCarryForward @Year = {w.NextLabel}, @CompanyId = {companyId}, @EmployeeId = {employeeId}",
                    ct
                );

                await transaction.CommitAsync(ct);
            });
        }
        catch (DbUpdateException)
        {
            return (false, "Your choice could not be saved. Please try again.");
        }

        return (
            true,
            choice == Carry
                ? $"Saved. {card.WouldCarry:0.##} day(s) of {card.LeaveType} will be carried into {w.NextLabel}"
                    + (card.WouldForfeit > 0 ? $" and {card.WouldForfeit:0.##} forfeited." : ".")
                : $"Saved. All {card.Unused:0.##} unused day(s) of {card.LeaveType} will be forfeited at year end."
        );
    }
}
