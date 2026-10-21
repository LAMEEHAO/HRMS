namespace HrmsLogin.Services;

// Only isolated test-host code sets this server-side marker. Client headers never select it.
internal static class RecruitmentLegacyView
{
    internal static bool Enabled(HttpContext context) => context.Items[typeof(RecruitmentLegacyView)] is true;
}
