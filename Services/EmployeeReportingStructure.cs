using HrmsLogin.Services.Localization;
namespace HrmsLogin.Services;

public sealed record ReportingPerson(long Id, string Number, string Name, string Department, string Position, long? SuperiorId, string? PhotoUrl = null, int? GradeLevel = null, string? GradeCode = null);
public sealed record ReportingRow(ReportingPerson Person, int Depth, string ReportsTo, string? Issue);

/// <summary>Read-only presentation of existing reporting links. Never repairs or persists relationships.</summary>
public static class EmployeeReportingStructure
{
    public static IReadOnlyList<ReportingRow> Build(IReadOnlyList<ReportingPerson> people, long? manager = null)
    {
        var byId=people.ToDictionary(p=>p.Id);
        var children=people.Where(p=>p.SuperiorId.HasValue&&p.SuperiorId!=p.Id)
            .OrderBy(p=>p.Name).ThenBy(p=>p.Number).ToLookup(p=>p.SuperiorId!.Value);
        var allowed=new HashSet<long>();
        if(manager.HasValue){
            if(!byId.ContainsKey(manager.Value))return [];
            var queue=new Queue<long>();queue.Enqueue(manager.Value);
            while(queue.TryDequeue(out var id))if(allowed.Add(id))foreach(var child in children[id])queue.Enqueue(child.Id);
        }else allowed.UnionWith(byId.Keys);
        var cycles=new HashSet<long>();var checkedIds=new HashSet<long>();
        foreach(var start in allowed){
            var path=new List<long>();var index=new Dictionary<long,int>();var id=start;
            while(allowed.Contains(id)&&!checkedIds.Contains(id)){
                if(index.TryGetValue(id,out var first)){foreach(var member in path.Skip(first))cycles.Add(member);break;}
                index[id]=path.Count;path.Add(id);
                if(byId[id].SuperiorId is not { } parent)break;id=parent;
            }
            checkedIds.UnionWith(path);
        }
        var rows=new List<ReportingRow>();var emitted=new HashSet<long>();
        void Append(long root){
            var stack=new Stack<(long Id,int Depth)>();stack.Push((root,0));
            while(stack.TryPop(out var item)){
                if(!emitted.Add(item.Id))continue;
                var p=byId[item.Id];
                var issue=p.SuperiorId==p.Id?Loc.T("Reports to self"):cycles.Contains(p.Id)?Loc.T("Circular reporting link"):p.SuperiorId.HasValue&&!byId.ContainsKey(p.SuperiorId.Value)?Loc.T("Supervisor unavailable or outside company"):null;
                var parent=p.SuperiorId is { } parentId&&allowed.Contains(parentId)?$"{byId[parentId].Name} · {byId[parentId].Number}":p.SuperiorId.HasValue?Loc.T("Outside displayed hierarchy"):Loc.T("No manager assigned");
                rows.Add(new(p,item.Depth,parent,issue));
                foreach(var child in children[p.Id].Where(c=>allowed.Contains(c.Id)).Reverse())stack.Push((child.Id,item.Depth+1));
            }
        }
        if(manager.HasValue)Append(manager.Value);
        foreach(var p in people.Where(p=>allowed.Contains(p.Id)&&(!p.SuperiorId.HasValue||!allowed.Contains(p.SuperiorId.Value)||p.SuperiorId==p.Id)).OrderBy(p=>p.Name))Append(p.Id);
        // Cycles have no root. Emit them separately rather than silently dropping employees.
        foreach(var p in people.Where(p=>allowed.Contains(p.Id)).OrderBy(p=>p.Name))if(!emitted.Contains(p.Id))Append(p.Id);
        return rows;
    }
}
