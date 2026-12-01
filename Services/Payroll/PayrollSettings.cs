using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public static class PayrollSettings
{
    public static async Task<PayrollSetup?> LoadAsync(HrmsDbContext db, long? companyId, CancellationToken ct = default)
    {
        if (companyId is not > 0)
            return null;

        var settings = db.PayrollSetup.AsNoTracking();
        return await settings.SingleOrDefaultAsync(x => x.SettingsCompanyId == companyId, ct)
            ?? await settings.SingleOrDefaultAsync(x => x.SettingsCompanyId == null, ct);
    }
}
