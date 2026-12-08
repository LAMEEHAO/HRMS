using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

// =====================================================================
// Outcome handlers that plug Leave, Overtime and Bonus into the same multi-level approval engine
// that Claims already uses (see ApprovalFlowService). The engine owns the chain of approvers; each
// handler only knows what must happen to its item when the chain ends:
//
//   * Leave     -> Approved: working days are re-counted from the employee's shift, the paid-leave
//                  balance is checked and consumed. Unpaid leave (LeaveType.IsPaid = false) never
//                  touches a balance - it is deducted by payroll instead.
//   * Overtime  -> Approved: the claim becomes payable and is picked up by the next payroll run.
//
// Handlers must only change tracked entities: the engine saves the decision and the outcome in one
// SaveChanges, so a failed outcome rolls the whole decision back.
// =====================================================================

internal static class ApprovalHandlerSupport
{
    /// <summary>Name stored in the legacy "ApprovedBy" text columns.</summary>
    public static async Task<string> ActorNameAsync(
        HrmsDbContext db,
        long userId,
        CancellationToken ct
    )
    {
        var name = await (
            from user in db.Users.AsNoTracking()
            join employee in db.Employees.AsNoTracking()
                on user.EmployeeId equals (long?)employee.Id
            where user.Id == userId
            select employee.FullName
        ).FirstOrDefaultAsync(ct);
        if (!string.IsNullOrWhiteSpace(name))
            return name;
        return await db
                .Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.Email)
                .FirstOrDefaultAsync(ct)
            ?? $"User {userId}";
    }

    public static string? CleanComment(string? comment) =>
        string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
}

/// <summary>Leave applications. Flows can be narrowed by leave type and by number of days.</summary>
public sealed class LeaveApprovalOutcomeHandler(
    HrmsDbContext db,
    WorkingCalendarService calendar,
    ICurrentCompanyContext companyContext
) : IApprovalOutcomeHandler
{
    public string ProcessCode => ApprovalProcess.Leave;
    public string ProcessName => "Leave";
    public string ValueLabel => "Days";
    public string CategoryLabel => "Leave type";

    /// <summary>The current company's active leave types (they differ per company).</summary>
    public IReadOnlyList<string> Categories
    {
        get
        {
            var companyId = companyContext.CompanyId;
            if (companyId is null)
                return [];
            return db
                .LeaveTypes.AsNoTracking()
                .Where(x => x.CompanyId == companyId.Value && x.IsActive)
                .Select(x => x.Name)
                .Distinct()
                .OrderBy(x => x)
                .ToList();
        }
    }

    public async Task<string?> ApplyAsync(
        ApprovalFlowRequest request,
        bool approved,
        long decidedByUserId,
        string? comment,
        CancellationToken ct
    )
    {
        var application = await db.LeaveApplications.FirstOrDefaultAsync(
            x => x.Id == (int)request.EntityId && x.UserId == request.ApplicantUserId.ToString()
                && (x.CompanyId == null || x.CompanyId == request.CompanyId), ct);
        if (application == null)
            return Loc.T("The leave application no longer exists.");
        if (application.Status != "Pending")
            return Loc.T("This leave application is no longer pending.");

        if (!approved)
        {
            application.Status = "Rejected";
            application.ApproverComment = ApprovalHandlerSupport.CleanComment(comment);
            application.ApprovedAt = DateTime.Now;
            return null;
        }

        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(
            e => e.Id == request.ApplicantEmployeeId && e.CompanyId == request.CompanyId && e.DeletedAt == null, ct);
        return employee == null
            ? Loc.T("Unable to determine the employee for this leave application.")
            : await ApplyApprovedLeaveAsync(db, calendar, new LeaveYearService(db), application, employee, ct);
    }

    internal static async Task<string?> ApplyApprovedLeaveAsync(
        HrmsDbContext db, WorkingCalendarService calendar, LeaveYearService years,
        LeaveApplication application, Employee employee, CancellationToken ct)
    {
        if (await db.LeaveApplications.AnyAsync(other => other.Id != application.Id
            && other.UserId == application.UserId && other.Status == "Approved"
            && (other.CompanyId == null || other.CompanyId == employee.CompanyId)
            && other.FromDate.Date <= application.ToDate.Date && other.ToDate.Date >= application.FromDate.Date, ct))
            return Loc.T("This application overlaps approved leave.");

        var name = application.LeaveType.Trim();
        var leaveType = await db.LeaveTypes.AsNoTracking()
            .Where(t => (t.CompanyId == employee.CompanyId || t.CompanyId == null) && t.Name.Trim() == name)
            .OrderByDescending(t => t.CompanyId == employee.CompanyId).ThenByDescending(t => t.IsActive)
            .FirstOrDefaultAsync(ct);
        var isUnpaid = leaveType != null ? !leaveType.IsPaid : name.Equals("Unpaid Leave", StringComparison.OrdinalIgnoreCase);
        if (!isUnpaid && leaveType == null)
            return Loc.T("The leave type '{0}' no longer exists.", Loc.T(name));

        Dictionary<int, decimal> daysByYear;
        try
        {
            daysByYear = await years.WorkingDaysByYearAsync(calendar, employee.CompanyId, employee.Id,
                application.FromDate, application.ToDate, application.Duration.Equals("Half day", StringComparison.OrdinalIgnoreCase), ct);
        }
        catch (InvalidOperationException ex) { return ex.Message; }

        if (daysByYear.Count == 0)
            return Loc.T("This leave contains no working days for the employee's shift because rest days and public holidays are excluded.");

        if (leaveType != null)
        {
            var labels = daysByYear.Keys.ToArray();
            var balances = await db.LeaveBalances
                .Where(b => b.EmployeeID == employee.Id && b.LeaveTypeID == leaveType.LeaveTypeID && labels.Contains(b.Year))
                .ToDictionaryAsync(b => b.Year, ct);
            if (!isUnpaid)
            {
                foreach (var (year, days) in daysByYear)
                {
                    if (!balances.TryGetValue(year, out var balance))
                        return Loc.T("No {0} leave balance was found for {1} ({2}).", year, application.EmployeeName, Loc.T(name));
                    var remaining = balance.TotalDays - balance.UsedDays;
                    if (days > remaining)
                        return Loc.T("Insufficient {0} balance for leave year {1}. Available: {2} day(s). Requested: {3} day(s).",
                            Loc.T(name), year, remaining, days);
                }
            }
            foreach (var (year, balance) in balances)
                balance.UsedDays += daysByYear[year];
        }

        application.Days = daysByYear.Values.Sum();
        application.Status = "Approved";
        application.ApprovedAt = DateTime.Now;
        return null;
    }
}

/// <summary>Overtime claims. Flows can be narrowed by overtime type and by claim amount.</summary>
public sealed class OvertimeApprovalOutcomeHandler(HrmsDbContext db) : IApprovalOutcomeHandler
{
    public string ProcessCode => ApprovalProcess.Overtime;
    public string ProcessName => "Overtime";
    public string ValueLabel => "Claim amount (RM)";
    public string CategoryLabel => "Overtime type";
    public IReadOnlyList<string> Categories => ["Normal", "Rest Day", "Public Holiday"];

    public async Task<string?> ApplyAsync(
        ApprovalFlowRequest request,
        bool approved,
        long decidedByUserId,
        string? comment,
        CancellationToken ct
    )
    {
        var claim = await db.EmployeeOvertimePay.FirstOrDefaultAsync(
            x => x.EmployeeOvertimeID == (int)request.EntityId,
            ct
        );
        if (claim == null)
            return Loc.T("The overtime claim no longer exists.");
        if (claim.Status != "Pending")
            return Loc.T("This overtime claim is no longer pending.");

        if (!approved)
        {
            claim.Status = "Rejected";
            return null;
        }

        claim.Status = "Approved";
        claim.ApprovedAt = DateTime.UtcNow;
        claim.ApprovedBy = await ApprovalHandlerSupport.ActorNameAsync(db, decidedByUserId, ct);
        return null;
    }
}

/// <summary>Bonuses. Flows can be narrowed by bonus amount (bonus type is free text, so no category).</summary>
public sealed class BonusApprovalOutcomeHandler(HrmsDbContext db) : IApprovalOutcomeHandler
{
    public string ProcessCode => ApprovalProcess.Bonus;
    public string ProcessName => "Bonuses";
    public string ValueLabel => "Bonus amount (RM)";
    public string CategoryLabel => "Bonus type";
    public IReadOnlyList<string> Categories => [];

    public async Task<string?> ApplyAsync(
        ApprovalFlowRequest request,
        bool approved,
        long decidedByUserId,
        string? comment,
        CancellationToken ct
    )
    {
        var bonus = await db.EmployeeBonuses.FirstOrDefaultAsync(x => x.Id == request.EntityId, ct);
        if (bonus == null)
            return Loc.T("The bonus no longer exists.");
        var actor = await ApprovalHandlerSupport.ActorNameAsync(db, decidedByUserId, ct);
        if (approved)
        {
            bonus.ApprovedBy = actor;
            bonus.ApprovedAt = DateTime.UtcNow;
            bonus.RejectedBy = null;
            bonus.RejectedAt = null;
            bonus.RejectionReason = null;
        }
        else
        {
            bonus.RejectedBy = actor;
            bonus.RejectedAt = DateTime.UtcNow;
            bonus.RejectionReason = ApprovalHandlerSupport.CleanComment(comment);
        }
        return null;
    }
}
