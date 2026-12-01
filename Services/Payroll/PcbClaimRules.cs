using HrmsLogin.Models;

namespace HrmsLogin.Services;

public static class PcbClaimRules
{
    /// <summary>How much more can be claimed on a relief this year (its own limit and any group limit).</summary>
    public static decimal Remaining(
        IReadOnlyCollection<PcbTaxRelief> reliefs,
        IEnumerable<EmployeePcbReliefClaim> claims,
        PcbTaxRelief relief,
        bool countPending,
        long? excludeClaimId = null
    )
    {
        bool Counts(EmployeePcbReliefClaim c) =>
            c.ClaimType == "Relief"
            && c.Id != excludeClaimId
            && (c.Status == "Approved" || (countPending && c.Status == "Pending"));

        var list = claims.Where(Counts).ToList();
        var room = relief.AnnualLimit - list.Where(c => c.ReliefId == relief.Id).Sum(c => c.Amount);

        if (!string.IsNullOrEmpty(relief.GroupCode) && relief.GroupLimit is decimal groupLimit)
        {
            var ids = reliefs
                .Where(r => r.GroupCode == relief.GroupCode)
                .Select(r => r.Id)
                .ToHashSet();
            var used = list.Where(c => c.ReliefId.HasValue && ids.Contains(c.ReliefId.Value))
                .Sum(c => c.Amount);
            room = Math.Min(room, groupLimit - used);
        }

        return Math.Max(0m, room);
    }
}
