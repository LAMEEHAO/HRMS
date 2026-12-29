using HrmsLogin.Services.Localization;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class AssetClearanceInput
{
    public long ExitId { get; set; }
    public long AssignmentId { get; set; }
    public string? Version { get; set; }
    public string? ExitVersion { get; set; }
    public string? AssignmentVersion { get; set; }
    public string? AssetVersion { get; set; }
    public DateOnly Date { get; set; }
    [StringLength(500)] public string? Condition { get; set; }
    [StringLength(2000)] public string? Notes { get; set; }
    public string Outcome { get; set; } = "AVAILABLE";
}

public sealed class ClearanceExit
{
    public required EmployeeExit Exit { get; init; }
    public required Employee Employee { get; init; }
    public AssetExitClearance? Clearance { get; init; }
    public bool ReviewRequired { get; init; }
    public string Status => Clearance?.Status == "COMPLETED" && (ReviewRequired || !Exit.RowVersion.SequenceEqual(Clearance.CompletedExitVersion ?? []))
        ? "REVIEW_REQUIRED" : Clearance?.Status ?? "NOT_STARTED";
}
public sealed record ClearanceItem(AssetAssignment Assignment, CompanyAsset Asset, AssetExitClearanceItem? Review)
{
    public string State => Assignment.ReturnDate.HasValue
        ? Review?.Resolution is "RETURNED" or "RESOLVED" or "DAMAGED" ? Review.Resolution
            : Asset.Status=="LOST" ? Review?.Resolution=="WAIVED"?"WAIVED":"MISSING" : Asset.Status=="DAMAGED"?"DAMAGED":"RETURNED"
        : Review?.Resolution is "MISSING" or "WAIVED" ? Review.Resolution : "PENDING";
    public bool Outstanding => State is "PENDING" or "MISSING" or "DAMAGED";
}
public sealed record ClearanceDetail(ClearanceExit Case, IReadOnlyList<ClearanceItem> Items, bool CurrentExit, bool ForeignAssets, bool OwnCase)
{
    public bool NeedsReview => Case.Clearance?.Status == "COMPLETED" && (Case.ReviewRequired ||
        !Case.Exit.RowVersion.SequenceEqual(Case.Clearance.CompletedExitVersion ?? []) || Items.Any(i=>i.Outstanding) || ForeignAssets);
    public string Status => NeedsReview ? "REVIEW_REQUIRED" : Case.Clearance?.Status ?? "NOT_STARTED";
}
public sealed record ClearanceReturnProgress(int Returned, int Total);

/// <summary>Company-scoped custody clearance. Never updates employment or payroll records.</summary>
public sealed class AssetExitClearanceService(HrmsDbContext db, INavigationPermissionService navigation,
    IHttpContextAccessor http, ICurrentCompanyContext company, ICompanyTimeService time, IHrmsAuditWriter audit)
{
    public const string Slug = "asset-exit-clearance";
    private ClaimsPrincipal User => http.HttpContext?.User ?? new();
    public long CompanyId => company.RequireCompanyId();
    private long Actor => long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : throw new UnauthorizedAccessException();

    public async Task<ModuleAccess> AccessAsync(CancellationToken ct = default)
    {
        if (User.Identity?.IsAuthenticated != true || !await db.Users.AsNoTracking().AnyAsync(u=>u.Id==Actor && u.IsActive && u.DeletedAt==null && u.LockedAt==null,ct))
            throw new UnauthorizedAccessException();
        var access = await navigation.GetModuleAccessAsync(User, Slug, ct);
        // Custody decisions need company-wide visibility. SELF/TEAM must not expose an exit case.
        if (access == null || access.DataScope is not ("COMPANY" or "ORGANIZATION")) throw new UnauthorizedAccessException();
        return access;
    }

    public IQueryable<ClearanceExit> Exits
    {
      get
      {
        // One set-based SQL query, including status filtering before count/paging. Match DetailAsync's
        // snapshot/current-exit assignment rules; never issue one detail query per register row.
        // SQL Server's explicit UTC conversion preserves legacy offset timestamps; EF does not
        // translate DateOnly.FromDateTime(DateTimeOffset.UtcDateTime) in this correlated query.
        var outstanding = db.Database.SqlQuery<long>($"""
            SELECT c.id AS [Value]
            FROM dbo.asset_exit_clearances c
            JOIN dbo.employee_exits departure ON departure.id=c.employee_exit_id
            JOIN dbo.employees staff ON staff.id=departure.employee_id
            JOIN dbo.asset_assignments assignment ON assignment.employee_id=staff.id
            JOIN dbo.assets asset ON asset.id=assignment.asset_id
            LEFT JOIN dbo.asset_exit_clearance_items review ON review.clearance_id=c.id AND review.assignment_id=assignment.id
            WHERE c.company_id={CompanyId} AND staff.company_id={CompanyId} AND staff.deleted_at IS NULL
              AND (review.id IS NOT NULL OR (departure.deleted_at IS NULL AND departure.last_working_date IS NOT NULL
                   AND staff.last_working_date=departure.last_working_date
                   AND NOT EXISTS(SELECT 1 FROM dbo.employee_exits later WHERE later.employee_id=staff.id AND later.deleted_at IS NULL AND later.id>departure.id)
                   AND (assignment.return_date IS NULL OR assignment.return_date >= COALESCE(departure.notice_date,CONVERT(date,SWITCHOFFSET(departure.created_at,'+00:00'))))))
              AND ((asset.company_id<>{CompanyId} AND assignment.return_date IS NULL)
                OR (asset.company_id={CompanyId} AND
                   ((assignment.return_date IS NULL AND (review.id IS NULL OR review.resolution<>'WAIVED'))
                    OR (assignment.return_date IS NOT NULL AND
                       (review.resolution='DAMAGED' OR
                        ((review.id IS NULL OR review.resolution NOT IN('RETURNED','RESOLVED','DAMAGED')) AND
                         ((asset.status='LOST' AND (review.id IS NULL OR review.resolution<>'WAIVED')) OR (asset.status<>'LOST' AND asset.status='DAMAGED'))))))))
            """);
        return
        from exit in db.Set<EmployeeExit>().AsNoTracking()
        join employee in db.Employees.AsNoTracking() on exit.EmployeeId equals employee.Id
        join clearance in db.Set<AssetExitClearance>().AsNoTracking() on exit.Id equals clearance.EmployeeExitId into cases
        from clearance in cases.DefaultIfEmpty()
        where employee.CompanyId==CompanyId && employee.DeletedAt==null && (exit.DeletedAt==null || clearance!=null) &&
            (clearance==null || clearance.CompanyId==CompanyId)
        select new ClearanceExit{Exit=exit,Employee=employee,Clearance=clearance,
            ReviewRequired=clearance != null && clearance.Status == "COMPLETED" &&
                (clearance.CompletedExitVersion == null || clearance.CompletedExitVersion != exit.RowVersion || outstanding.Contains(clearance.Id))};
      }
    }

    internal async Task<Dictionary<long, ClearanceReturnProgress>> ReturnProgressAsync(IReadOnlyList<ClearanceExit> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var exits = db.Set<EmployeeExit>().AsNoTracking();
        var currentCandidates = rows.Where(row => row.Exit.DeletedAt == null && row.Exit.LastWorkingDate.HasValue
            && row.Employee.LastWorkingDate == row.Exit.LastWorkingDate).Select(row => row.Exit.Id).ToArray();
        var currentIds = (await exits.Where(exit => currentCandidates.Contains(exit.Id)
            && !exits.Any(later => later.EmployeeId == exit.EmployeeId && later.DeletedAt == null && later.Id > exit.Id))
            .Select(exit => exit.Id).ToListAsync(ct)).ToHashSet();
        var clearanceIds = rows.Where(row => row.Clearance != null).Select(row => row.Clearance!.Id).ToArray();
        var reviews = await db.Set<AssetExitClearanceItem>().AsNoTracking()
            .Where(item => clearanceIds.Contains(item.ClearanceId))
            .Select(item => new { item.ClearanceId, item.AssignmentId }).ToListAsync(ct);
        var snapshots = reviews.ToLookup(item => item.ClearanceId, item => item.AssignmentId);
        var savedIds = reviews.Select(item => item.AssignmentId).Distinct().ToArray();
        var currentRows = rows.Where(row => currentIds.Contains(row.Exit.Id)).ToList();
        var employeeIds = currentRows.Select(row => row.Employee.Id).Distinct().ToArray();
        static DateOnly Notice(ClearanceExit row) => row.Exit.NoticeDate ?? DateOnly.FromDateTime(row.Exit.CreatedAt.UtcDateTime);
        var earliest = currentRows.Count > 0 ? currentRows.Min(Notice) : DateOnly.MaxValue;
        var assignments = await (from assignment in db.Set<AssetAssignment>().AsNoTracking()
            join asset in db.Set<CompanyAsset>().AsNoTracking() on assignment.AssetId equals asset.Id
            where asset.CompanyId == CompanyId && (savedIds.Contains(assignment.Id) ||
                (employeeIds.Contains(assignment.EmployeeId) && (assignment.ReturnDate == null || assignment.ReturnDate >= earliest)))
            select new { assignment.Id, assignment.EmployeeId, assignment.ReturnDate }).ToListAsync(ct);
        var byEmployee = assignments.ToLookup(item => item.EmployeeId);
        var progress = new Dictionary<long, ClearanceReturnProgress>();
        foreach (var row in rows)
        {
            var saved = snapshots[row.Clearance?.Id ?? 0].ToHashSet();
            var current = currentIds.Contains(row.Exit.Id);
            var notice = Notice(row);
            var items = byEmployee[row.Employee.Id].Where(item => saved.Contains(item.Id)
                || (current && (item.ReturnDate == null || item.ReturnDate >= notice))).ToList();
            if (items.Count > 0)
                progress[row.Exit.Id] = new(items.Count(item => item.ReturnDate.HasValue), items.Count);
        }
        return progress;
    }

    public async Task<ClearanceDetail> DetailAsync(long exitId, CancellationToken ct = default)
    {
        await AccessAsync(ct);
        var row = await Exits.SingleOrDefaultAsync(x=>x.Exit.Id==exitId,ct) ?? throw new AssetRuleException(Loc.T("Exit record is unavailable in this company."));
        var current = row.Exit.DeletedAt==null && row.Exit.LastWorkingDate.HasValue && row.Employee.LastWorkingDate==row.Exit.LastWorkingDate &&
            !await db.Set<EmployeeExit>().AnyAsync(x=>x.EmployeeId==row.Employee.Id && x.DeletedAt==null && x.Id>exitId,ct);
        var reviews = row.Clearance==null ? [] : await db.Set<AssetExitClearanceItem>().AsNoTracking().Where(i=>i.ClearanceId==row.Clearance.Id).ToListAsync(ct);
        var saved = reviews.Select(i=>i.AssignmentId).ToArray();
        var fromDate = row.Exit.NoticeDate ?? DateOnly.FromDateTime(row.Exit.CreatedAt.UtcDateTime);
        // Keep snapshots of older exits; do not attach a rehire's assets to an old departure.
        var assignments = db.Set<AssetAssignment>().AsNoTracking().Where(a=>a.EmployeeId==row.Employee.Id &&
            (saved.Contains(a.Id) || (current && (a.ReturnDate==null || a.ReturnDate>=fromDate))));
        var joined = await (from assignment in assignments join asset in db.Set<CompanyAsset>().AsNoTracking() on assignment.AssetId equals asset.Id
            select new {assignment,asset}).ToListAsync(ct);
        var foreign = joined.Any(x=>x.asset.CompanyId!=CompanyId && x.assignment.ReturnDate==null);
        var items = joined.Where(x=>x.asset.CompanyId==CompanyId).OrderBy(x=>x.assignment.ReturnDate.HasValue).ThenBy(x=>x.asset.Code)
            .Select(x=>new ClearanceItem(x.assignment,x.asset,reviews.SingleOrDefault(i=>i.AssignmentId==x.assignment.Id))).ToList();
        var own=await db.Users.AsNoTracking().AnyAsync(u=>u.Id==Actor && u.EmployeeId==row.Employee.Id,ct);
        return new(row,items,current,foreign,own);
    }

    // Called within the employment exit transaction. This registers custody work
    // for the asset team without granting the exit actor permission to resolve it.
    internal static async Task OpenForFinalizedExitAsync(
        HrmsDbContext db, IHrmsAuditWriter audit, Employee employee, EmployeeExit exit, long? actor, CancellationToken ct)
    {
        var fromDate = exit.NoticeDate ?? DateOnly.FromDateTime(exit.CreatedAt.UtcDateTime);
        var assignments = await (
            from assignment in db.Set<AssetAssignment>().AsNoTracking()
            join asset in db.Set<CompanyAsset>().AsNoTracking() on assignment.AssetId equals asset.Id
            where assignment.EmployeeId == employee.Id &&
                (assignment.ReturnDate == null ||
                    (asset.CompanyId == employee.CompanyId && assignment.ReturnDate >= fromDate &&
                        (asset.Status == "LOST" || asset.Status == "DAMAGED")))
            select new { Assignment = assignment, Asset = asset }).ToListAsync(ct);
        if (assignments.Count == 0) return;

        var clearance = exit.Id == 0 ? null : await db.Set<AssetExitClearance>().SingleOrDefaultAsync(
            row => row.EmployeeExitId == exit.Id, ct);
        if (clearance is not null && clearance.CompanyId != employee.CompanyId)
            throw new EmployeeRuleException(Loc.T("Exit record is unavailable in this company."));

        var isNew = clearance is null;
        if (clearance is null)
        {
            if (actor is not long userId) throw new UnauthorizedAccessException();
            if (exit.Id == 0) await db.SaveChangesAsync(ct);
            var now = DateTimeOffset.UtcNow;
            clearance = new AssetExitClearance
            {
                CompanyId = employee.CompanyId, EmployeeExitId = exit.Id,
                CreatedBy = userId, CreatedAt = now, UpdatedAt = now
            };
            db.Add(clearance);
            await db.SaveChangesAsync(ct);
            audit.Record("AssetExitClearance", AuditAction.Create, clearance.Id, "Exit clearance: start",
                new { employeeId = employee.Id, exitId = exit.Id, companyId = employee.CompanyId, automatic = true });
        }

        HashSet<long> captured = isNew ? [] : (await db.Set<AssetExitClearanceItem>().AsNoTracking()
            .Where(item => item.ClearanceId == clearance.Id).Select(item => item.AssignmentId).ToListAsync(ct)).ToHashSet();
        foreach (var row in assignments)
            if (row.Asset.CompanyId == employee.CompanyId && !captured.Contains(row.Assignment.Id))
                db.Add(new AssetExitClearanceItem
                {
                    ClearanceId = clearance.Id, AssignmentId = row.Assignment.Id,
                    Resolution = new ClearanceItem(row.Assignment, row.Asset, null).State
                });
    }

    public async Task SaveAsync(string action, AssetClearanceInput input, CancellationToken ct = default)
    {
        Validator.ValidateObject(input,new ValidationContext(input),true);
        Demand(await AccessAsync(ct),action);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            // Recheck account and module rights inside the write transaction.
            Demand(await AccessAsync(ct),action);
            var detail = await DetailAsync(input.ExitId,ct);
            if (!detail.CurrentExit) throw new AssetRuleException(Loc.T("This exit was cancelled or superseded. It is read-only."));
            Version(detail.Case.Exit.RowVersion,input.ExitVersion);
            var ownEmployee = await db.Users.Where(u=>u.Id==Actor).Select(u=>u.EmployeeId).SingleAsync(ct);
            if (ownEmployee==detail.Case.Employee.Id) throw new AssetRuleException(Loc.T("You cannot process your own asset exit clearance. Ask another authorized administrator."));
            var clearance = await db.Set<AssetExitClearance>().SingleOrDefaultAsync(x=>x.EmployeeExitId==input.ExitId,ct);
            if (action=="start")
            {
                if (clearance!=null) throw new AssetRuleException(Loc.T("Clearance already exists. Open the existing case."));
                clearance = new(){CompanyId=CompanyId,EmployeeExitId=input.ExitId,CreatedBy=Actor,CreatedAt=DateTimeOffset.UtcNow,UpdatedAt=DateTimeOffset.UtcNow};
                db.Add(clearance); await db.SaveChangesAsync(ct);
            }
            else
            {
                if (clearance==null) throw new AssetRuleException(Loc.T("Start the clearance first."));
                Version(clearance.RowVersion,input.Version);
                if (action=="reopen")
                {
                    if (clearance.Status!="COMPLETED") throw new AssetRuleException(Loc.T("This clearance is already open."));
                    Required(input.Notes, Loc.T("Explain why the clearance is being reopened."));
                    clearance.Status="OPEN";clearance.CompletedAt=null;clearance.CompletedBy=null;clearance.CompletedExitVersion=null;clearance.CompletionNote=null;
                }
                else if (clearance.Status!="OPEN") throw new AssetRuleException(Loc.T("Reopen this clearance before making changes."));
            }
            var oldStatus = detail.Status;
            // Capture every current assignment, including assets issued after the case was opened.
            foreach (var item in detail.Items.Where(i=>i.Review==null))
                db.Add(new AssetExitClearanceItem{ClearanceId=clearance.Id,AssignmentId=item.Assignment.Id,
                    Resolution=item.State});
            await db.SaveChangesAsync(ct);
            // Reconcile physical returns recorded through the normal asset page, without copying custody history.
            foreach(var item in detail.Items.Where(i=>i.Assignment.ReturnDate!=null && i.Review?.Resolution is "PENDING" or "MISSING" or "WAIVED"))
            {
                var review=await db.Set<AssetExitClearanceItem>().SingleAsync(i=>i.Id==item.Review!.Id,ct);
                if(item.Asset.Status=="LOST")
                {
                    // Historical Assignments & Returns could close a lost assignment. Never infer a physical receipt.
                    if(review.Resolution!="WAIVED")review.Resolution="MISSING";
                }
                else{review.Resolution=item.Asset.Status=="DAMAGED"?"DAMAGED":"RETURNED";review.ReviewedAt=null;review.ReviewedBy=null;}
            }
            if (action is "return" or "missing" or "waive" or "resolve")
            {
                var item = detail.Items.SingleOrDefault(i=>i.Assignment.Id==input.AssignmentId) ?? throw new AssetRuleException(Loc.T("Assignment is not part of this employee's clearance."));
                var assignment = await db.Set<AssetAssignment>().SingleAsync(x=>x.Id==input.AssignmentId,ct);
                var asset = await db.Set<CompanyAsset>().SingleAsync(x=>x.Id==assignment.AssetId && x.CompanyId==CompanyId,ct);
                Version(assignment.RowVersion,input.AssignmentVersion);Version(asset.RowVersion,input.AssetVersion);
                var review = await db.Set<AssetExitClearanceItem>().SingleAsync(x=>x.ClearanceId==clearance.Id && x.AssignmentId==assignment.Id,ct);
                var before = new {Status=review.Resolution,AssetStatus=asset.Status,assignment.ReturnDate};
                if (action=="return")
                {
                    if (assignment.ReturnDate!=null) throw new AssetRuleException(Loc.T("This assignment has already been returned."));
                    if (asset.DeletedAt!=null) throw new AssetRuleException(Loc.T("Restore the asset record before receiving it."));
                    if (input.Outcome is not ("AVAILABLE" or "DAMAGED")) throw new AssetRuleException(Loc.T("Select Good or Damaged for a physical return."));
                    var today=await time.GetTodayAsync(ct);
                    if (input.Date==default || input.Date>today || input.Date<assignment.AssignedDate) throw new AssetRuleException(Loc.T("Return date must fall between assignment and today."));
                    var assetBefore = AssetAudit.Snapshot(asset);
                    AssetService.RecordReturn(assignment,asset,input.Date,Required(input.Condition, Loc.T("Describe the returned condition.")),Actor,input.Notes,input.Outcome);
                    review.Resolution=input.Outcome=="DAMAGED"?"DAMAGED":"RETURNED";review.ReviewedAt=null;review.ReviewedBy=null;
                    audit.Record("Asset",AuditAction.Update,asset.Id,"Asset management: exit clearance return",
                        new {clearanceId=clearance.Id,assignmentId=assignment.Id,action="return",
                            changes=AssetAudit.Changes(assetBefore,asset,false).Concat(
                                AssetAudit.CustodyChanges(detail.Case.Employee,assignment.EmployeeId,input.Date,assigning:false)),
                            outcome="Succeeded"});
                }
                else if (action=="missing")
                {
                    if (assignment.ReturnDate!=null || review.Resolution=="WAIVED") throw new AssetRuleException(Loc.T("This item is already returned or approved as an exception."));
                    Required(input.Notes, Loc.T("Explain which item is missing and the follow-up taken."));review.Resolution="MISSING";review.ReviewedAt=null;review.ReviewedBy=null;
                }
                else
                {
                    if (action=="waive" && ((assignment.ReturnDate!=null && asset.Status!="LOST") || review.Resolution!="MISSING")) throw new AssetRuleException(Loc.T("Only a reported missing item can receive an exception approval."));
                    if (action=="resolve" && (assignment.ReturnDate==null || review.Resolution!="DAMAGED")) throw new AssetRuleException(Loc.T("Only a damaged return can be acknowledged."));
                    Required(input.Notes, Loc.T("Record the approved resolution. This does not authorize a payroll deduction."));
                    review.Resolution=action=="waive"?"WAIVED":"RESOLVED";review.ReviewedBy=Actor;review.ReviewedAt=DateTimeOffset.UtcNow;
                    if(action=="waive"){asset.Status="LOST";asset.UpdatedAt=DateTimeOffset.UtcNow;
                        audit.Record("Asset",AuditAction.Update,asset.Id,"Asset management: missing asset exception approved",new {clearanceId=clearance.Id,before=new{Status=item.Asset.Status},after=new{asset.Status},outcome="Succeeded"});}
                    // A missing assignment deliberately stays OPEN: no physical return is fabricated.
                }
                review.Notes=input.Notes?.Trim();
                audit.Record("AssetExitClearanceItem",AuditAction.Update,review.Id,$"Exit clearance: {action}",
                    new{clearanceId=clearance.Id,employeeId=detail.Case.Employee.Id,assignmentId=assignment.Id,before,after=new{Status=review.Resolution,AssetStatus=asset.Status,assignment.ReturnDate},reason=review.Notes,outcome="Succeeded"});
            }
            await db.SaveChangesAsync(ct);
            if (action=="complete")
            {
                var fresh=await DetailAsync(input.ExitId,ct);
                if (fresh.ForeignAssets || fresh.Items.Any(i=>i.Outstanding)) throw new AssetRuleException(Loc.T("Return all assets or approve each missing/damaged exception before completing clearance."));
                Required(input.Notes, Loc.T("Enter a completion summary."));clearance.Status="COMPLETED";clearance.CompletedAt=DateTimeOffset.UtcNow;
                clearance.CompletedBy=Actor;clearance.CompletionNote=input.Notes!.Trim();clearance.CompletedExitVersion=detail.Case.Exit.RowVersion.ToArray();
            }
            clearance.UpdatedAt=DateTimeOffset.UtcNow;
            // Item actions already have one item event; do not duplicate them as header events.
            if (action is "start" or "complete" or "reopen") audit.Record("AssetExitClearance",action=="start"?AuditAction.Create:AuditAction.Update,clearance.Id,
                $"Exit clearance: {action}",new{employeeId=detail.Case.Employee.Id,exitId=input.ExitId,before=new{Status=oldStatus},after=new{clearance.Status},reason=input.Notes,outcome="Succeeded"});
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        });
    }

    private static string Required(string? value,string message)=>!string.IsNullOrWhiteSpace(value)?value.Trim():throw new AssetRuleException(message);
    private static void Demand(ModuleAccess access,string action)
    {
        if(!(action switch {"start"=>access.CanCreate,"return" or "missing"=>access.CanEdit,
            "waive" or "resolve" or "complete" or "reopen"=>access.CanApprove,_=>false}))throw new UnauthorizedAccessException();
    }
    private static void Version(byte[] actual,string? version)
    {
        byte[] supplied;try{supplied=Convert.FromBase64String(version??"");}catch(FormatException){throw new AssetRuleException(Loc.T("Refresh the page before saving."));}
        if(!actual.SequenceEqual(supplied))throw new AssetRuleException(Loc.T("This record has changed. Refresh the page before saving."));
    }
}
