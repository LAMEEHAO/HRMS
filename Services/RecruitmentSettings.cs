using System.Text.Json;
using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class RecruitmentSettings(HrmsDbContext db, IConfiguration config)
{
    public async Task<int> NumberAsync(long company, string code, int fallback, int min, int max, CancellationToken ct)
    {
        var key = code.ToLowerInvariant();
        var values = await db.SystemSettings.AsNoTracking().Where(x => x.SettingKey == key && x.DeletedAt == null && x.IsActive
            && (x.CompanyId == null || (x.CompanyId == company && x.IsOverride))).OrderByDescending(x => x.CompanyId).ToListAsync(ct);
        foreach (var value in values)
            try { using var json = JsonDocument.Parse(value.ValueJson); if (json.RootElement.TryGetProperty("value", out var v) && int.TryParse(v.GetString(), out var n)) return Math.Clamp(n, min, max); }
            catch (JsonException) { }
        return fallback;
    }
    public string PublicUrl(string path)
    {
        var root = config["Recruitment:PublicBaseUrl"];
        if (!Uri.TryCreate(root, UriKind.Absolute, out var uri) || uri.UserInfo.Length>0 || uri.Query.Length>0 || uri.Fragment.Length>0 || (uri.Scheme != "https" && !(uri.IsLoopback && uri.Scheme == "http")))
            throw new EmployeeRuleException("Candidate emails are not ready. Ask your administrator to configure the public recruitment website address.");
        return root!.TrimEnd('/') + path;
    }
}
