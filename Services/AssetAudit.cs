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
    public static bool Permitted(string field) => Snapshot(new()).ContainsKey(field);
    public static AuditChange[] Changes(Dictionary<string, object?> before, CompanyAsset after, bool created) => Snapshot(after)
        .Where(p => created || !Equals(before[p.Key], p.Value))
        .Select(p => new AuditChange { Field = p.Key, OldValue = created ? null : before[p.Key], NewValue = p.Value }).ToArray();
}
