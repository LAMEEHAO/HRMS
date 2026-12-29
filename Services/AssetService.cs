using HrmsLogin.Services.Localization;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class AssetRuleException(string message) : Exception(message);
public sealed class AssetInput
{
    public long Id { get; set; }
    public string? RowVersion { get; set; }
    public long CategoryId { get; set; }
    public long? BranchId { get; set; }
    [StringLength(200)] public string? Name { get; set; }
    [StringLength(100)] public string? Brand { get; set; }
    [StringLength(100)] public string? Model { get; set; }
    [StringLength(150)] public string? SerialNumber { get; set; }
    [StringLength(40)] public string? PlateNumber { get; set; }
    public DateOnly? PurchaseDate { get; set; }
    [Range(0,999999999999.99)] public decimal? PurchaseCost { get; set; }
    public DateOnly? WarrantyExpiryDate { get; set; }
    [StringLength(2000)] public string? Notes { get; set; }
    public long? EmployeeId { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly? ExpectedReturnDate { get; set; }
    [StringLength(500)] public string? Condition { get; set; }
    public string? Outcome { get; set; } = "AVAILABLE";
    [StringLength(100)] public string? MaintenanceType { get; set; }
    [StringLength(200)] public string? Provider { get; set; }
    public DateOnly? ServiceDate { get; set; }
    [Range(0,999999999999.99)] public decimal? Cost { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class AssetService(HrmsDbContext db, INavigationPermissionService navigation,
    IHttpContextAccessor http, ICurrentCompanyContext company, ICompanyTimeService time)
{
    public static readonly IReadOnlyDictionary<string,string> Sections = new Dictionary<string,string>
    {
        ["asset-dashboard"]="Overview", ["assets"]="Asset register",
        ["asset-assignments"]="Assignments & Returns", ["asset-maintenance"]="Maintenance",
        ["asset-setup"]="Settings", ["my-assets"]="My Assets", ["team-assets"]="Team Assets"
    };
    public static readonly string[] Statuses = ["AVAILABLE","ASSIGNED","UNDER_MAINTENANCE","DAMAGED","LOST","RETIRED","DISPOSED"];
    public long CompanyId => company.RequireCompanyId();
    private ClaimsPrincipal User => http.HttpContext?.User ?? new();
    private long Actor => long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id) ? id : throw new AssetRuleException(Loc.T("Sign in again."));
    public IQueryable<CompanyAsset> CompanyAssets => db.Set<CompanyAsset>().Where(a=>a.CompanyId==CompanyId && a.DeletedAt==null);

    public async Task<ModuleAccess> AccessAsync(string section,CancellationToken ct)
    {
        if(!Sections.ContainsKey(section)) throw new UnauthorizedAccessException();
        return await navigation.GetModuleAccessAsync(User,section,ct) ?? throw new UnauthorizedAccessException();
    }

    public async Task<List<long>?> EmployeeScopeAsync(ModuleAccess access,CancellationToken ct)
    {
        if(access.DataScope is "COMPANY" or "ORGANIZATION")return null;
        var self=await db.Users.Where(u=>u.Id==Actor && u.DeletedAt==null && u.IsActive).Select(u=>u.EmployeeId).SingleOrDefaultAsync(ct);
        var employee=await db.Employees.AsNoTracking().SingleOrDefaultAsync(e=>e.Id==self && e.CompanyId==CompanyId && e.DeletedAt==null,ct);
        if(employee==null)return [];
        if(access.DataScope=="SELF")return [employee.Id];
        if(access.DataScope=="TEAM")
        {
            var staff=await db.Employees.AsNoTracking().Where(e=>e.CompanyId==CompanyId && e.DeletedAt==null).Select(e=>new {e.Id,e.SuperiorId}).ToListAsync(ct);
            var result=new HashSet<long>();var visited=new HashSet<long>{employee.Id};var queue=new Queue<long>();queue.Enqueue(employee.Id);
            while(queue.TryDequeue(out var parent))foreach(var child in staff.Where(e=>e.SuperiorId==parent))if(visited.Add(child.Id)){result.Add(child.Id);queue.Enqueue(child.Id);}
            return result.ToList();
        }
        return []; // Unknown scopes fail closed.
    }

    public IQueryable<CompanyAsset> VisibleAssets(List<long>? scope)
    {
        var query=CompanyAssets.AsNoTracking();
        return scope==null?query:query.Where(a=>db.Set<AssetAssignment>().Any(x=>x.AssetId==a.Id && x.ReturnDate==null && scope.Contains(x.EmployeeId)));
    }

    public async Task<long> SaveAsync(string section,string action,AssetInput input,CancellationToken ct)
    {
        var access=await AccessAsync(section,ct);
        if(await EmployeeScopeAsync(access,ct) is not null)throw new UnauthorizedAccessException();
        var allowed=action switch
        {
            "create"=>section=="assets" && access.CanCreate,
            "edit"=>section=="assets" && access.CanEdit,
            "archive"=>section=="assets" && access.CanDelete,
            "status"=>section=="assets" && access.CanEdit,
            "assign"=>section=="asset-assignments" && access.CanCreate,
            "return"=>section=="asset-assignments" && access.CanEdit,
            "maintain"=>section=="asset-maintenance" && access.CanCreate,
            "start" or "complete" or "cancel"=>section=="asset-maintenance" && access.CanEdit,
            "category"=>section=="asset-setup" && (input.Id==0?access.CanCreate:access.CanEdit),
            "delete-category"=>section=="asset-setup" && access.CanDelete,
            _=>false
        };
        if(!allowed)throw new UnauthorizedAccessException();
        Validator.ValidateObject(input,new ValidationContext(input),true);
        var today=await time.GetTodayAsync(ct);
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            // Support an existing transaction for integration checks and composed asset workflows.
            var ownsTransaction=db.Database.CurrentTransaction==null;
            await using var tx=ownsTransaction?await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct):null;
            long id;
            if(action is "category" or "delete-category")
            {
                var category=input.Id==0?new AssetCategory{CompanyId=CompanyId,CreatedAt=DateTimeOffset.UtcNow}:
                    await db.Set<AssetCategory>().SingleOrDefaultAsync(c=>c.Id==input.Id && c.CompanyId==CompanyId && c.DeletedAt==null,ct) ?? throw new AssetRuleException(Loc.T("Category is unavailable."));
                if(input.Id!=0)Version(category.RowVersion,input.RowVersion);
                if(action=="delete-category")
                {
                    if(await db.Set<CompanyAsset>().AnyAsync(a=>a.CategoryId==category.Id,ct))throw new AssetRuleException(Loc.T("This category has assets. Deactivate it to preserve their history."));
                    category.DeletedAt=DateTimeOffset.UtcNow;category.IsActive=false;
                }
                else
                {
                    category.Name=Required(input.Name, Loc.T("Enter a category name."));
                    if(category.Name.Length>100)throw new AssetRuleException(Loc.T("Category name must be 100 characters or fewer."));
                    if(await db.Set<AssetCategory>().AnyAsync(c=>c.CompanyId==CompanyId && c.Id!=input.Id && c.Name==category.Name && c.DeletedAt==null,ct))throw new AssetRuleException(Loc.T("This category already exists."));
                    category.IsActive=input.IsActive;
                    if(input.Id==0)db.Add(category);
                }
                await db.SaveChangesAsync(ct);id=category.Id;
                Audit("AssetCategory",id,action,new {category.Name,category.IsActive,category.DeletedAt});
            }
            else
            {
                var asset=action=="create"?new CompanyAsset{CompanyId=CompanyId,CreatedBy=Actor,CreatedAt=DateTimeOffset.UtcNow}:
                    await CompanyAssets.SingleOrDefaultAsync(a=>a.Id==input.Id,ct) ?? throw new AssetRuleException(Loc.T("Asset is unavailable in this company."));
                if(action!="create")Version(asset.RowVersion,input.RowVersion);
                var before=AssetAudit.Snapshot(asset);
                AuditChange[] custodyChanges = [];
                var active=action=="create"?null:await db.Set<AssetAssignment>().SingleOrDefaultAsync(a=>a.AssetId==asset.Id && a.ReturnDate==null,ct);
                var maintenance=action=="create"?null:await db.Set<AssetMaintenance>().SingleOrDefaultAsync(m=>m.AssetId==asset.Id && (m.Status=="SCHEDULED" || m.Status=="IN_PROGRESS"),ct);
                if(action is "create" or "edit")
                {
                    asset.Name=Required(input.Name, Loc.T("Enter an asset name."));
                    if(!await db.Set<AssetCategory>().AnyAsync(c=>c.Id==input.CategoryId && c.CompanyId==CompanyId && c.DeletedAt==null && (c.IsActive || c.Id==asset.CategoryId),ct))throw new AssetRuleException(Loc.T("Select an active category in this company."));
                    if(input.BranchId.HasValue && !await db.BranchSites.AnyAsync(b=>b.Id==input.BranchId && b.CompanyId==CompanyId && b.DeletedAt==null && b.IsActive,ct))throw new AssetRuleException(Loc.T("Select an active branch in this company."));
                    if(input.PurchaseDate>today || (input.PurchaseDate.HasValue && input.WarrantyExpiryDate<input.PurchaseDate))throw new AssetRuleException(Loc.T("Check the purchase and warranty dates."));
                    asset.CategoryId=input.CategoryId;asset.BranchId=input.BranchId;asset.Brand=input.Brand;asset.Model=input.Model;
                    asset.SerialNumber=input.SerialNumber;asset.PlateNumber=input.PlateNumber;asset.PurchaseDate=input.PurchaseDate;
                    asset.PurchaseCost=input.PurchaseCost;asset.WarrantyExpiryDate=input.WarrantyExpiryDate;asset.Notes=input.Notes;
                    if(action=="create")
                    {
                        var sequence=await db.Database.SqlQueryRaw<long>("SELECT NEXT VALUE FOR dbo.seq_asset_codes AS Value").ToListAsync(ct);
                        asset.Code=$"AST-{sequence.Single():D6}";db.Add(asset);
                    }
                }
                else if(action=="assign")
                {
                    if(asset.Status!="AVAILABLE" || active!=null || maintenance!=null)throw new AssetRuleException(Loc.T("Only an available asset can be assigned."));
                    var employee=await db.Employees.SingleOrDefaultAsync(e=>e.Id==input.EmployeeId && e.CompanyId==CompanyId && e.IsActive && e.DeletedAt==null,ct) ?? throw new AssetRuleException(Loc.T("Select an active employee in this company."));
                    if(await (from clearance in db.Set<AssetExitClearance>()
                        join exit in db.Set<EmployeeExit>() on clearance.EmployeeExitId equals exit.Id
                        where exit.EmployeeId==employee.Id && exit.DeletedAt==null && exit.LastWorkingDate==employee.LastWorkingDate
                            && clearance.Status=="COMPLETED" select clearance.Id).AnyAsync(ct))
                        throw new AssetRuleException(Loc.T("Reopen this employee's completed exit clearance before issuing another asset."));
                    CheckDate(input.Date,today);if(input.Date<employee.DateOfJoining || input.Date<asset.PurchaseDate || input.ExpectedReturnDate<input.Date)throw new AssetRuleException(Loc.T("Assignment must follow joining/purchase dates; expected return must follow assignment."));
                    var lastReturn=await db.Set<AssetAssignment>().Where(a=>a.AssetId==asset.Id).MaxAsync(a=>a.ReturnDate,ct);
                    var lastService=await db.Set<AssetMaintenance>().Where(a=>a.AssetId==asset.Id).MaxAsync(a=>a.CompletionDate,ct);
                    if(input.Date<lastReturn || input.Date<lastService)throw new AssetRuleException(Loc.T("Assignment cannot precede the previous return or maintenance completion."));
                    custodyChanges = AssetAudit.CustodyChanges(employee, employee.Id, input.Date, assigning: true);
                    db.Add(new AssetAssignment{AssetId=asset.Id,EmployeeId=employee.Id,AssignedDate=input.Date,ExpectedReturnDate=input.ExpectedReturnDate,IssueCondition=Required(input.Condition, Loc.T("Describe the condition on issue.")),AssignedBy=Actor,Remarks=input.Notes});asset.Status="ASSIGNED";
                }
                else if(action=="return")
                {
                    if(active==null)throw new AssetRuleException(Loc.T("This asset has no active assignment."));
                    CheckDate(input.Date,today);if(input.Date<active.AssignedDate)throw new AssetRuleException(Loc.T("Return date cannot precede assignment."));
                    if(input.Outcome is not ("AVAILABLE" or "DAMAGED" or "UNDER_MAINTENANCE" or "LOST"))throw new AssetRuleException(Loc.T("Choose a valid return outcome."));
                    var holder = await db.Employees.AsNoTracking()
                        .SingleOrDefaultAsync(e => e.Id == active.EmployeeId && e.CompanyId == CompanyId, ct);
                    custodyChanges = AssetAudit.CustodyChanges(holder, active.EmployeeId, input.Date, assigning: false);
                    RecordReturn(active,asset,input.Date,Required(input.Condition, Loc.T("Describe the condition on return.")),Actor,input.Notes,input.Outcome!);
                    if(input.Outcome=="UNDER_MAINTENANCE")db.Add(new AssetMaintenance{AssetId=asset.Id,ReportedDate=input.Date,Description=active.ReturnCondition,CreatedBy=Actor,PreviousAssetStatus="DAMAGED",Remarks=input.Notes});
                }
                else if(action=="maintain")
                {
                    if(active!=null || maintenance!=null || asset.Status is not ("AVAILABLE" or "DAMAGED"))throw new AssetRuleException(Loc.T("Return any assigned asset before starting maintenance. Only available or damaged assets qualify."));
                    CheckDate(input.Date,today);
                    var lastReturn=await db.Set<AssetAssignment>().Where(a=>a.AssetId==asset.Id).MaxAsync(a=>a.ReturnDate,ct);
                    if(input.Date<lastReturn || input.Date<asset.PurchaseDate || input.ServiceDate<input.Date)throw new AssetRuleException(Loc.T("Maintenance dates must follow purchase, return and report dates."));
                    db.Add(new AssetMaintenance{AssetId=asset.Id,Type=Required(input.MaintenanceType, Loc.T("Enter the maintenance type.")),Description=Required(input.Notes, Loc.T("Describe the maintenance needed.")),ReportedDate=input.Date,ServiceDate=input.ServiceDate,Provider=input.Provider,Cost=input.Cost,CreatedBy=Actor,PreviousAssetStatus=asset.Status});asset.Status="UNDER_MAINTENANCE";
                }
                else if(action is "start" or "complete" or "cancel")
                {
                    if(maintenance==null)throw new AssetRuleException(Loc.T("There is no open maintenance record."));
                    CheckDate(input.Date,today);if(input.Date<maintenance.ReportedDate)throw new AssetRuleException(Loc.T("Date cannot precede the maintenance report."));
                    if(action=="start")
                    {
                        if(maintenance.Status!="SCHEDULED")throw new AssetRuleException(Loc.T("Maintenance is already in progress."));
                        maintenance.Status="IN_PROGRESS";maintenance.ServiceDate=input.Date;
                    }
                    else
                    {
                        if(action=="complete" && maintenance.ServiceDate>input.Date)throw new AssetRuleException(Loc.T("Completion cannot precede the service date."));
                        if(action=="complete" && input.Outcome is not ("AVAILABLE" or "DAMAGED"))throw new AssetRuleException(Loc.T("Choose Available or Damaged after maintenance."));
                        maintenance.Status=action=="complete"?"COMPLETED":"CANCELLED";maintenance.CompletionDate=input.Date;maintenance.ClosedBy=Actor;
                        asset.Status=action=="complete"?input.Outcome!:maintenance.PreviousAssetStatus;
                    }
                    maintenance.Provider=input.Provider;maintenance.Cost=input.Cost;maintenance.Remarks=input.Notes;
                }
                else if(action=="status")
                {
                    if(active!=null || maintenance!=null)throw new AssetRuleException(Loc.T("Close the assignment or maintenance before changing this asset's condition."));
                    if(input.Outcome is not ("AVAILABLE" or "DAMAGED" or "LOST" or "RETIRED" or "DISPOSED") || asset.Status=="DISPOSED")throw new AssetRuleException(Loc.T("This status change is not available."));
                    Required(input.Notes, Loc.T("Enter a reason for this change."));asset.Status=input.Outcome;
                }
                else if(action=="archive")
                {
                    if(active!=null || maintenance!=null || await db.Set<AssetAssignment>().AnyAsync(a=>a.AssetId==asset.Id,ct) || await db.Set<AssetMaintenance>().AnyAsync(a=>a.AssetId==asset.Id,ct))throw new AssetRuleException(Loc.T("This asset has history. Retire it to keep the records accessible."));
                    asset.DeletedAt=DateTimeOffset.UtcNow;
                }
                asset.UpdatedAt=DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);id=asset.Id;
                Audit("Asset",id,action,new {changes=AssetAudit.Changes(before,asset,action=="create").Concat(custodyChanges),action,Reason=input.Notes,outcome="Succeeded"});
            }
            await db.SaveChangesAsync(ct);if(tx!=null)await tx.CommitAsync(ct);return id;
        });
    }

    private void Audit(string type,long id,string action,object details)=>db.AuditLogs.Add(new AuditLog{CompanyId=CompanyId,UserId=Actor,EntityType=type,EntityId=id,ActionDescription=$"Asset management: {action}",MetadataJson=JsonSerializer.Serialize(details),CreatedAt=DateTimeOffset.UtcNow});
    // Callers validate module rights, versions and dates inside their write transaction.
    internal static void RecordReturn(AssetAssignment assignment,CompanyAsset asset,DateOnly date,string condition,long actor,string? notes,string outcome)
    {
        assignment.ReturnDate=date;assignment.ReturnCondition=condition;assignment.ReceivedBy=actor;assignment.ReturnRemarks=notes;
        asset.Status=outcome;asset.UpdatedAt=DateTimeOffset.UtcNow;
    }
    private static string Required(string? value,string message)=>!string.IsNullOrWhiteSpace(value)?value.Trim():throw new AssetRuleException(message);
    private static void CheckDate(DateOnly value,DateOnly today){if(value==default || value>today)throw new AssetRuleException(Loc.T("Choose a date on or before today."));}
    private static void Version(byte[] actual,string? supplied)
    {
        byte[] bytes;try{bytes=Convert.FromBase64String(supplied??"");}catch(FormatException){throw new AssetRuleException(Loc.T("Refresh this record before saving."));}
        if(!actual.SequenceEqual(bytes))throw new AssetRuleException(Loc.T("This record has changed. Refresh it before saving again."));
    }
}
