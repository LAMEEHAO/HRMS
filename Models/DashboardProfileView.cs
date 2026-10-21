namespace HrmsLogin.Models;

public sealed record DashboardProfileView(string Initials, string RoleName, string Email, string? ScopeLabel,
    string? ProfileDashboardSlug = null, string? ProfileSection = null);
