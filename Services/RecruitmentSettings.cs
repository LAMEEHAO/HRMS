using System.Text.Json;
using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed class RecruitmentSettings(
    HrmsDbContext db,
    IConfiguration config,
    ICompanyEmailSettingsService? companyEmailSettings = null)
{
    public bool RequireFillUpBeforeInterview => config.GetValue("Recruitment:RequireFillUpBeforeInterview", true);
    public bool AllowReapplication => config.GetValue("Recruitment:AllowReapplication", true);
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
            throw new EmployeeRuleException(Loc.T("Candidate emails are not ready. Ask your administrator to configure the public recruitment website address."));
        if (uri.IsLoopback && !config.GetValue("Recruitment:AllowLoopbackEmailLinks", false))
            throw new EmployeeRuleException(Loc.T("Candidate emails are not ready because the recruitment website address points to localhost. Configure Recruitment:PublicBaseUrl with the externally reachable HTTPS address of this HRMS server."));
        return root!.TrimEnd('/') + path;
    }

    public string? EmailConfigurationIssue(long? companyId = null)
    {
        var configuredInServer = !string.IsNullOrWhiteSpace(config["Recruitment:Smtp:Host"]);
        var configuredInDb = companyEmailSettings?.HasConfiguredEmail(companyId) ?? false;
        if (!configuredInServer && !configuredInDb)
            return "SMTP email delivery is not configured. Messages cannot leave the HRMS outbox.";
        try { _ = PublicUrl(string.Empty); }
        catch (EmployeeRuleException exception) { return exception.Message; }
        return null;
    }
}
