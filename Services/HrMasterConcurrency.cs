using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HrmsLogin.Services;

public static class HrMasterConcurrency
{
    public static bool Apply(EntityEntry entry, string? submitted)
    {
        if (string.IsNullOrWhiteSpace(submitted)) return false;
        try
        {
            var version = Convert.FromBase64String(submitted);
            if (version.Length != 8) return false;
            entry.Property("RowVersion").OriginalValue = version;
            return true;
        }
        catch (FormatException) { return false; }
    }
}
