using System.Security.Claims;
using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class RecruitmentStageAccessTests
{
    private static readonly ClaimsPrincipal User = new(new ClaimsIdentity([], "test"));
    private static ModuleAccess Grant(string slug, string scope = "COMPANY", bool edit = true) =>
        new(1, slug, slug, slug, "Recruitment", true, edit, false, true, false, true, scope);

    [Theory]
    [InlineData("requisitions", RecruitmentModuleSlugs.Requisitions)]
    [InlineData("job-vacancies", RecruitmentModuleSlugs.Vacancies)]
    [InlineData("employee-fill-up-forms", RecruitmentModuleSlugs.Candidates)]
    [InlineData("my-interviews", RecruitmentModuleSlugs.MyInterviews)]
    [InlineData("interviews", RecruitmentModuleSlugs.Interviews)]
    [InlineData("job-offers", RecruitmentModuleSlugs.Offers)]
    [InlineData("recruitment-records", RecruitmentModuleSlugs.Onboarding)]
    [InlineData("email-delivery", RecruitmentModuleSlugs.RecruitmentEmailDelivery)]
    public void Retained_forms_map_to_their_own_stage(string section, string expected) =>
        Assert.Equal(expected, RecruitmentStageAccess.ForSection(section));

    [Fact]
    public async Task Stage_only_user_does_not_need_retired_combined_module()
    {
        var stage = Grant(RecruitmentModuleSlugs.Requisitions);
        var nav = new Navigation(stage);
        Assert.Same(stage, await nav.GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.Requisitions, default));
        Assert.Null(await nav.GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.Offers, default));
    }

    [Fact]
    public async Task Overview_or_other_stage_never_grants_candidate_or_offer_access()
    {
        var nav = new Navigation(Grant(RecruitmentModuleSlugs.Overview), Grant(RecruitmentModuleSlugs.Vacancies));
        Assert.Null(await nav.GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.Candidates, default));
        Assert.Null(await nav.GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.Offers, default));
    }

    [Fact]
    public async Task Stage_rights_are_not_broadened_by_more_permissive_legacy_grant()
    {
        var stage = Grant(RecruitmentModuleSlugs.Offers, edit: false);
        var nav = new Navigation(stage, Grant(RecruitmentModuleSlugs.Canonical));
        Assert.False((await nav.GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.Offers, default))!.CanEdit);
    }

    [Fact]
    public async Task Active_legacy_grants_remain_compatible_before_migration()
    {
        var legacy = Grant(RecruitmentModuleSlugs.Canonical);
        Assert.Same(legacy, await new Navigation(legacy).GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.Candidates, default));
        var tools = Grant(RecruitmentModuleSlugs.Tools);
        Assert.Same(tools, await new Navigation(tools).GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.InterviewTemplatesSetup, default));
    }

    [Theory]
    [InlineData("SELF", false)]
    [InlineData("TEAM", false)]
    [InlineData("ASSIGNED", false)]
    [InlineData("COMPANY", true)]
    [InlineData("ORGANIZATION", true)]
    public void Company_lists_do_not_expand_personal_or_team_scope(string scope, bool expected) =>
        Assert.Equal(expected, RecruitmentStageAccess.HasCompanyScope(Grant(RecruitmentModuleSlugs.Candidates, scope)));

    [Fact]
    public void MyInterviews_and_Interviews_are_distinct_modules()
    {
        Assert.NotEqual(RecruitmentModuleSlugs.MyInterviews, RecruitmentModuleSlugs.Interviews);
        Assert.Equal("my-interviews", RecruitmentModuleSlugs.MyInterviews);
        Assert.Equal("recruitment-interviews", RecruitmentModuleSlugs.Interviews);
        Assert.True(RecruitmentModuleSlugs.IsStageSlug(RecruitmentModuleSlugs.MyInterviews));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug(RecruitmentModuleSlugs.Interviews));
    }

    private sealed class Navigation(params ModuleAccess[] grants) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? code) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult<RoleDashboardDefinition?>(null);
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? module, CancellationToken ct = default) => Task.FromResult(grants.FirstOrDefault(g => g.RouteSlug == module));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }
}
