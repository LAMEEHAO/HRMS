using HrmsLogin.Models;

namespace HrmsLogin.Services;

public static class AssetAudit
{
    // Operational identifiers and financial values need the existing audit View sensitive right.
    // Do not serialize notes, free-text reasons, navigation properties or unrelated records.
    public static Dictionary<string, object?> Snapshot(CompanyAsset a) => new()
    {
        ["Code"] = a.Code, ["Name"] = a.Name, ["Status"] = a.Status, ["CategoryId"] = a.CategoryId,
        ["BranchId"] = a.BranchId, ["Brand"] = a.Brand, ["Model"] = a.Model, ["SerialNumber"] = a.SerialNumber,
        ["PlateNumber"] = a.PlateNumber, ["PurchaseDate"] = a.PurchaseDate, ["PurchaseCost"] = a.PurchaseCost,
        ["WarrantyExpiryDate"] = a.WarrantyExpiryDate, ["DeletedAt"] = a.DeletedAt
    };
    private const string HolderField = "Asset holder";
    private const string DateField = "Custody date";

    public static bool Permitted(string field) =>
        field is HolderField or DateField || Snapshot(new()).ContainsKey(field);

    public static AuditChange[] CustodyChanges(Employee? employee, long employeeId, DateOnly date, bool assigning)
    {
        var holder = employee is null ? $"Employee #{employeeId}" : $"{employee.FullName} ({employee.EmployeeNo})";
        return
        [
            new() { Field = HolderField, OldValue = assigning ? "Unassigned" : holder, NewValue = assigning ? holder : "Unassigned" },
            new() { Field = DateField, NewValue = date }
        ];
    }
    public static AuditChange[] Changes(Dictionary<string, object?> before, CompanyAsset after, bool created) => Snapshot(after)
        .Where(p => created || !Equals(before[p.Key], p.Value))
        .Select(p => new AuditChange { Field = p.Key, OldValue = created ? null : before[p.Key], NewValue = p.Value }).ToArray();
}
