namespace HrmsLogin.Models;

public sealed record DashboardProfileView(string Initials, string RoleName, string Email, string? ScopeLabel,
    string? ProfileDashboardSlug = null, string? ProfileSection = null, string? PhotoUrl = null, long? EmployeeId = null, string? DisplayName = null, bool CanCustomize = false);
