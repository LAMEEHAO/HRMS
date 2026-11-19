using System.Data;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class HrSetupWriteService(HrmsDbContext db, IHrmsAuditWriter audit, ICurrentCompanyContext company)
{
    public async Task SaveAsync(CancellationToken ct)
    {
        var companyId = company.RequireCompanyId();
        db.ChangeTracker.DetectChanges();
        var entries = db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified).ToList();
        var snapshots = entries.Select(e => new { Entry=e, State=e.State, Current=e.CurrentValues.Clone(), Original=e.OriginalValues.Clone(), Temporary=e.Properties.Where(p=>p.IsTemporary).Select(p=>p.Metadata.Name).ToArray() }).ToList();
        var attempt=0;
        async Task WriteAsync()
        {
            if(attempt++>0)
            {
                db.ChangeTracker.Clear();
                foreach(var saved in snapshots)
                {
                    saved.Entry.State=saved.State;saved.Entry.CurrentValues.SetValues(saved.Current);saved.Entry.OriginalValues.SetValues(saved.Original);
                    foreach(var name in saved.Temporary)saved.Entry.Property(name).IsTemporary=true;
                }
            }
            foreach (var entry in entries)
            {
                var employees = db.Employees.Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive);
                var count = 0;
                var blocked = false;
                switch (entry.Entity)
                {
                    case JobGrade g:
                        count = await db.Employees.CountAsync(e => e.JobGradeId == g.Id && e.IsActive && e.DeletedAt == null, ct);
                        blocked = !g.IsActive;
                        break;
                    case BranchSite b:
                        if (b.CompanyId != companyId) throw new EmployeeRuleException(Loc.T("The branch is outside the current company."));
                        count = await employees.CountAsync(e => e.BranchId == b.Id, ct);
                        blocked = !b.IsActive || entry.Property("CompanyId").IsModified;
                        if (b.IsHeadOffice && b.IsActive && await db.BranchSites.AnyAsync(x => x.CompanyId == companyId && x.Id != b.Id && x.IsHeadOffice && x.IsActive && x.DeletedAt == null, ct))
                            throw new EmployeeRuleException(Loc.T("This company already has an active head office."));
                        break;
                    case Department d:
                        if (d.CompanyId != companyId) throw new EmployeeRuleException(Loc.T("The department is outside the current company."));
                        count = await employees.CountAsync(e => e.DepartmentId == d.Id, ct);
                        blocked = !d.IsActive || entry.Property("CompanyId").IsModified || entry.Property("BranchId").IsModified;
                        break;
                    case Position p:
                        if (p.CompanyId != companyId) throw new EmployeeRuleException(Loc.T("The position is outside the current company."));
                        count = await employees.CountAsync(e => e.PositionId == p.Id, ct);
                        blocked = !p.IsActive || entry.Property("CompanyId").IsModified || entry.Property("DepartmentId").IsModified || entry.Property("JobGradeId").IsModified;
                        break;
                    case CompanyJobGrade g:
                        if (g.CompanyId != companyId) throw new EmployeeRuleException(Loc.T("The salary band is outside the current company."));
                        count = await employees.CountAsync(e => e.JobGradeId == g.JobGradeId, ct);
                        blocked = !g.IsActive;
                        break;
                }
                if (entry.State == EntityState.Modified && blocked && count > 0)
                    throw new EmployeeRuleException(Loc.T("This record is used by {0} active employee(s). Change their assignments before deactivating or changing its organisation relationship.", count));
            }
            await db.SaveChangesAsync(ct);
            foreach(var saved in snapshots)
            {
                var entry=saved.Entry;
                HrSetupAudit.Record(db, audit, entry, saved.Original, saved.State, companyId);
            }
            await db.SaveChangesAsync(ct);
        }
        if(db.Database.CurrentTransaction is { } outer)
        {
            var savepoint="hrsetup_"+Guid.NewGuid().ToString("N")[..16];
            await outer.CreateSavepointAsync(savepoint,ct);
            try{await WriteAsync();}
            catch{await outer.RollbackToSavepointAsync(savepoint,ct);db.ChangeTracker.Clear();throw;}
            return;
        }
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async()=>
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            try{await WriteAsync();await tx.CommitAsync(ct);}
            catch{db.ChangeTracker.Clear();throw;}
        });
    }
}
