using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class AssetExitClearanceTests
{
    [Theory]
    [InlineData("AVAILABLE", "COMPLETED")]
    [InlineData("DAMAGED", "REVIEW_REQUIRED")]
    public async Task Register_and_detail_share_state_after_a_physical_return_of_a_completed_missing_exception(string outcome,string expected)
    {
        var s=await SetupAsync();await using var db=s.Db;
        await s.Service.SaveAsync("start",await Input(s));await s.Service.SaveAsync("missing",await Input(s));await s.Service.SaveAsync("waive",await Input(s));await s.Service.SaveAsync("complete",await Input(s));
        var stable=Stable(db,s.Admin);var current=new CurrentCompanyContext(stable.Http);
        var assets=new AssetService(db,stable.Navigation,stable.Http,current,new CompanyTimeService(db,current));
        var asset=await db.Set<CompanyAsset>().AsNoTracking().SingleAsync(a=>a.Id==s.Asset);
        await assets.SaveAsync("asset-assignments","return",new AssetInput{Id=asset.Id,RowVersion=B64(asset.RowVersion),Date=DateOnly.FromDateTime(DateTime.UtcNow),Condition="Fictional recovered item",Outcome=outcome},default);
        var detail=await s.Service.DetailAsync(s.Exit);var register=await s.Service.Exits.SingleAsync(r=>r.Exit.Id==s.Exit);
        Assert.Equal(expected,detail.Status);Assert.Equal(detail.Status,register.Status);
        Assert.Equal(expected=="REVIEW_REQUIRED",await s.Service.Exits.Where(r=>r.Exit.Id==s.Exit&&r.ReviewRequired).AnyAsync());
        Assert.Equal(expected=="COMPLETED",await s.Service.Exits.Where(r=>r.Exit.Id==s.Exit&&r.Clearance!.Status=="COMPLETED"&&!r.ReviewRequired).AnyAsync());
        Assert.Single(await s.Service.Exits.Where(r=>r.Exit.Id==s.Exit).OrderBy(r=>r.Exit.Id).Skip(0).Take(20).ToListAsync());
    }

    [Fact]
    public async Task Asset_edit_audit_has_structured_after_values_once_and_respects_sensitive_display()
    {
        var s=await SetupAsync();await using var db=s.Db;var stable=Stable(db,s.Admin);var current=new CurrentCompanyContext(stable.Http);
        // Add the real assets permission/module through the fixture catalog, not production.
        if(!await db.Modules.AnyAsync(m=>m.RouteSlug=="assets")){
            var parent=await db.Modules.SingleAsync(m=>m.ModuleCode=="ASSET_MANAGEMENT");db.Add(new Module{ModuleCode="ASSET_ITEMS",ModuleName="Assets",RouteSlug="assets",ParentModuleId=parent.Id,SupportsCreate=true,SupportsEdit=true,IsActive=true});await db.SaveChangesAsync();stable.Signal.Invalidate();}
        var assets=new AssetService(db,stable.Navigation,stable.Http,current,new CompanyTimeService(db,current));
        var asset=await db.Set<CompanyAsset>().AsNoTracking().SingleAsync(a=>a.Id==s.Asset);var count=await db.AuditLogs.CountAsync(a=>a.EntityType=="Asset"&&a.EntityId==asset.Id);
        await assets.SaveAsync("assets","edit",new AssetInput{Id=asset.Id,RowVersion=B64(asset.RowVersion),Name=asset.Name,CategoryId=asset.CategoryId,
            SerialNumber="Fictional-serial-new",PurchaseCost=123.45m,WarrantyExpiryDate=DateOnly.FromDateTime(DateTime.UtcNow).AddYears(1)},default);
        var logs=await db.AuditLogs.Where(a=>a.EntityType=="Asset"&&a.EntityId==asset.Id).OrderBy(a=>a.Id).ToListAsync();Assert.Equal(count+1,logs.Count);
        var log=logs.Last();Assert.Equal(s.Admin.UserId,log.UserId);Assert.Equal(s.Company,log.CompanyId);Assert.Contains("Fictional-serial-new",log.MetadataJson);Assert.Contains("123.45",log.MetadataJson);
        var shown=AuditTrailDisplay.Render(log,TimeZoneInfo.Utc,"Fictional actor",true);Assert.Contains(shown.Changes,c=>c.Field=="SerialNumber"&&c.After=="Fictional-serial-new");Assert.Contains(shown.Changes,c=>c.Field=="PurchaseCost"&&c.After=="123.45");
        Assert.Empty(AuditTrailDisplay.Render(log,TimeZoneInfo.Utc,"Fictional actor",false).Changes);
    }
}
