using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>Year-end carry-over of unused leave into the next leave year. Once only per employee and leave type.</summary>
public sealed class LeaveCarryOverService(HrmsDbContext db, LeaveYearService years)
{
    public sealed record Line(
        long EmployeeId,
        string EmployeeName,
        long LeaveTypeId,
        string LeaveType,
        decimal Closing,
        decimal Carry,
        decimal Lost,
        DateTime? ExpiresOn
    );

    public sealed class Preview
    {
        public int FromLabel { get; set; }
        public int ToLabel { get; set; }
        public List<Line> Lines { get; } = new();
        public List<string> Problems { get; } = new();
        public int AlreadyDone { get; set; }
    }

    // ASSUMPTION: LeaveBalance has Entitled and Used (days). Rename to your columns.
    private static decimal Closing(LeaveBalance b) => b.TotalDays + b.CarriedForwardDays - b.UsedDays;

    public async Task<Preview> PreviewAsync(
        long companyId,
        int fromLabel,
        CancellationToken ct = default
    )
    {
        var p = new Preview { FromLabel = fromLabel };

        var from = await years.GetByLabelAsync(companyId, fromLabel, ct);
        if (from == null)
        {
            p.Problems.Add($"Leave year {fromLabel} does not exist.");
            return p;
        }
        if (DateTime.Today <= from.End)
            p.Problems.Add(
                $"Leave year {fromLabel} ends on {from.End:dd MMM yyyy}. Carry-over can only be run after it ends."
            );

        var next = await years.GetPeriodAsync(companyId, from.End.AddDays(1), ct);
        p.ToLabel = next.Label;

        var types = await db
            .LeaveTypes.AsNoTracking()
            .Where(t => t.CompanyId == companyId && t.CarryForwardAllowed)
            .ToListAsync(ct);
        if (types.Count == 0)
        {
            p.Problems.Add(
                "No leave type has carry-forward switched on. Turn it on for a leave type in Leave Setup."
            );
            return p;
        }
        var typeIds = types.Select(t => t.LeaveTypeID).ToList();

        var rows = await (
            from b in db.Set<LeaveBalance>().AsNoTracking()
            join e in db.Employees.AsNoTracking() on b.EmployeeID equals e.Id
            where
                b.Year == fromLabel
                && e.CompanyId == companyId
                && e.DeletedAt == null
                && e.IsActive
                && typeIds.Contains(b.LeaveTypeID)
            select new { Balance = b, e.FullName }
        ).ToListAsync(ct);

        var done = (
            await db.Set<LeaveCarryOverLog>()
                .AsNoTracking()
                .Where(l =>
                    l.CompanyId == companyId && l.FromLabel == fromLabel && l.Kind == "CarryOver"
                )
                .Select(l => new { l.EmployeeId, l.LeaveTypeId })
                .ToListAsync(ct)
        )
            .Select(d => (d.EmployeeId, d.LeaveTypeId))
            .ToHashSet();

        foreach (var r in rows)
        {
            var b = r.Balance;
            if (done.Contains((b.EmployeeID, (long)b.LeaveTypeID)))
            {
                p.AlreadyDone++;
                continue;
            }

            var closing = Closing(b);
            if (closing <= 0m)
                continue;

            var type = types.First(t => t.LeaveTypeID == b.LeaveTypeID);
            var carry = type.MaxCarryForwardDays is int cap ? Math.Min(closing, cap) : closing;
            DateTime? expires = type.MaxCarryForwardDays is int m and > 0
                ? next.Start.AddMonths(m).AddDays(-1)
                : null;

            p.Lines.Add(
                new Line(
                    b.EmployeeID,
                    r.FullName ?? "",
                    (long)b.LeaveTypeID,
                    type.Name,
                    closing,
                    carry,
                    closing - carry,
                    expires
                )
            );
        }
        return p;
    }

    public async Task<(int Carried, List<string> Problems)> RunAsync(
        long companyId,
        int fromLabel,
        string user,
        CancellationToken ct = default
    )
    {
        var preview = await PreviewAsync(companyId, fromLabel, ct);
        if (preview.Problems.Count > 0)
            return (0, preview.Problems);
        if (preview.Lines.Count == 0)
            return (0, new List<string> { "There is nothing to carry over." });

        var empIds = preview.Lines.Select(l => l.EmployeeId).Distinct().ToList();
        var next = await db.Set<LeaveBalance>()
            .Where(b => b.Year == preview.ToLabel && empIds.Contains(b.EmployeeID))
            .ToListAsync(ct);

        var missing = preview
            .Lines.Where(l =>
                !next.Any(b => b.EmployeeID == l.EmployeeId && (long)b.LeaveTypeID == l.LeaveTypeId)
            )
            .ToList();
        if (missing.Count > 0)
            return (
                0,
                new List<string>
                {
                    $"{missing.Count} balance(s) for {preview.ToLabel} do not exist yet. Generate the {preview.ToLabel} balances in Leave Setup first, then run carry-over.",
                }
            );

        foreach (var l in preview.Lines)
        {
            var target = next.First(b =>
                b.EmployeeID == l.EmployeeId && (long)b.LeaveTypeID == l.LeaveTypeId
            );
            target.CarriedForwardDays = l.Carry; // set, not added, so a rerun cannot double it
            target.CarryForwardExpiresOn = l.ExpiresOn;

            db.Add(
                new LeaveCarryOverLog
                {
                    CompanyId = companyId,
                    EmployeeId = l.EmployeeId,
                    LeaveTypeId = l.LeaveTypeId,
                    FromLabel = fromLabel,
                    ToLabel = preview.ToLabel,
                    Kind = "CarryOver",
                    ClosingDays = l.Closing,
                    CarriedDays = l.Carry,
                    LostDays = l.Lost,
                    ExpiresOn = l.ExpiresOn,
                    RunBy = user,
                }
            );
        }

        await db.SaveChangesAsync(ct);
        return (preview.Lines.Count, new List<string>());
    }
}
