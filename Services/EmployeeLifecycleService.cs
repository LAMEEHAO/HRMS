using HrmsLogin.Services.Localization;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HrmsLogin.Services;

public class EmployeeRuleException(string message) : Exception(message);
public sealed record AssignmentChoice(long BranchId, long PositionId, long? SuperiorId);
public sealed class LifecycleInput
{
    public long EmployeeId { get; set; }
    [Required] public string RowVersion { get; set; } = "";
    public long BranchId { get; set; }
    public long PositionId { get; set; }
    public long? SuperiorId { get; set; }
    public long? SuccessorId { get; set; }
    public DateOnly EffectiveDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateOnly? NoticeDate { get; set; }
    public DateOnly? LastWorkingDate { get; set; }
    public long? ReasonId { get; set; }
    public long? ExitTypeId { get; set; }
    [StringLength(1000)] public string? Remarks { get; set; }
    public bool AcknowledgeWarning { get; set; }
}

/// <summary>Shared rules for directory hires, assignment changes, exits and offer conversion.</summary>
public sealed class EmployeeLifecycleService(HrmsDbContext db, IHrmsAuditWriter audit,
    IHttpContextAccessor http, ICurrentCompanyContext company, ISystemParameterService parameters,
    ICompanyTimeService? companyTime = null,
    ICourseAccessService? courseAccess = null,
    ILogger<EmployeeLifecycleService>? logger = null)
{
    // UTC fallback retained for standalone verification tools; production code calls TodayAsync.
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private readonly AsyncLocal<long?> _companyOverride = new();
    private readonly AsyncLocal<long?> _actorOverride = new();
    public long CompanyId => _companyOverride.Value ?? company.RequireCompanyId();
    public long? Actor => _actorOverride.Value ?? (long.TryParse(http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null);

    public IDisposable ScopedContext(long companyId, long? actor = null)
    {
        var prevCo = _companyOverride.Value;
        var prevAc = _actorOverride.Value;
        _companyOverride.Value = companyId;
        _actorOverride.Value = actor ?? prevAc;
        return new Scope(() => { _companyOverride.Value = prevCo; _actorOverride.Value = prevAc; });
    }
    private sealed class Scope(Action dispose) : IDisposable { public void Dispose() => dispose(); }

    public Task<DateOnly> TodayAsync(CancellationToken cancellationToken = default) =>
        companyTime?.GetTodayAsync(cancellationToken) ?? Task.FromResult(Today);
    public static bool ActiveStatus(string code) => code is "PROBATION" or "CONFIRMED" or "NOTICE";

    public async Task<T> TransactionAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is {} outer)
        {
            var savepoint = "lc_" + Guid.NewGuid().ToString("N")[..24];
            await outer.CreateSavepointAsync(savepoint, ct);
            try { var value = await action(); await db.SaveChangesAsync(ct); return value; }
            catch
            {
                // A deadlock can already have rolled back the entire SQL transaction.
                // Preserve that original error so the outer execution strategy can retry.
                try { await outer.RollbackToSavepointAsync(savepoint, ct); }
                catch (Exception rollbackError) when (rollbackError is System.Data.Common.DbException or InvalidOperationException) { }
                db.ChangeTracker.Clear();
                throw;
            }
        }
        // Every retry reloads tracked state. Serializable protects reporting-root/headcount checks
        // even while a legacy data issue prevents the filtered index from being installed.
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await action();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return result;
        });
    }

    public async Task<Employee> EmployeeAsync(long id, string rowVersion, CancellationToken ct)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id && e.CompanyId == CompanyId && e.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Employee is unavailable in the current company."));
        ApplyVersion(employee, rowVersion);
        return employee;
    }

    public void ApplyVersion(Employee employee, string? encoded)
    {
        byte[] version;
        try { version = Convert.FromBase64String(encoded ?? ""); }
        catch (FormatException) { throw new EmployeeRuleException(Loc.T("Refresh the employee record before saving.")); }
        if (version.Length != 8 || !version.SequenceEqual(employee.RowVersion))
            throw new EmployeeRuleException(Loc.T("This employee has changed. Refresh the record and try again."));
        db.Entry(employee).Property(e => e.RowVersion).OriginalValue = version;
    }

    public Task<List<long>> DownlineAsync(long managerId, CancellationToken ct) => DownlineAsync(CompanyId, managerId, ct);
    public async Task<List<long>> DownlineAsync(long companyId, long managerId, CancellationToken ct)
    {
        var rows = await db.Employees.AsNoTracking().Where(e => e.CompanyId == companyId && e.DeletedAt == null)
            .Select(e => new { e.Id, e.SuperiorId }).ToListAsync(ct);
        var children = rows.Where(e => e.SuperiorId.HasValue).ToLookup(e => e.SuperiorId!.Value, e => e.Id);
        var seen = new HashSet<long> { managerId };
        var queue = new Queue<long>(); queue.Enqueue(managerId);
        while (queue.TryDequeue(out var parent))
            foreach (var child in children[parent]) if (seen.Add(child)) queue.Enqueue(child);
        seen.Remove(managerId);
        return seen.ToList();
    }

    /// <summary>
    /// Only the highest currently occupied job grade tier in a company may supervise the same tier.
    /// All lower tiers require a supervisor with a strictly higher job grade level.
    /// </summary>
    public static bool IsEligibleSupervisorGrade(int supervisorGradeLevel, int targetPositionGradeLevel, int highestActiveGradeLevel) =>
        supervisorGradeLevel > targetPositionGradeLevel
        || (supervisorGradeLevel == targetPositionGradeLevel && supervisorGradeLevel >= highestActiveGradeLevel);

    public async Task<Position> ValidateAssignmentAsync(long? employeeId, AssignmentChoice choice, bool active, CancellationToken ct, bool allowReplaceCompanyLeader = false)
    {
        var position = await db.Positions.Include(p => p.Department).Include(p => p.JobGrade)
            .SingleOrDefaultAsync(p => p.Id == choice.PositionId && p.CompanyId == CompanyId && p.DeletedAt == null && p.IsActive, ct);
        if (position is null) throw new EmployeeRuleException(Loc.T("Select an active position in the current company."));
        if (position.Department.CompanyId != CompanyId || !position.Department.IsActive || position.Department.DeletedAt != null)
            throw new EmployeeRuleException(Loc.T("The position's department is unavailable."));
        if (!await db.BranchSites.AnyAsync(b => b.Id == choice.BranchId && b.CompanyId == CompanyId && b.IsActive && b.DeletedAt == null, ct)
            || (position.Department.BranchId.HasValue && position.Department.BranchId != choice.BranchId))
            throw new EmployeeRuleException(Loc.T("Select the branch belonging to the position's department."));
        if (!position.JobGrade.IsActive || position.JobGrade.DeletedAt != null || !await db.CompanyJobGrades.AnyAsync(g =>
            g.CompanyId == CompanyId && g.JobGradeId == position.JobGradeId && g.IsActive && g.DeletedAt == null, ct))
            throw new EmployeeRuleException(Loc.T("The position's grade must be active for this company."));
        if (choice.SuperiorId.HasValue)
        {
            var supervisor = await db.Employees.AsNoTracking()
                .Include(value => value.JobGrade)
                .SingleOrDefaultAsync(value => value.Id == choice.SuperiorId && value.CompanyId == CompanyId
                    && value.IsActive && value.DeletedAt == null, ct);
            if (choice.SuperiorId == employeeId || supervisor is null)
                throw new EmployeeRuleException(Loc.T("Select another active employee from this company as supervisor."));
            var maxOtherGrade = await db.Employees.AsNoTracking()
                .Where(x => x.CompanyId == CompanyId && x.Id != employeeId && x.IsActive && x.DeletedAt == null)
                .Select(x => (int?)x.JobGrade.GradeLevel)
                .MaxAsync(ct) ?? 0;
            if (!IsEligibleSupervisorGrade(supervisor.JobGrade.GradeLevel, position.JobGrade.GradeLevel, maxOtherGrade))
                throw new EmployeeRuleException(supervisor.JobGrade.GradeLevel < position.JobGrade.GradeLevel
                    ? Loc.T("Select a supervisor whose job grade is higher than this position.")
                    : Loc.T("Only the highest active job grade tier can supervise the same tier. Select a supervisor with a higher job grade."));
            if (position.ReportsToPositionId.HasValue && supervisor.PositionId != position.ReportsToPositionId.Value)
                throw new EmployeeRuleException(Loc.T("Select an employee in the position configured as this position's reporting line."));
            var isSoleActiveLeader = active && employeeId.HasValue
                && await db.Employees.AnyAsync(e => e.Id == employeeId && e.SuperiorId == null && e.IsActive, ct)
                && !await db.Employees.AnyAsync(e => e.CompanyId == CompanyId && e.Id != employeeId && e.SuperiorId == null && e.IsActive && e.DeletedAt == null, ct);
            var isInDownline = employeeId.HasValue && (await DownlineAsync(employeeId.Value, ct)).Contains(choice.SuperiorId.Value);
            if (isInDownline && !isSoleActiveLeader)
                throw new EmployeeRuleException(Loc.T("A subordinate cannot be the employee's supervisor; this would create a reporting cycle."));
            if (isSoleActiveLeader)
            {
                if (!allowReplaceCompanyLeader)
                    throw new EmployeeRuleException(Loc.T("The company leader requires a successor. Use the exit workflow or retain the top-level assignment."));
                var supPos = await db.Positions.AsNoTracking()
                    .SingleOrDefaultAsync(p => p.Id == supervisor.PositionId && p.CompanyId == CompanyId && p.DeletedAt == null && p.IsActive, ct);
                if (supPos is null || supPos.ReportsToPositionId.HasValue || supervisor.JobGrade.GradeLevel < maxOtherGrade)
                    throw new EmployeeRuleException(Loc.T("Select a top-grade supervisor whose position can serve as company leader, or appoint the new company leader from their own Change Assignment page first."));
            }
        }
        else if (active)
        {
            var existingLeaders = await db.Employees.AsNoTracking()
                .Include(e => e.JobGrade)
                .Where(e => e.CompanyId == CompanyId && e.Id != employeeId && e.SuperiorId == null && e.IsActive && e.DeletedAt == null)
                .ToListAsync(ct);
            if (existingLeaders.Count > 0)
            {
                if (!allowReplaceCompanyLeader)
                    throw new EmployeeRuleException(Loc.T("This company already has a top-level employee. Select a supervisor."));
                if (position.ReportsToPositionId.HasValue)
                    throw new EmployeeRuleException(Loc.T("Select an employee in the position configured as this position's reporting line."));
                if (existingLeaders.Any(l => l.JobGrade.GradeLevel > position.JobGrade.GradeLevel))
                    throw new EmployeeRuleException(Loc.T("Select a supervisor, or choose a position whose job grade is at least as senior as the current company leader."));
            }
        }
        return position;
    }

    public async Task<string?> HeadcountWarningAsync(long positionId, long? employeeId, CancellationToken ct)
    {
        var limit = await db.Positions.Where(p => p.CompanyId == CompanyId && p.Id == positionId).Select(p => p.MaximumHeadcount).SingleAsync(ct);
        var count = await db.Employees.CountAsync(e => e.CompanyId == CompanyId && e.PositionId == positionId && e.Id != employeeId && e.IsActive && e.DeletedAt == null, ct);
        return limit.HasValue && count + 1 > limit ? Loc.T("This assignment brings occupied headcount to {0}, above the position limit of {1}.", count + 1, limit) : null;
    }

    /// <summary>
    /// Repairs legacy seed/import data that contains more than one active reporting
    /// root. The selected employee remains the sole root and every other root is
    /// attached to them. Current assignment history is synchronized in the same
    /// serializable transaction so the directory and history cannot disagree.
    /// </summary>
    public async Task<int> SelectCompanyLeaderAsync(long leaderId, string rowVersion, CancellationToken ct) =>
        await TransactionAsync(async () =>
        {
            var roots = await db.Employees
                .Where(e => e.CompanyId == CompanyId && e.IsActive && e.DeletedAt == null && e.SuperiorId == null)
                .OrderBy(e => e.Id)
                .ToListAsync(ct);
            if (roots.Count <= 1)
                throw new EmployeeRuleException(Loc.T("The company already has one company leader. Refresh the review list."));

            var leader = roots.SingleOrDefault(e => e.Id == leaderId)
                ?? throw new EmployeeRuleException(Loc.T("Choose one of the employees currently listed as a possible company leader."));
            ApplyVersion(leader, rowVersion);

            var otherRoots = roots.Where(e => e.Id != leader.Id).ToList();
            var otherRootIds = otherRoots.Select(e => e.Id).ToArray();
            var currentHistory = await db.EmployeeAssignmentHistories
                .Where(h => otherRootIds.Contains(h.EmployeeId) && h.CompanyId == CompanyId
                    && h.DeletedAt == null && h.EffectiveTo == null)
                .ToListAsync(ct);
            var duplicateHistory = currentHistory.GroupBy(h => h.EmployeeId).FirstOrDefault(group => group.Count() > 1);
            if (duplicateHistory is not null)
                throw new EmployeeRuleException(Loc.T("One of these employees has more than one current assignment. Resolve that assignment-history warning first."));

            var now = DateTimeOffset.UtcNow;
            foreach (var employee in otherRoots)
            {
                employee.SuperiorId = leader.Id;
                Touch(employee);

                var history = currentHistory.SingleOrDefault(h => h.EmployeeId == employee.Id);
                if (history is null)
                {
                    OpenAssignment(employee, employee.DateOfJoining, null,
                        $"HR data review: assigned to company leader {leader.EmployeeNo}.");
                }
                else
                {
                    history.SuperiorId = leader.Id;
                    history.Remarks = string.IsNullOrWhiteSpace(history.Remarks)
                        ? $"HR data review: assigned to company leader {leader.EmployeeNo}."
                        : history.Remarks;
                    history.UpdatedAt = now;
                    history.UpdatedBy = Actor;
                }
            }

            audit.Record("EmployeeReporting", AuditAction.Update, leader.Id,
                "Company leader selected and legacy reporting roots reconciled.",
                new { companyId = CompanyId, leaderId = leader.Id, reassignedEmployeeIds = otherRootIds });
            return otherRoots.Count;
        }, ct);

    /// <summary>
    /// Converts an active legacy ACTIVE record with an existing confirmation date
    /// to the current CONFIRMED lifecycle status. No employment date is invented.
    /// </summary>
    public async Task<Employee> ConfirmLegacyStatusAsync(long employeeId, string rowVersion, CancellationToken ct) =>
        await TransactionAsync(async () =>
        {
            var employee = await EmployeeAsync(employeeId, rowVersion, ct);
            var oldCode = await db.ReferenceValues.Where(r => r.Id == employee.StatusId)
                .Select(r => r.ValueCode).SingleOrDefaultAsync(ct);
            if (oldCode is not ("ACTIVE" or "INACTIVE"))
                throw new EmployeeRuleException(Loc.T("This employee no longer has a legacy employment status. Refresh the review list."));
            if (!employee.IsActive || !employee.ConfirmationDate.HasValue)
                throw new EmployeeRuleException(Loc.T("Open Edit employee and choose the correct status manually; this record cannot be confirmed automatically."));

            employee.StatusId = await ReferenceAsync("EMPLOYMENT_STATUS", "CONFIRMED", ct);
            employee.ProbationEndDate = null;
            Touch(employee);
            audit.Record("Employee", AuditAction.Update, employee.Id,
                "Legacy employment status reconciled to Confirmed.",
                new { companyId = CompanyId, employee.EmployeeNo, previousStatus = oldCode, status = "CONFIRMED" });
            return employee;
        }, ct);

    public async Task<long> ReferenceAsync(string type, string code, CancellationToken ct) =>
        await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == type && r.ValueCode == code && r.DeletedAt == null && r.IsActive
            && (r.CompanyId == null || r.CompanyId == CompanyId)).OrderByDescending(r => r.CompanyId)
            .Select(r => r.Id).FirstOrDefaultAsync(ct) is var id && id > 0 ? id : throw new EmployeeRuleException(Loc.T("The {0} / {1} reference is unavailable.", type, code));

    public async Task<ReferenceValue> ValidateReferenceAsync(long? id, string type, CancellationToken ct) =>
        await db.ReferenceValues.Include(r => r.ReferenceType).SingleOrDefaultAsync(r => r.Id == id && r.ReferenceType.TypeCode == type && r.IsActive && r.DeletedAt == null
            && (r.CompanyId == null || r.CompanyId == CompanyId), ct) ?? throw new EmployeeRuleException(Loc.T("Select a valid {0}.", type.ToLowerInvariant().Replace('_', ' ')));

    public async Task<string> NumberAsync(string type, string prefix, CancellationToken ct, string? abbreviation = null)
    {
        var today = await TodayAsync(ct);
        var output = new SqlParameter("@result", SqlDbType.VarChar, 100) { Direction = ParameterDirection.Output };
        await db.Database.ExecuteSqlRawAsync("EXEC dbo.sp_next_hrms_business_number @counter_type=@type,@company_id=@company,@prefix=@prefix,@counter_year=@year,@position_abbreviation=@abbr,@generated_number=@result OUTPUT",
            new object[] { new SqlParameter("@type", type), new SqlParameter("@company", type == "EMPLOYEE_NO" ? CompanyId : DBNull.Value),
                new SqlParameter("@prefix", prefix), new SqlParameter("@year", type is "EMPLOYEE_NO" or "VACANCY_CODE" ? DBNull.Value : today.Year),
                new SqlParameter("@abbr", (object?)abbreviation ?? DBNull.Value), output }, ct);
        return (string)output.Value;
    }

    /// <summary>
    /// Prefix for new employee numbers in the active company. The company code is
    /// the prefix (HQ1, HQ2 ... / OI1, OI2 ...), which continues the counters the
    /// existing employees were numbered with. A company-level override of the
    /// EMPLOYEE_ID_PREFIX system parameter replaces it; the inherited global value
    /// ("EMP") is never used, because it would give every company the same prefix.
    /// </summary>
    public async Task<string> EmployeeNumberPrefixAsync(CancellationToken ct)
    {
        // One direct read: this runs inside the serializable Add Employee transaction.
        var overrideJson = await db.SystemSettings.AsNoTracking()
            .Where(s => s.CompanyId == CompanyId && s.SettingKey == "parameter.employee_id_prefix"
                && s.IsOverride && s.IsActive && s.DeletedAt == null)
            .Select(s => s.ValueJson)
            .FirstOrDefaultAsync(ct);
        var prefix = ReadSettingValue(overrideJson)
            ?? await db.Companies.AsNoTracking().Where(c => c.Id == CompanyId).Select(c => c.CompanyCode).SingleAsync(ct);
        prefix = prefix.Trim().ToUpperInvariant();
        // business_number_counters.prefix is varchar(30); employee_no is 50 wide.
        if (prefix.Length is 0 or > 30)
            throw new EmployeeRuleException(Loc.T("The company code is too long to use as an employee number prefix. Set a shorter Employee ID Prefix for this company in System Parameter Setup."));
        return prefix;
    }

    // system_settings.value_json is {"value": "...", ...}; null when absent or blank.
    private static string? ReadSettingValue(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("value", out var value)
                && value.ValueKind == System.Text.Json.JsonValueKind.String
                && !string.IsNullOrWhiteSpace(value.GetString())
                    ? value.GetString()
                    : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public async Task<string> EmployeeNumberAsync(CancellationToken ct)
    {
        var prefix = await EmployeeNumberPrefixAsync(ct);
        // The business number is globally unique even if two companies configure the same prefix.
        for (var attempt = 0; attempt < 10000; attempt++)
        {
            var number = await NumberAsync("EMPLOYEE_NO", prefix, ct);
            if (!await db.Employees.AnyAsync(e => e.EmployeeNo == number, ct)) return number;
        }
        throw new EmployeeRuleException(Loc.T("Employee numbering needs reconciliation. Please contact an administrator."));
    }

    public void Touch(Employee employee) { employee.UpdatedAt = DateTimeOffset.UtcNow; employee.UpdatedBy = Actor; }
    public void OpenAssignment(Employee e, DateOnly date, long? reason, string? remarks) => db.EmployeeAssignmentHistories.Add(new EmployeeAssignmentHistory
    {
        EmployeeId = e.Id, CompanyId = CompanyId, BranchId = e.BranchId, DepartmentId = e.DepartmentId, PositionId = e.PositionId,
        JobGradeId = e.JobGradeId, SuperiorId = e.SuperiorId, EffectiveFrom = date, ChangeReasonId = reason, Remarks = remarks,
        CreatedAt = DateTimeOffset.UtcNow, CreatedBy = Actor
    });

    public async Task CloseAssignmentAsync(Employee e, DateOnly end, CancellationToken ct)
    {
        var open = await db.EmployeeAssignmentHistories.Where(h => h.EmployeeId == e.Id && h.CompanyId == CompanyId && h.DeletedAt == null && h.EffectiveTo == null).ToListAsync(ct);
        if (open.Count > 1) throw new EmployeeRuleException(Loc.T("Multiple open assignments exist. HR must reconcile the history before this action."));
        if (open.Count == 1)
        {
            if (end < open[0].EffectiveFrom) throw new EmployeeRuleException(Loc.T("The effective date must be after the current assignment's start date."));
            open[0].EffectiveTo = end; open[0].UpdatedAt = DateTimeOffset.UtcNow; open[0].UpdatedBy = Actor;
            await db.SaveChangesAsync(ct); // Release the filtered open-row key before inserting the replacement.
        }
    }

    private async Task SyncAssignmentSuperiorAsync(Employee affected, long? newSuperiorId, DateOnly effectiveDate, string remarks, CancellationToken ct)
    {
        var open = await db.EmployeeAssignmentHistories
            .Where(h => h.EmployeeId == affected.Id && h.CompanyId == CompanyId && h.DeletedAt == null && h.EffectiveTo == null)
            .ToListAsync(ct);
        if (open.Count > 1)
            throw new EmployeeRuleException("Multiple open assignments exist. HR must reconcile the history before this action.");
        if (open.Count == 1 && open[0].EffectiveFrom >= effectiveDate)
        {
            open[0].SuperiorId = newSuperiorId;
            open[0].Remarks = remarks;
            open[0].UpdatedAt = DateTimeOffset.UtcNow;
            open[0].UpdatedBy = Actor;
        }
        else
        {
            await CloseAssignmentAsync(affected, effectiveDate.AddDays(-1), ct);
            OpenAssignment(affected, effectiveDate, null, remarks);
        }
    }

    public async Task ChangeAsync(LifecycleInput input, CancellationToken ct)
    {
        var (employeeId, companyId, deptChanged) = await TransactionAsync(async () =>
        {
            var e = await EmployeeAsync(input.EmployeeId, input.RowVersion, ct);
            var today = await TodayAsync(ct);
            if (!e.IsActive) throw new EmployeeRuleException(Loc.T("Reactivate the employee before changing their assignment."));
            if (input.EffectiveDate > today || input.EffectiveDate < e.DateOfJoining) throw new EmployeeRuleException(Loc.T("Effective date must be between the hire date and today."));
            var reason = await ValidateReferenceAsync(input.ReasonId, "EMPLOYEE_CHANGE_REASON", ct);
            var wasCompanyLeader = e.SuperiorId == null;
            var p = await ValidateAssignmentAsync(e.Id, new(input.BranchId, input.PositionId, input.SuperiorId), true, ct, allowReplaceCompanyLeader: true);
            var warning = await HeadcountWarningAsync(p.Id, e.Id, ct);
            if (warning != null && !input.AcknowledgeWarning)
                throw new EmployeeRuleException(warning + " " + Loc.T("Confirm the warning to continue."));
            if (e.BranchId == input.BranchId && e.PositionId == p.Id && e.SuperiorId == input.SuperiorId && e.JobGradeId == p.JobGradeId && e.DepartmentId == p.DepartmentId)
                throw new EmployeeRuleException(Loc.T("Choose a different assignment before saving."));
            var before = new { e.BranchId, e.DepartmentId, e.PositionId, e.JobGradeId, e.SuperiorId };
            await CloseAssignmentAsync(e, input.EffectiveDate.AddDays(-1), ct);

            var promotedSuccessor = false;
            if (input.SuperiorId == null)
            {
                var previousLeaders = await db.Employees
                    .Where(x => x.CompanyId == CompanyId && x.Id != e.Id && x.IsActive && x.DeletedAt == null && x.SuperiorId == null)
                    .OrderBy(x => x.Id)
                    .ToListAsync(ct);
                if (previousLeaders.Count > 0)
                {
                    foreach (var prev in previousLeaders)
                    {
                        prev.SuperiorId = e.Id;
                        Touch(prev);
                        await SyncAssignmentSuperiorAsync(prev, e.Id, input.EffectiveDate, $"Reporting line updated to new company leader {e.EmployeeNo}.", ct);
                    }
                    // Release UX_employee_company_root before setting the new company leader's SuperiorId to null.
                    await db.SaveChangesAsync(ct);
                    audit.Record("EmployeeReporting", AuditAction.Update, e.Id,
                        "New company leader appointed during assignment change; previous leader reassigned.",
                        new { companyId = CompanyId, newLeaderId = e.Id, reassignedLeaderIds = previousLeaders.Select(x => x.Id).ToArray() });
                }
            }
            else if (wasCompanyLeader && !await db.Employees.AnyAsync(x => x.CompanyId == CompanyId && x.Id != e.Id && x.IsActive && x.DeletedAt == null && x.SuperiorId == null, ct))
            {
                promotedSuccessor = true;
            }

            e.BranchId = input.BranchId; e.PositionId = p.Id; e.DepartmentId = p.DepartmentId; e.JobGradeId = p.JobGradeId; e.SuperiorId = input.SuperiorId;
            Touch(e); OpenAssignment(e, input.EffectiveDate, reason.Id, input.Remarks);

            if (promotedSuccessor)
            {
                // Move the former leader under their new supervisor first to satisfy UX_employee_company_root before clearing SuperiorId on the successor.
                await db.SaveChangesAsync(ct);
                var newLeader = await db.Employees.SingleAsync(x => x.Id == input.SuperiorId!.Value && x.CompanyId == CompanyId && x.IsActive && x.DeletedAt == null, ct);
                newLeader.SuperiorId = null;
                Touch(newLeader);
                await SyncAssignmentSuperiorAsync(newLeader, null, input.EffectiveDate, $"Appointed as company leader during assignment change for {e.EmployeeNo}.", ct);
                audit.Record("EmployeeReporting", AuditAction.Update, newLeader.Id,
                    "New company leader appointed while reassigning previous leader's supervisor.",
                    new { companyId = CompanyId, newLeaderId = newLeader.Id, previousLeaderId = e.Id });
            }

            audit.Record("EmployeeAssignment", AuditAction.Update, e.Id, "Employee assignment changed.", new
            {
                input.EffectiveDate, reason.Id, companyId = CompanyId,
                before,
                after = new { e.BranchId, e.DepartmentId, e.PositionId, e.JobGradeId, e.SuperiorId }
            });

            return (e.Id, e.CompanyId, before.DepartmentId != e.DepartmentId);
        }, ct);

        if (courseAccess is not null && deptChanged)
        {
            try
            {
                await courseAccess.AutoEnrollEmployeeAsync(employeeId, companyId, ct);
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Failed to auto-enrol employee {EmployeeId} in company {CompanyId} after assignment change.", employeeId, companyId);
            }
        }
    }

    public async Task<List<string>> ExitDependenciesAsync(long id, CancellationToken ct)
    {
        var result = await db.Employees.Where(e => e.CompanyId == CompanyId && e.SuperiorId == id && e.IsActive && e.DeletedAt == null)
            .Select(e => Loc.T("Subordinate Employees: ") + e.FullName + " (" + e.EmployeeNo + ")").ToListAsync(ct);
        result.AddRange(await db.Departments.Where(d => d.CompanyId == CompanyId && d.DepartmentHeadId == id && d.DeletedAt == null).Select(d => Loc.T("Department head: ") + d.DepartmentName).ToListAsync(ct));
        result.AddRange(await db.BranchSites.Where(b => b.CompanyId == CompanyId && b.SiteManagerId == id && b.DeletedAt == null).Select(b => Loc.T("Site manager: ") + b.SiteName).ToListAsync(ct));
        return result;
    }

    public async Task ExitAsync(LifecycleInput input, bool noticeOnly, CancellationToken ct) => await TransactionAsync(async () =>
    {
        var e = await EmployeeAsync(input.EmployeeId, input.RowVersion, ct);
        var today = await TodayAsync(ct);
        if (!e.IsActive) throw new EmployeeRuleException(Loc.T("This employee has already left."));
        if (!input.NoticeDate.HasValue || !input.LastWorkingDate.HasValue || input.NoticeDate < e.DateOfJoining || input.NoticeDate > today || input.LastWorkingDate < input.NoticeDate)
            throw new EmployeeRuleException(Loc.T("Enter a notice date from hire date through today and a last working date on or after notice."));
        var type = await ValidateReferenceAsync(input.ExitTypeId, "EXIT_TYPE", ct);
        await ValidateReferenceAsync(input.ReasonId, "EXIT_REASON", ct);
        var statusCode = type.ValueCode switch { "RESIGNATION" => "RESIGNED", "TERMINATION" => "TERMINATED", _ => "ENDED" };
        if (!noticeOnly)
        {
            if (input.LastWorkingDate > today)
                throw new EmployeeRuleException(
                    Loc.T("The last working date is {0}. Save the notice period now, then complete the exit on or after that date.", $"{input.LastWorkingDate:dd MMM yyyy}")
                    + " " + Loc.T("To complete the exit today, change the last working date to today only if that is the employee's actual last day."));
            var reports = await db.Employees.CountAsync(r => r.CompanyId == CompanyId && r.SuperiorId == e.Id && r.Id != input.SuccessorId && r.IsActive && r.DeletedAt == null, ct);
            if (reports > 0 || await db.Departments.AnyAsync(d => d.DepartmentHeadId == e.Id && d.DeletedAt == null, ct)
                || await db.BranchSites.AnyAsync(b => b.SiteManagerId == e.Id && b.DeletedAt == null, ct))
                throw new EmployeeRuleException(Loc.T("Reassign all subordinates, department-head and site-manager responsibilities before finalizing the exit."));
            Employee? successor = null;
            if (e.SuperiorId == null)
            {
                var otherActiveEmployees = await db.Employees
                    .Where(s => s.CompanyId == CompanyId && s.Id != e.Id && s.IsActive && s.DeletedAt == null)
                    .ToListAsync(ct);
                if (otherActiveEmployees.Any(s => s.SuperiorId == null))
                    throw new EmployeeRuleException(Loc.T("Resolve the company's multiple top-level employee records before appointing a successor."));
                if (otherActiveEmployees.Count > 0)
                    successor = otherActiveEmployees.SingleOrDefault(s => s.Id == input.SuccessorId)
                        ?? throw new EmployeeRuleException(Loc.T("Name an active successor for the company leader before finalizing exit."));
            }
            else if (await db.Employees.AnyAsync(r => r.SuperiorId == e.Id && r.IsActive && r.DeletedAt == null, ct))
                throw new EmployeeRuleException(Loc.T("Reassign all subordinates before finalizing exit."));
            await CloseAssignmentAsync(e, input.LastWorkingDate.Value, ct);
            e.IsActive = false;
            e.StatusId = await ReferenceAsync("EMPLOYMENT_STATUS", statusCode, ct); Touch(e);
            await db.SaveChangesAsync(ct);
            if (successor != null)
            {
                successor.SuperiorId = null;
                await SyncAssignmentSuperiorAsync(successor, null, today, "Company leader succession", ct);
                Touch(successor);
                audit.Record("EmployeeAssignment", AuditAction.Update, successor.Id, "Company leader successor appointed.", new { predecessorId = e.Id });
            }
            foreach (var user in await db.Users.Where(u => u.EmployeeId == e.Id && u.DeletedAt == null).ToListAsync(ct))
            { user.IsActive = false; user.UpdatedAt = DateTimeOffset.UtcNow; user.UpdatedBy = Actor; }
        }
        else { e.StatusId = await ReferenceAsync("EMPLOYMENT_STATUS", "NOTICE", ct); e.IsActive = true; }
        e.ResignationDate = input.NoticeDate; e.LastWorkingDate = input.LastWorkingDate; Touch(e);
        var pendingExits = await db.EmployeeExits.Where(x => x.EmployeeId == e.Id && x.CompletedAt == null && x.DeletedAt == null).Take(2).ToListAsync(ct);
        if (pendingExits.Count > 1) throw new EmployeeRuleException(Loc.T("This employee has multiple unfinished exit records. Ask HR to reconcile them before continuing."));
        var pending = pendingExits.SingleOrDefault();
        if (pending == null) { pending = new EmployeeExit { EmployeeId = e.Id, CreatedAt = DateTimeOffset.UtcNow, CreatedBy = Actor }; db.EmployeeExits.Add(pending); }
        pending.ExitTypeId = type.Id; pending.ExitReasonId = input.ReasonId; pending.NoticeDate = input.NoticeDate; pending.LastWorkingDate = input.LastWorkingDate;
        pending.InterviewNotes = input.Remarks; pending.UpdatedAt = DateTimeOffset.UtcNow; pending.UpdatedBy = Actor;
        pending.CompletedAt = noticeOnly ? null : DateTimeOffset.UtcNow;
        audit.Record("EmployeeExit", AuditAction.Update, e.Id, noticeOnly ? "Employee notice recorded." : "Employee exit finalized and linked logins disabled.", new { input.NoticeDate, input.LastWorkingDate, input.ExitTypeId });
        return true;
    }, ct);

    public async Task<DateOnly> EarliestReactivationDateAsync(Employee employee, CancellationToken ct)
    {
        if (employee.IsActive) return employee.DateOfJoining;

        var completedAt = await db.EmployeeExits.AsNoTracking()
            .Where(exit => exit.EmployeeId == employee.Id && exit.CompletedAt.HasValue && exit.DeletedAt == null)
            .OrderByDescending(exit => exit.CompletedAt)
            .Select(exit => exit.CompletedAt)
            .FirstOrDefaultAsync(ct);

        var earliest = employee.LastWorkingDate ?? employee.DateOfJoining;
        if (completedAt is { } timestamp)
        {
            var zone = companyTime is null ? TimeZoneInfo.Utc : await companyTime.GetTimeZoneAsync(ct);
            var completedDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timestamp, zone).DateTime);
            if (completedDate > earliest) earliest = completedDate;
        }

        return earliest > employee.DateOfJoining ? earliest : employee.DateOfJoining;
    }

    public async Task ReactivateAsync(LifecycleInput input, CancellationToken ct)
    {
        var (employeeId, companyId) = await TransactionAsync(async () =>
        {
            var e = await EmployeeAsync(input.EmployeeId, input.RowVersion, ct);
            var today = await TodayAsync(ct);
            var status = await db.ReferenceValues.Where(r => r.Id == e.StatusId).Select(r => r.ValueCode).SingleOrDefaultAsync(ct);
            if (e.IsActive && status != "NOTICE") throw new EmployeeRuleException(Loc.T("Only employees on notice or employees who left can be reactivated."));
            if (input.EffectiveDate > today)
                throw new EmployeeRuleException(Loc.T("The reactivation date cannot be after today ({0}).", today.ToString("dd MMM yyyy")));
            var earliest = await EarliestReactivationDateAsync(e, ct);
            if (input.EffectiveDate < earliest)
                throw new EmployeeRuleException(Loc.T("The earliest valid reactivation date is {0}.", earliest.ToString("dd MMM yyyy")));
            await ValidateReferenceAsync(input.ReasonId, "EMPLOYEE_CHANGE_REASON", ct);
            var p = await ValidateAssignmentAsync(e.Id, new(input.BranchId, input.PositionId, input.SuperiorId), true, ct);
            if (await HeadcountWarningAsync(p.Id, e.Id, ct) is { } warning && !input.AcknowledgeWarning)
                throw new EmployeeRuleException(warning + " " + Loc.T("Confirm the warning to continue."));
            await CloseAssignmentAsync(e, input.EffectiveDate.AddDays(-1), ct);
            e.BranchId = input.BranchId; e.PositionId = p.Id; e.DepartmentId = p.DepartmentId; e.JobGradeId = p.JobGradeId; e.SuperiorId = input.SuperiorId;
            e.StatusId = await ReferenceAsync("EMPLOYMENT_STATUS", e.ConfirmationDate.HasValue ? "CONFIRMED" : "PROBATION", ct);
            e.IsActive = true; e.ResignationDate = null; e.LastWorkingDate = null; Touch(e);
            OpenAssignment(e, input.EffectiveDate, input.ReasonId, input.Remarks);
            foreach (var pending in await db.EmployeeExits.Where(x => x.EmployeeId == e.Id && x.CompletedAt == null && x.DeletedAt == null).ToListAsync(ct))
            { pending.DeletedAt = DateTimeOffset.UtcNow; pending.UpdatedAt = DateTimeOffset.UtcNow; pending.UpdatedBy = Actor; }
            // Login re-enablement stays an explicit account administration decision.
            audit.Record("Employee", AuditAction.Update, e.Id, "Employee reactivated; account access must be reviewed separately.", new { input.EffectiveDate, input.ReasonId });

            return (e.Id, e.CompanyId);
        }, ct);

        if (courseAccess is not null)
        {
            try
            {
                await courseAccess.AutoEnrollEmployeeAsync(employeeId, companyId, ct);
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Failed to auto-enrol employee {EmployeeId} in company {CompanyId} after reactivation.", employeeId, companyId);
            }
        }
    }
}
