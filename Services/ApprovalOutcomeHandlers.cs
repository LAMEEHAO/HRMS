using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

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
            x => x.Id == (int)request.EntityId,
            ct
        );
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

        var employee = await db.Employees.FirstOrDefaultAsync(
            e => e.Id == request.ApplicantEmployeeId,
            ct
        );
        if (employee == null)
            return Loc.T("Unable to determine the employee for this leave application.");

        // Paid or unpaid is decided by the leave type's IsPaid flag (the same flag payroll uses to
        // deduct unpaid leave), not by a type called "Unpaid Leave".
        var types = await db
            .LeaveTypes.AsNoTracking()
            .Where(t => t.CompanyId == employee.CompanyId)
            .ToListAsync(ct);
        bool SameName(LeaveType t) =>
            string.Equals(
                t.Name.Trim(),
                application.LeaveType.Trim(),
                StringComparison.OrdinalIgnoreCase
            );
        var leaveType =
            types.FirstOrDefault(t => t.IsActive && SameName(t)) ?? types.FirstOrDefault(SameName);
        var isUnpaid =
            leaveType != null
                ? !leaveType.IsPaid
                : application.LeaveType.Equals("Unpaid Leave", StringComparison.OrdinalIgnoreCase);

        decimal requestedDays;
        try
        {
            requestedDays = await calendar.CalculateLeaveDaysForEmployeeAsync(
                employee.Id,
                application.FromDate,
                application.ToDate,
                application.Duration.Equals("Half day", StringComparison.OrdinalIgnoreCase),
                ct
            );
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
        if (requestedDays <= 0)
            return Loc.T(
                "This leave contains no working days for the employee's shift because rest days and public holidays are excluded."
            );

        // Refresh the stored days so the balance and payroll use the current shift / calendar.
        application.Days = requestedDays;

        if (!isUnpaid)
        {
            if (leaveType == null)
                return Loc.T(
                    "The leave type '{0}' no longer exists.",
                    Loc.T(application.LeaveType)
                );

            var balance = await db.LeaveBalances.FirstOrDefaultAsync(
                b =>
                    b.EmployeeID == employee.Id
                    && b.LeaveTypeID == leaveType.LeaveTypeID
                    && b.Year == application.FromDate.Year,
                ct
            );
            if (balance == null)
                return Loc.T(
                    "No {0} leave balance was found for {1} ({2}).",
                    application.FromDate.Year,
                    application.EmployeeName,
                    Loc.T(application.LeaveType)
                );

            var remaining = balance.TotalDays - balance.UsedDays;
            if (requestedDays > remaining)
                return Loc.T(
                    "Insufficient {0} balance for {1}. Available: {2} day(s). Requested: {3} day(s).",
                    Loc.T(application.LeaveType),
                    application.EmployeeName,
                    remaining.ToString("0.#"),
                    requestedDays.ToString("0.#")
                );

            balance.UsedDays = balance.UsedDays + requestedDays;
        }
        else if (leaveType != null)
        {
            // Unpaid leave is never blocked by the balance, but it is still counted as used so
            // the Unpaid Leave summary card goes down.
            var unpaidBalance = await db.LeaveBalances.FirstOrDefaultAsync(
                b =>
                    b.EmployeeID == employee.Id
                    && b.LeaveTypeID == leaveType.LeaveTypeID
                    && b.Year == application.FromDate.Year,
                ct
            );
            if (unpaidBalance != null)
                unpaidBalance.UsedDays = unpaidBalance.UsedDays + requestedDays;
        }

        application.Status = "Approved";
        application.ApprovedAt = DateTime.Now;
        return null;
    }
}

/// <summary>Overtime claims. Flows can be narrowed by overtime type and by claim amount.</summary>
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
        if (request.EntityId <= 0 || request.EntityId > int.MaxValue)
            return Loc.T("Invalid overtime claim reference.");

        var claim = await (
            from overtime in db.EmployeeOvertimePay
            join employee in db.Employees on overtime.EmployeeID equals employee.Id
            where
                overtime.EmployeeOvertimeID == (int)request.EntityId
                && employee.CompanyId == request.CompanyId
                && employee.DeletedAt == null
            select overtime
        ).FirstOrDefaultAsync(ct);

        if (claim == null)
            return Loc.T("The overtime claim no longer exists.");

        if (claim.Status != "Pending")
            return Loc.T("This overtime claim is no longer pending.");

        claim.Status = approved ? "Approved" : "Rejected";
        claim.DecidedAt = DateTime.UtcNow;
        claim.DecidedBy = decidedByUserId;
        claim.Comment = ApprovalHandlerSupport.CleanComment(comment);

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
