using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// Plugs one business process (claims, ...) into the multi-level approval engine. The engine owns
/// the approval chain; the handler only knows what the process looks like and what happens to the
/// item when the chain ends.
/// </summary>
public interface IApprovalOutcomeHandler
{
    string ProcessCode { get; }
    string ProcessName { get; }

    /// <summary>What the flow's From / Up to limits measure, e.g. "Amount (RM)".</summary>
    string ValueLabel { get; }

    /// <summary>What a flow can be narrowed to, e.g. "Claim type".</summary>
    string CategoryLabel { get; }

    IReadOnlyList<string> Categories { get; }

    /// <summary>
    /// Applies the final outcome to the item. Must only change tracked entities (the engine saves
    /// everything in one go). Returns an error message to stop the decision, or null.
    /// </summary>
    Task<string?> ApplyAsync(
        ApprovalFlowRequest request,
        bool approved,
        long decidedByUserId,
        string? comment,
        CancellationToken ct
    );
}

/// <summary>Claims: the claim becomes Approved / Rejected only when the whole chain has decided.</summary>
public sealed class ClaimApprovalOutcomeHandler(HrmsDbContext db) : IApprovalOutcomeHandler
{
    public string ProcessCode => ApprovalProcess.Claim;
    public string ProcessName => "Claims";
    public string ValueLabel => "Amount (RM)";
    public string CategoryLabel => "Claim type";
    public IReadOnlyList<string> Categories => HrmsLogin.Pages.Payroll.MyClaimsModel.Types;

    public async Task<string?> ApplyAsync(
        ApprovalFlowRequest request,
        bool approved,
        long decidedByUserId,
        string? comment,
        CancellationToken ct
    )
    {
        var claim = await db.ClaimApplications.FirstOrDefaultAsync(
            x => x.Id == (int)request.EntityId,
            ct
        );
        if (claim == null)
            return Loc.T("The claim no longer exists.");
        if (claim.Status != "Pending")
            return Loc.T("This claim is no longer pending.");

        claim.Status = approved ? "Approved" : "Rejected";
        claim.DecidedAt = DateTime.Now;
        claim.DecidedBy = decidedByUserId;
        claim.ApproverComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

        // Same payroll hand-over as the single-step Claims Approval page.
        if (approved)
            db.PayrollCarryOverItems.Add(
                new PayrollCarryOverItem
                {
                    EmployeeId = claim.EmployeeId,
                    ClaimId = claim.Id,
                    Section = "Claim",
                    Amount = claim.Amount,
                    Description = $"Approved claim #{claim.Id} ({claim.ClaimType})",
                    CreatedBy = decidedByUserId.ToString(),
                    CreatedAt = DateTime.Now,
                }
            );
        return null;
    }
}

public sealed class LeaveCancellationOutcomeHandler(HrmsDbContext db, LeaveYearService years)
    : IApprovalOutcomeHandler
{
    public string ProcessCode => ApprovalProcess.LeaveCancellation;
    public string ProcessName => "Leave cancellation";
    public string ValueLabel => "Days";
    public string CategoryLabel => "Leave type";
    public IReadOnlyList<string> Categories => Array.Empty<string>();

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
        if (application.Status != "Approved")
            return Loc.T("This leave is no longer approved.");
        if (!approved)
            return null; // stays approved

        var employee = await db.Employees.FirstOrDefaultAsync(
            e => e.Id == request.ApplicantEmployeeId,
            ct
        );
        if (employee == null)
            return Loc.T("The employee no longer exists.");

        var error = await LeaveRequestBalances.RestoreAsync(db, years, application, employee, ct);
        if (error != null)
            return error;

        application.Status = "Cancelled";
        return null;
    }
}

public sealed record ApprovalStartInput(
    long CompanyId,
    string ProcessCode,
    long EntityId,
    long ApplicantUserId,
    long ApplicantEmployeeId,
    string? Category,
    decimal Value,
    string Summary,
    long? ForcedApproverUserId = null
);

public sealed record ApprovalResult(bool Success, string Message, string? FinalStatus = null);

/// <summary>Who is deciding: their user, employee and the roles they hold today.</summary>
public sealed record ApproverContext(
    long UserId,
    long? EmployeeId,
    HashSet<string> RoleCodes,
    HashSet<long>? BackupForUserIds = null
);

public sealed class ApprovalInboxItem
{
    public ApprovalFlowRequest Request { get; set; } = null!;
    public ApprovalFlowRequestStep Step { get; set; } = null!;
    public List<ApprovalFlowRequestStep> Steps { get; set; } = new();
    public string ApplicantName { get; set; } = string.Empty;
}

public sealed class ApprovalHistoryItem
{
    public ApprovalFlowRequest Request { get; set; } = null!;
    public ApprovalFlowRequestStep Step { get; set; } = null!;
    public string ApplicantName { get; set; } = string.Empty;
}

/// <summary>
/// Multi-level approval engine. A company defines flows (see <see cref="ApprovalFlow"/>); when a
/// request is submitted it is matched to a flow and each level then has to approve, one after the
/// other. Any rejection ends the request. Only when the last level approves is the item approved.
// A request that matches no approval flow gets a default one-level approval by the fallback
// role (HR Manager), so it is always decided through the approval engine.
/// </summary>
public sealed class ApprovalFlowService
{
    /// <summary>Takes over a level whose configured approver cannot be used.</summary>
    public const string FallbackRoleCode = "HR_MANAGER";

    private readonly HrmsDbContext _db;
    private readonly IReadOnlyList<IApprovalOutcomeHandler> _handlers;
    private readonly IHrmsAuditWriter _audit;
    private readonly ApprovalNotifier _notifier;

    public ApprovalFlowService(
        HrmsDbContext db,
        IEnumerable<IApprovalOutcomeHandler> handlers,
        IHrmsAuditWriter audit,
        ApprovalNotifier notifier
    )
    {
        _db = db;
        _handlers = handlers.ToList();
        _audit = audit;
        _notifier = notifier;
    }

    public IReadOnlyList<IApprovalOutcomeHandler> Processes => _handlers;

    public IApprovalOutcomeHandler? HandlerFor(string? processCode) =>
        _handlers.FirstOrDefault(x =>
            string.Equals(x.ProcessCode, processCode, StringComparison.OrdinalIgnoreCase)
        );

    // =========================================================
    // MATCHING A REQUEST TO A FLOW
    // =========================================================

    public static bool Matches(ApprovalFlow flow, string? category, decimal value) =>
        (
            flow.Category == null
            || string.Equals(flow.Category, category, StringComparison.OrdinalIgnoreCase)
        )
        && (!flow.MinValue.HasValue || value >= flow.MinValue.Value)
        && (!flow.MaxValue.HasValue || value < flow.MaxValue.Value);

    /// <summary>The flow that applies: a category-specific flow beats a general one, then the highest lower limit wins.</summary>
    public static ApprovalFlow? PickFlow(
        IEnumerable<ApprovalFlow> flows,
        string? category,
        decimal value
    ) =>
        flows
            .Where(f => f.IsActive && f.Levels.Count > 0 && Matches(f, category, value))
            .OrderByDescending(f => f.Category != null)
            .ThenByDescending(f => f.MinValue ?? decimal.MinValue)
            .ThenBy(f => f.Id)
            .FirstOrDefault();

    /// <summary>True when two flows of the same process and category cover some value in common.</summary>
    public static bool RangesOverlap(ApprovalFlow a, ApprovalFlow b)
    {
        var aMin = a.MinValue ?? decimal.MinValue;
        var bMin = b.MinValue ?? decimal.MinValue;
        var aMax = a.MaxValue ?? decimal.MaxValue;
        var bMax = b.MaxValue ?? decimal.MaxValue;
        return aMin < bMax && bMin < aMax; // upper limits are exclusive, so touching ranges do not overlap
    }

    public async Task<ApprovalFlow?> FindFlowAsync(
        long companyId,
        string processCode,
        string? category,
        decimal value,
        CancellationToken ct = default
    )
    {
        var flows = await _db
            .ApprovalFlows.AsNoTracking()
            .Include(x => x.Levels)
            .Where(x => x.CompanyId == companyId && x.ProcessCode == processCode && x.IsActive)
            .ToListAsync(ct);
        return PickFlow(flows, category, value);
    }

    // =========================================================
    // STARTING A REQUEST
    // =========================================================

    /// <summary>
    /// Starts the approval chain for a submitted item. When no flow matches, a default one-level chain
    /// goes to the company's fallback role (HR_MANAGER, or SYSTEM_DEVELOPER when nobody holds HR_MANAGER) and the request
    /// has FlowId = null. Always returns a request. Adds it to the context; the caller saves.
    /// </summary>
    public async Task<ApprovalFlowRequest?> StartAsync(
        ApprovalStartInput input,
        CancellationToken ct = default
    )
    {
        var flow = await FindFlowAsync(
            input.CompanyId,
            input.ProcessCode,
            input.Category,
            input.Value,
            ct
        );

        (long UserId, string Name)? forced = null;
        if (input.ForcedApproverUserId is long forcedId && forcedId != input.ApplicantUserId)
        {
            forced = await ActiveUserAsync(forcedId, ct);
            flow = null; // configured flows are ignored: this level is always that one person
        }

        var applicant = await _db
            .Employees.AsNoTracking()
            .Where(e => e.Id == input.ApplicantEmployeeId && e.CompanyId == input.CompanyId)
            .Select(e => new { e.DepartmentId, e.SuperiorId })
            .FirstOrDefaultAsync(ct);
        long? departmentHead =
            applicant == null
                ? null
                : await _db
                    .Departments.AsNoTracking()
                    .Where(d => d.Id == applicant.DepartmentId)
                    .Select(d => d.DepartmentHeadId)
                    .FirstOrDefaultAsync(ct);

        var roleNames = await _db
            .Roles.AsNoTracking()
            .Where(r => r.IsActive && r.DeletedAt == null)
            .ToDictionaryAsync(
                r => r.RoleCode,
                r => r.RoleName,
                StringComparer.OrdinalIgnoreCase,
                ct
            );
        string RoleName(string code) => roleNames.TryGetValue(code, out var n) ? n : code;
        // Fallback order: HR Manager, then System Developer if nobody holds HR Manager.
        var fallbackRoleCode = FallbackRoleCode;
        if (
            !await RoleHasHolderAsync(input.CompanyId, FallbackRoleCode, input.ApplicantUserId, ct)
            && await RoleHasHolderAsync(
                input.CompanyId,
                "SYSTEM_DEVELOPER",
                input.ApplicantUserId,
                ct
            )
        )
            fallbackRoleCode = "SYSTEM_DEVELOPER";

        var isDefault = flow == null;
        flow ??= new ApprovalFlow
        {
            Id = 0,
            Name = "Default approval",
            Levels = new List<ApprovalFlowLevel>
            {
                new()
                {
                    LevelOrder = 1,
                    LevelName = RoleName(fallbackRoleCode),
                    ApproverType = ApprovalApproverType.Role,
                    RoleCode = fallbackRoleCode,
                },
            },
        };

        var levels = flow.Levels.OrderBy(l => l.LevelOrder).ToList();
        var request = new ApprovalFlowRequest
        {
            CompanyId = input.CompanyId,
            FlowId = isDefault ? null : flow.Id,
            FlowName = flow.Name,
            ProcessCode = input.ProcessCode,
            EntityId = input.EntityId,
            ApplicantUserId = input.ApplicantUserId,
            ApplicantEmployeeId = input.ApplicantEmployeeId,
            Summary = Truncate(input.Summary, 300),
            RequestValue = input.Value,
            Status = ApprovalStatuses.Pending,
            CurrentLevel = 1,
            TotalLevels = levels.Count,
            SubmittedAt = DateTime.UtcNow,
        };

        var assignedSoFar = new HashSet<long>();

        for (var i = 0; i < levels.Count; i++)
        {
            var level = levels[i];
            var step = new ApprovalFlowRequestStep
            {
                LevelOrder = i + 1,
                LevelName = level.LevelName,
                ApproverType = level.ApproverType,
                Status = i == 0 ? ApprovalStatuses.Pending : ApprovalStatuses.Waiting,
            };

            if (forced is { } f)
            {
                step.AssignedUserId = f.UserId;
                step.AssignedLabel = f.Name;
                request.Steps.Add(step);
                continue;
            }

            if (level.ApproverType == ApprovalApproverType.Role)
            {
                var code = level.RoleCode ?? "";
                if (
                    isDefault
                    || await RoleHasHolderAsync(input.CompanyId, code, input.ApplicantUserId, ct)
                )
                {
                    step.RoleCode = code;
                    step.AssignedLabel = RoleName(code);
                    step.IsFallback = isDefault;
                }
                else
                {
                    // Nobody holds the required role: the fallback role takes the level.
                    step.IsFallback = true;
                    step.RoleCode = fallbackRoleCode;
                    step.AssignedLabel =
                        input.ForcedApproverUserId != null
                            ? $"{RoleName(code)} (original approver unavailable)"
                            : RoleName(code);
                }
            }
            else
            {
                long? approverEmployee = level.ApproverType switch
                {
                    ApprovalApproverType.DepartmentHead => departmentHead,
                    ApprovalApproverType.Supervisor => applicant?.SuperiorId,
                    ApprovalApproverType.Employee => level.ApproverEmployeeId,
                    _ => null,
                };
                var user = approverEmployee.HasValue
                    ? await UserForEmployeeAsync(approverEmployee.Value, input.CompanyId, ct)
                    : null;

                var sameAsEarlierLevel = user != null && assignedSoFar.Contains(user.Value.UserId);

                if (
                    user != null
                    && user.Value.UserId != input.ApplicantUserId
                    && !sameAsEarlierLevel
                )
                {
                    step.AssignedUserId = user.Value.UserId;
                    step.AssignedLabel = user.Value.Name;
                    assignedSoFar.Add(user.Value.UserId);
                }
                else
                {
                    // No usable approver (not set up, no login, the applicant themself, or someone who
                    // already approves an earlier level, since one person cannot decide two levels):
                    // The company's fallback group takes the level.
                    step.IsFallback = true;
                    step.RoleCode = fallbackRoleCode;
                    step.AssignedLabel = sameAsEarlierLevel
                        ? $"{RoleName(fallbackRoleCode)} (same {ApprovalApproverType.Label(level.ApproverType).ToLowerInvariant()} as an earlier level)"
                        : $"{RoleName(fallbackRoleCode)} (no {ApprovalApproverType.Label(level.ApproverType).ToLowerInvariant()} available)";
                }
            }
            request.Steps.Add(step);
        }

        _db.ApprovalFlowRequests.Add(request);
        _audit.Record(
            "ApprovalFlowRequest",
            AuditAction.Create,
            0,
            isDefault
                ? $"Started default approval ({fallbackRoleCode}) for {input.ProcessCode} #{input.EntityId}."
                : $"Started approval flow '{flow.Name}' ({levels.Count} level(s)) for {input.ProcessCode} #{input.EntityId}.",
            new
            {
                input.CompanyId,
                input.ProcessCode,
                input.EntityId,
                FlowId = isDefault ? (long?)null : flow.Id,
                Levels = levels.Count,
            }
        );

        await _notifier.ApproversAsync(
            request,
            request.Steps.First(s => s.LevelOrder == 1),
            HandlerFor(input.ProcessCode)?.ProcessName ?? input.ProcessCode,
            ct
        );
        return request;
    }

    internal static async Task<string> ResolveFallbackRoleAsync(
        HrmsDbContext db,
        long companyId,
        CancellationToken ct,
        long[]? unavailableApprovers = null
    )
    {
        var today = DateOnly.FromDateTime(DateTime.Today);

        Task<bool> HasHolder(string code) =>
            ApprovalRoles
                .ForCompany(db, companyId)
                .Where(r =>
                    r.Role.RoleCode == code
                    && r.Role.IsActive
                    && r.Role.DeletedAt == null
                    && r.User.IsActive
                    && r.User.DeletedAt == null
                    && r.User.LockedAt == null
                    && (unavailableApprovers == null || !unavailableApprovers.Contains(r.UserId))
                    && r.ValidFrom <= today
                    && (r.ValidUntil == null || r.ValidUntil >= today)
                )
                .AnyAsync(ct);

        if (await HasHolder(FallbackRoleCode))
            return FallbackRoleCode;
        if (await HasHolder("SYSTEM_DEVELOPER"))
            return "SYSTEM_DEVELOPER";
        return FallbackRoleCode;
    }

    internal static async Task ReassignUnavailableApproversAsync(
        HrmsDbContext db,
        IHrmsAuditWriter audit,
        ApprovalNotifier? notifier,
        long[] userIds,
        CancellationToken ct
    )
    {
        if (userIds.Length == 0)
            return;
        var schemaExists = await db
            .Database.SqlQueryRaw<int>(
                """
                SELECT CASE WHEN OBJECT_ID(N'dbo.ApprovalFlowRequests', N'U') IS NOT NULL
                             AND OBJECT_ID(N'dbo.ApprovalFlowRequestSteps', N'U') IS NOT NULL
                            THEN 1 ELSE 0 END AS [Value]
                """
            )
            .SingleAsync(ct);
        if (schemaExists == 0)
            return;

        // A login is disabled across its workspaces. Resolve each request's fallback in its own company.
        var approvals = await (
            from step in db.ApprovalFlowRequestSteps
            join request in db.ApprovalFlowRequests on step.RequestId equals request.Id
            where
                request.Status == ApprovalStatuses.Pending
                && step.AssignedUserId.HasValue
                && userIds.Contains(step.AssignedUserId.Value)
                && (
                    step.Status == ApprovalStatuses.Pending
                    || step.Status == ApprovalStatuses.Waiting
                )
            select new { Step = step, Request = request }
        ).ToListAsync(ct);
        if (approvals.Count == 0)
            return;

        foreach (var company in approvals.GroupBy(approval => approval.Request.CompanyId))
        {
            var fallback = await ResolveFallbackRoleAsync(db, company.Key, ct, userIds);
            var roleName =
                await db
                    .Roles.Where(role =>
                        role.RoleCode == fallback && role.IsActive && role.DeletedAt == null
                    )
                    .Select(role => role.RoleName)
                    .FirstOrDefaultAsync(ct)
                ?? fallback;
            foreach (var approval in company)
            {
                var step = approval.Step;
                var previousApproverId = step.AssignedUserId;
                step.AssignedUserId = null;
                step.RoleCode = fallback;
                step.IsFallback = true;
                step.AssignedLabel = roleName;
                audit.Record(
                    "ApprovalFlowRequest",
                    AuditAction.Update,
                    approval.Request.Id,
                    "Approval reassigned to the company fallback role after its approver became unavailable.",
                    new
                    {
                        companyId = company.Key,
                        step.Id,
                        step.LevelOrder,
                        fallback,
                        previousApproverId,
                    }
                );
            }
        }

        if (notifier is null)
            return;

        foreach (
            var approval in approvals.Where(approval =>
                approval.Step.Status == ApprovalStatuses.Pending
            )
        )
        {
            var request = approval.Request;
            await db.Entry(request).Collection(r => r.Steps).LoadAsync(ct);
            await notifier.ApproversAsync(request, approval.Step, request.ProcessCode, ct, userIds);
        }
    }

    private async Task<(long UserId, string Name)?> UserForEmployeeAsync(
        long employeeId,
        long companyId,
        CancellationToken ct
    )
    {
        var row = await (
            from user in _db.Users.AsNoTracking()
            join employee in _db.Employees.AsNoTracking() on user.EmployeeId equals employee.Id
            where
                user.EmployeeId == employeeId
                && user.IsActive
                && user.DeletedAt == null
                && user.LockedAt == null
                && employee.CompanyId == companyId
                && employee.IsActive
                && employee.DeletedAt == null
            orderby user.Id
            select new { user.Id, employee.FullName }
        ).FirstOrDefaultAsync(ct);
        return row == null ? null : (row.Id, row.FullName ?? "Employee");
    }

    // =========================================================
    // WHO MAY DECIDE
    // =========================================================

    public async Task<ApproverContext> GetContextAsync(
        long userId,
        CancellationToken ct = default,
        long? companyId = null
    )
    {
        var employeeId = await _db
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var codes = await ApprovalRoles
            .ForCompany(_db, companyId)
            .Where(r =>
                r.UserId == userId
                && r.ValidFrom <= today
                && (r.ValidUntil == null || r.ValidUntil >= today)
                && r.Role.IsActive
                && r.Role.DeletedAt == null
            )
            .Select(r => r.Role.RoleCode)
            .ToListAsync(ct);

        var covered = await _db
            .ApprovalBackups.AsNoTracking()
            .Where(b =>
                b.BackupUserId == userId
                && b.IsActive
                && b.CompanyId == companyId
                && b.ValidFrom <= today
                && (b.ValidUntil == null || b.ValidUntil >= today)
            )
            .Select(b => b.ApproverUserId)
            .ToListAsync(ct);

        return new ApproverContext(
            userId,
            employeeId,
            codes.ToHashSet(StringComparer.OrdinalIgnoreCase),
            covered.ToHashSet()
        );
    }

    private async Task<(long UserId, string Name)?> ActiveUserAsync(
        long userId,
        CancellationToken ct
    )
    {
        var u = await _db
            .Users.AsNoTracking()
            .Where(x => x.Id == userId && x.IsActive && x.DeletedAt == null && x.LockedAt == null)
            .Select(x => new { x.Id, x.EmployeeId })
            .FirstOrDefaultAsync(ct);
        return u == null ? null : (u.Id, await DisplayNameAsync(u.Id, u.EmployeeId, ct));
    }

    public async Task<bool> HasPendingRequestAsync(
        string processCode,
        long entityId,
        CancellationToken ct = default
    ) =>
        await _db.ApprovalFlowRequests.AnyAsync(
            r =>
                r.ProcessCode == processCode
                && r.EntityId == entityId
                && r.Status == ApprovalStatuses.Pending,
            ct
        );

    /// <summary>
    /// The assigned approver, a backup, or anyone holding the step's role may decide it.
    /// Nobody can decide their own request.
    /// </summary>
    public static bool CanAct(
        ApproverContext me,
        ApprovalFlowRequest request,
        ApprovalFlowRequestStep step
    )
    {
        if (request.Status != ApprovalStatuses.Pending || step.Status != ApprovalStatuses.Pending)
            return false;
        if (request.ApplicantUserId == me.UserId)
            return false;
        if (me.EmployeeId.HasValue && me.EmployeeId.Value == request.ApplicantEmployeeId)
            return false;
        // One person cannot decide two levels of the same request, whatever role they hold.
        if (DecidedEarlierLevel(request, step, me.UserId))
            return false;
        if (step.AssignedUserId == me.UserId)
            return true;
        if (step.AssignedUserId is long assigned && me.BackupForUserIds?.Contains(assigned) == true)
            return true;
        // The assigned approver, a backup, or anyone holding the step's role may decide it
        if (step.RoleCode != null && me.RoleCodes.Contains(step.RoleCode))
            return true;
        return false;
    }

    private async Task<bool> RoleHasHolderAsync(
        long companyId,
        string roleCode,
        long applicantUserId,
        CancellationToken ct
    )
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return await ApprovalRoles
            .ForCompany(_db, companyId)
            .Where(r =>
                r.Role.RoleCode == roleCode
                && r.Role.IsActive
                && r.Role.DeletedAt == null
                && r.User.IsActive
                && r.User.DeletedAt == null
                && r.User.LockedAt == null
                && r.UserId != applicantUserId
                && r.ValidFrom <= today
                && (r.ValidUntil == null || r.ValidUntil >= today)
            )
            .AnyAsync(ct);
    }

    /// <summary>True when this user already decided a lower level of the same request.</summary>
    public static bool DecidedEarlierLevel(
        ApprovalFlowRequest request,
        ApprovalFlowRequestStep step,
        long userId
    ) => request.Steps.Any(s => s.DecidedByUserId == userId && s.LevelOrder < step.LevelOrder);

    // =========================================================
    // DECIDING
    // =========================================================

    public async Task<ApprovalResult> DecideAsync(
        long companyId,
        long requestId,
        long userId,
        bool approve,
        string? comment,
        CancellationToken ct = default
    )
    {
        if (
            !await _db.Users.AnyAsync(
                u => u.Id == userId && u.IsActive && u.DeletedAt == null && u.LockedAt == null,
                ct
            )
        )
            return new(false, Loc.T("Your account is unavailable for making approval decisions."));
        var me = await GetContextAsync(userId, ct, companyId);
        var request = await _db
            .ApprovalFlowRequests.Include(r => r.Steps)
            .FirstOrDefaultAsync(r => r.Id == requestId && r.CompanyId == companyId, ct);
        if (request == null)
            return new(false, Loc.T("Approval request not found."));
        if (request.Status != ApprovalStatuses.Pending)
            return new(
                false,
                Loc.T(
                    "This request is already {0}.",
                    Loc.T(request.Status).ToLower(System.Globalization.CultureInfo.CurrentUICulture)
                )
            );

        var step = request.Steps.FirstOrDefault(s =>
            s.LevelOrder == request.CurrentLevel && s.Status == ApprovalStatuses.Pending
        );
        if (step == null)
            return new(false, Loc.T("This request has no level waiting for a decision."));

        if (DecidedEarlierLevel(request, step, userId))
            return new(
                false,
                Loc.T(
                    "You already decided an earlier level of this request. A different approver must decide this level."
                )
            );
        if (!CanAct(me, request, step))
            return new(
                false,
                Loc.T("You are not an approver for the current level of this request.")
            );

        comment = string.IsNullOrWhiteSpace(comment) ? null : Truncate(comment.Trim(), 1000);
        if (!approve && comment == null)
            return new(false, Loc.T("Enter a reason when rejecting."));

        var handler = HandlerFor(request.ProcessCode);
        if (handler == null)
            return new(false, Loc.T("This type of request can no longer be approved."));

        var name = await DisplayNameAsync(userId, me.EmployeeId, ct);
        if (
            step.AssignedUserId is long owner
            && owner != userId
            && me.BackupForUserIds?.Contains(owner) == true
        )
            name = $"{name} (backup for {step.AssignedLabel})";

        var now = DateTime.UtcNow;
        var oldStatus = request.Status;
        step.Status = approve ? ApprovalStatuses.Approved : ApprovalStatuses.Rejected;
        step.DecidedByUserId = userId;
        step.DecidedByName = name;
        step.DecidedAt = now;
        step.Comment = comment;

        string? error = null;

        ApprovalFlowRequestStep? advancedTo = null;

        string message;

        if (!approve)
        {
            request.Status = ApprovalStatuses.Rejected;
            request.CompletedAt = now;
            foreach (var later in request.Steps.Where(s => s.LevelOrder > step.LevelOrder))
                later.Status = ApprovalStatuses.Skipped;
            error = await handler.ApplyAsync(request, false, userId, comment, ct);
            message = Loc.T("Rejected. The request has ended.");
        }
        else if (step.LevelOrder < request.TotalLevels)
        {
            var next = request.Steps.First(s => s.LevelOrder == step.LevelOrder + 1);
            next.Status = ApprovalStatuses.Pending;
            request.CurrentLevel = next.LevelOrder;
            advancedTo = next;
            message = Loc.T(
                "Approved. It now goes to level {0} ({1}).",
                next.LevelOrder,
                next.LevelName
            );
        }
        else
        {
            request.Status = ApprovalStatuses.Approved;
            request.CompletedAt = now;
            error = await handler.ApplyAsync(request, true, userId, comment, ct);
            message = Loc.T(
                "Approved. That was the last level, so the request is now fully approved."
            );
        }

        if (error != null)
        {
            _db.ChangeTracker.Clear(); // nothing from this decision is kept
            return new(false, error);
        }

        if (advancedTo != null)
            await _notifier.ApproversAsync(request, advancedTo, handler.ProcessName, ct);
        else
            await _notifier.ApplicantAsync(request, approve, comment, handler.ProcessName, ct);

        _audit.RecordChanges(
            "ApprovalFlowRequest",
            AuditAction.Update,
            request.Id,
            $"Level {step.LevelOrder} ({step.LevelName}) {(approve ? "approved" : "rejected")} {request.ProcessCode} #{request.EntityId}.",
            "Approval",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Request status",
                    OldValue = oldStatus,
                    NewValue = request.Status,
                },
                new()
                {
                    Field = $"Level {step.LevelOrder} ({step.LevelName})",
                    OldValue = ApprovalStatuses.Pending,
                    NewValue = step.Status,
                },
            }
        );

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            _db.ChangeTracker.Clear();
            return new(
                false,
                Loc.T(
                    "Someone else has just decided this request. Refresh to see its current state."
                )
            );
        }
        return new(true, message, request.Status);
    }

    /// <summary>
    /// Ends a request that is still pending because the applicant cancelled the item. Adds changes to
    /// the context; the caller saves.
    /// </summary>
    public async Task CancelAsync(string processCode, long entityId, CancellationToken ct = default)
    {
        var request = await _db
            .ApprovalFlowRequests.Include(r => r.Steps)
            .FirstOrDefaultAsync(
                r =>
                    r.ProcessCode == processCode
                    && r.EntityId == entityId
                    && r.Status == ApprovalStatuses.Pending,
                ct
            );
        if (request == null)
            return;
        request.Status = ApprovalStatuses.Cancelled;
        request.CompletedAt = DateTime.UtcNow;
        foreach (
            var step in request.Steps.Where(s =>
                s.Status is ApprovalStatuses.Pending or ApprovalStatuses.Waiting
            )
        )
            step.Status = ApprovalStatuses.Skipped;
    }

    // =========================================================
    // READING
    // =========================================================

    /// <summary>The requests (with their levels) for a set of items of one process, keyed by item id.</summary>
    public async Task<Dictionary<long, ApprovalFlowRequest>> GetRequestsAsync(
        long companyId,
        string processCode,
        IReadOnlyCollection<long> entityIds,
        CancellationToken ct = default
    )
    {
        if (entityIds.Count == 0)
            return new();
        var requests = await _db
            .ApprovalFlowRequests.AsNoTracking()
            .Include(r => r.Steps)
            .Where(r =>
                r.CompanyId == companyId
                && r.ProcessCode == processCode
                && entityIds.Contains(r.EntityId)
            )
            .ToListAsync(ct);
        foreach (var r in requests)
            r.Steps = r.Steps.OrderBy(s => s.LevelOrder).ToList();
        return requests
            .GroupBy(r => r.EntityId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Id).First());
    }

    public async Task<bool> HasRequestAsync(
        string processCode,
        long entityId,
        CancellationToken ct = default
    ) =>
        await _db.ApprovalFlowRequests.AnyAsync(
            r => r.ProcessCode == processCode && r.EntityId == entityId,
            ct
        );

    /// <summary>Requests whose current level this user may decide.</summary>
    public async Task<List<ApprovalInboxItem>> GetInboxAsync(
        long companyId,
        ApproverContext me,
        CancellationToken ct = default,
        IReadOnlyCollection<string>? excludeProcessCodes = null
    )
    {
        var excluded = excludeProcessCodes?.ToList() ?? new List<string>();

        var rows = await (
            from step in _db.ApprovalFlowRequestSteps.AsNoTracking()
            join request in _db.ApprovalFlowRequests.AsNoTracking()
                on step.RequestId equals request.Id
            where
                request.CompanyId == companyId
                && request.Status == ApprovalStatuses.Pending
                && step.Status == ApprovalStatuses.Pending
                && !excluded.Contains(request.ProcessCode)
            orderby request.SubmittedAt
            select new { Request = request, Step = step }
        ).ToListAsync(ct);

        // The rows carry only the current step, so find the requests this user already decided a
        // level of (the current step is pending, so any such decision is at an earlier level).
        var decidedByMe = (
            await _db
                .ApprovalFlowRequestSteps.AsNoTracking()
                .Where(s => s.DecidedByUserId == me.UserId)
                .Select(s => s.RequestId)
                .Distinct()
                .ToListAsync(ct)
        ).ToHashSet();

        var mine = rows.Where(x =>
                !decidedByMe.Contains(x.Request.Id) && CanAct(me, x.Request, x.Step)
            )
            .ToList();
        if (mine.Count == 0)
            return new();

        var requestIds = mine.Select(x => x.Request.Id).ToList();
        var allSteps = await _db
            .ApprovalFlowRequestSteps.AsNoTracking()
            .Where(s => requestIds.Contains(s.RequestId))
            .ToListAsync(ct);
        var names = await ApplicantNamesAsync(mine.Select(x => x.Request.ApplicantEmployeeId), ct);

        return mine.Select(x => new ApprovalInboxItem
            {
                Request = x.Request,
                Step = x.Step,
                Steps = allSteps
                    .Where(s => s.RequestId == x.Request.Id)
                    .OrderBy(s => s.LevelOrder)
                    .ToList(),
                ApplicantName = names.GetValueOrDefault(
                    x.Request.ApplicantEmployeeId,
                    Loc.T("Employee")
                ),
            })
            .ToList();
    }

    /// <summary>The most recent decisions this user made.</summary>
    public async Task<List<ApprovalHistoryItem>> GetRecentDecisionsAsync(
        long companyId,
        long userId,
        int take = 20,
        CancellationToken ct = default,
        IReadOnlyCollection<string>? excludeProcessCodes = null
    )
    {
        var excluded = excludeProcessCodes?.ToList() ?? new List<string>();

        var rows = await (
            from step in _db.ApprovalFlowRequestSteps.AsNoTracking()
            join request in _db.ApprovalFlowRequests.AsNoTracking()
                on step.RequestId equals request.Id
            where
                request.CompanyId == companyId
                && step.DecidedByUserId == userId
                && !excluded.Contains(request.ProcessCode)
            orderby step.DecidedAt descending
            select new { Request = request, Step = step }
        )
            .Take(take)
            .ToListAsync(ct);
        var names = await ApplicantNamesAsync(rows.Select(x => x.Request.ApplicantEmployeeId), ct);
        return rows.Select(x => new ApprovalHistoryItem
            {
                Request = x.Request,
                Step = x.Step,
                ApplicantName = names.GetValueOrDefault(
                    x.Request.ApplicantEmployeeId,
                    Loc.T("Employee")
                ),
            })
            .ToList();
    }

    private async Task<string> DisplayNameAsync(long userId, long? employeeId, CancellationToken ct)
    {
        if (employeeId.HasValue)
        {
            var fullName = await _db
                .Employees.AsNoTracking()
                .Where(e => e.Id == employeeId.Value)
                .Select(e => e.FullName)
                .FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(fullName))
                return fullName;
        }
        return await _db
                .Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.Email)
                .FirstOrDefaultAsync(ct)
            ?? "User";
    }

    private async Task<Dictionary<long, string>> ApplicantNamesAsync(
        IEnumerable<long> employeeIds,
        CancellationToken ct
    )
    {
        var ids = employeeIds.Distinct().ToList();
        return await _db
            .Employees.AsNoTracking()
            .Where(e => ids.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.FullName ?? "Employee", ct);
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];
}
