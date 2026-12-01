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

    /// <summary>Sections that are deductions on the payslip. Everything else is pay.</summary>
    public static readonly string[] DeductionSections =
    [
        "UNPAID_LEAVE",
        "EPF",
        "SOCSO",
        "EIS",
        "PCB",
        "OTHER_DED",
    ];

    public static string LabelFor(string? code) =>
        Sections
            .FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase))
            .Label
        ?? code
        ?? "";

    /// <summary>A section code, whether it was stored as a code ("OTHER_DED") or as its label.</summary>
    public static string NormalizeSection(string? section)
    {
        var text = (section ?? "").Trim();
        foreach (var (code, label) in Sections)
            if (
                string.Equals(code, text, StringComparison.OrdinalIgnoreCase)
                || string.Equals(label, text, StringComparison.OrdinalIgnoreCase)
            )
                return code;
        return text.ToUpperInvariant();
    }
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
        var runPeriod = run.PayPeriod;
        var rows = await db
            .PayrollCarryOverItems.Where(x =>
                ids.Contains(x.EmployeeId)
                && (
                    (
                        x.Status == "Pending"
                        && (
                            x.SourceRunId == null
                            || (
                                x.SourceRunId != run.PayrollRunID
                                && db.PayrollRuns.Any(s =>
                                    s.PayrollRunID == x.SourceRunId
                                    && string.Compare(s.PayPeriod, runPeriod) < 0
                                )
                            )
                        )
                    ) || (x.Status == "Applied" && x.TargetRunId == run.PayrollRunID)
                )
            )
            .ToListAsync(ct);
        foreach (var item in list)
        {
            var mine = rows.Where(x => x.EmployeeId == item.EmployeeId).ToList();
            if (mine.Count == 0)
                continue;
            foreach (var row in mine)
                Apply(item, row);
            item.NetSalary = item.GrossSalary - item.TotalDeductions;
            foreach (var c in mine.Where(x => x.Status == "Pending"))
            {
                c.Status = "Applied";
                c.TargetRunId = run.PayrollRunID;
                c.AppliedAt = DateTime.Now;
            }
        }
    }

    // The amount is signed from the employee's side: positive = the employee is owed it, negative =
    // the employee owes it back. It lands on the line the problem was reported on, so the payslip
    // shows the correction where the employee expects it:
    //   * pay lines (overtime, bonus, everything else)  + adds to that line; - is recovered as a deduction
    //   * deduction lines (EPF, SOCSO, EIS, PCB, unpaid leave, other)  + refunds that deduction
    //     (anything above what was deducted becomes pay); - increases it
    private static void Apply(PayrollItem item, PayrollCarryOverItem row)
    {
        var amount = row.Amount;
        var section = PayrollReview.NormalizeSection(row.Section);

        if (PayrollReview.DeductionSections.Contains(section))
        {
            var current = section switch
            {
                "UNPAID_LEAVE" => item.UnpaidLeaveDeduction,
                "EPF" => item.EpfEmployee,
                "SOCSO" => item.SocsoEmployee,
                "EIS" => item.EisEmployee,
                "PCB" => item.Pcb,
                _ => item.OtherDeductions,
            };
            // Positive refunds up to what was deducted; negative adds to it.
            var change = amount >= 0 ? -Math.Min(amount, current) : -amount;
            switch (section)
            {
                case "UNPAID_LEAVE":
                    item.UnpaidLeaveDeduction += change;
                    break;
                case "EPF":
                    item.EpfEmployee += change;
                    break;
                case "SOCSO":
                    item.SocsoEmployee += change;
                    break;
                case "EIS":
                    item.EisEmployee += change;
                    break;
                case "PCB":
                    item.Pcb += change;
                    break;
                default:
                    item.OtherDeductions += change;
                    break;
            }
            item.TotalDeductions += change;

            var overflow = amount > current ? amount - current : 0m; // refund larger than the deduction
            if (overflow > 0)
            {
                item.Allowance += overflow;
                item.GrossSalary += overflow;
            }
            return;
        }

        if (amount >= 0)
        {
            switch (section)
            {
                case "OVERTIME":
                    item.Overtime += amount;
                    break;
                case "BONUS":
                    item.Bonus += amount;
                    break;
                default:
                    item.Allowance += amount;
                    break; // BASIC, ALLOWANCE, OTHER, claims
            }
            item.GrossSalary += amount;
        }
        else
        {
            item.OtherDeductions += -amount;
            item.TotalDeductions += -amount;
        }
    }
}
