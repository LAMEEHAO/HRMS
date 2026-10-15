using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

public static class PayrollReview
{
    // Until the bank file is generated, disputes are amended inside the same run.
    public static readonly string[] OpenStatuses = ["Calculated", "Validated", "Approved"];
    public static readonly (string Code, string Label)[] Sections =
    [
        ("BASIC", "Basic salary"),
        ("ALLOWANCE", "Allowance"),
        ("OVERTIME", "Overtime"),
        ("BONUS", "Bonus"),
        ("UNPAID_LEAVE", "Unpaid leave"),
        ("EPF", "EPF"),
        ("SOCSO", "SOCSO"),
        ("EIS", "EIS"),
        ("PCB", "PCB / tax"),
        ("OTHER_DED", "Other deductions"),
        ("OTHER", "Other"),
    ];
}

// Approver "check your payroll" reminders: one event per not-yet-reviewed payroll item.
public sealed class PayrollReviewService(HrmsDbContext db, IOptions<NotificationOptions> options)
{
    /// <returns>-1 run unavailable; otherwise the number of employees reminded.</returns>
    public async Task<int> SendRemindersAsync(int runId, CancellationToken ct = default)
    {
        var run = await db
            .PayrollRuns.AsNoTracking()
            .SingleOrDefaultAsync(x => x.PayrollRunID == runId, ct);
        if (run == null || !PayrollReview.OpenStatuses.Contains(run.Status ?? ""))
            return -1;
        var cutoff = DateTimeOffset.UtcNow.AddHours(
            -Math.Clamp(options.Value.ReminderHours, 1, 168)
        );
        var recent = db
            .NotificationEvents.Where(x =>
                x.EntityType == nameof(PayrollItem) && x.State == "REMINDER" && x.CreatedAt > cutoff
            )
            .Select(x => x.EntityId);
        var ids = await db
            .PayrollItems.Where(x =>
                x.PayrollRunId == runId
                && x.EmployeeViewedAt == null
                && !recent.Contains((long)x.Id)
            )
            .Select(x => (long)x.Id)
            .ToListAsync(ct);
        if (ids.Count == 0)
            return 0;
        var now = DateTimeOffset.UtcNow;
        var op = Guid.NewGuid();
        db.NotificationEvents.AddRange(
            ids.Select(id => new NotificationEvent
            {
                OperationId = op,
                EntityType = nameof(PayrollItem),
                EntityId = id,
                State = "REMINDER",
                CreatedAt = now,
                NextAttemptAt = now,
            })
        );
        await db.SaveChangesAsync(ct);
        return ids.Count;
    }
}

// Applies pending carry-overs (and approved claims) to freshly calculated items.
// Idempotent: also re-adds rows already applied to this run, so a refresh/recalculate keeps them.
public sealed class PayrollCarryOverService(HrmsDbContext db)
{
    public async Task ApplyAsync(
        PayrollRun run,
        IEnumerable<PayrollItem> items,
        CancellationToken ct = default
    )
    {
        var list = items.ToList();
        var ids = list.Select(x => x.EmployeeId).ToList();
        var rows = await db
            .PayrollCarryOverItems.Where(x =>
                ids.Contains(x.EmployeeId)
                && (
                    x.Status == "Pending"
                    || (x.Status == "Applied" && x.TargetRunId == run.PayrollRunID)
                )
            )
            .ToListAsync(ct);
        foreach (var item in list)
        {
            var mine = rows.Where(x => x.EmployeeId == item.EmployeeId).ToList();
            if (mine.Count == 0)
                continue;
            var plus = mine.Where(x => x.Amount > 0).Sum(x => x.Amount);
            var minus = -mine.Where(x => x.Amount < 0).Sum(x => x.Amount);
            item.Allowance += plus;
            item.GrossSalary += plus;
            item.OtherDeductions += minus;
            item.TotalDeductions += minus;
            item.NetSalary = item.GrossSalary - item.TotalDeductions;
            foreach (var c in mine.Where(x => x.Status == "Pending"))
            {
                c.Status = "Applied";
                c.TargetRunId = run.PayrollRunID;
                c.AppliedAt = DateTime.Now;
            }
        }
    }
}
