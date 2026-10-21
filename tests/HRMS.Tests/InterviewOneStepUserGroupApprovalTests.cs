using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class InterviewWorkflowTests
{
    [Fact]
    public async Task Interview_one_step_user_group_approval_allows_group_members_and_assigned_approver()
    {
        await using var db = fixture.NewContext();
        var s = await Seed(db);
        var company = s.Company;
        var hrServices = Services(db, s, s.Hr, true, true);

        // Create test role / user group
        var approverRole = new Role
        {
            RoleCode = "DECISION_GROUP_" + company,
            RoleName = "Hiring Decision Approvers",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Roles.Add(approverRole);
        await db.SaveChangesAsync();

        var u1 = await AddTwoStepUser(db, s, company + 81, "approver1@test.local", approverRole.Id);
        var u2 = await AddTwoStepUser(db, s, company + 82, "approver2@test.local", approverRole.Id);
        var outsideUser = await AddTwoStepUser(db, s, company + 83, "outside@test.local", approverRole.Id + 9999);

        // Save a 1-step interview approval rule with designated approver u1, but u2 is also in the group
        var ruleId = await hrServices.Service.SaveInterviewApprovalRuleAsync(
            null, null, null,
            approverRole.Id, u1, null,
            true, default);

        Assert.True(ruleId > 0);

        // 1. Designated approver u1 can approve
        var u1Services = Services(db, s, u1);
        Assert.True(await u1Services.Service.CanUserApproveInterviewDecisionAsync(s.Application, null, default));

        // 2. Member u2 in the same user group can also approve (whoever in user group can approve)
        var u2Services = Services(db, s, u2);
        Assert.True(await u2Services.Service.CanUserApproveInterviewDecisionAsync(s.Application, null, default));

        // 3. User outside the user group cannot approve
        var outsideServices = Services(db, s, outsideUser);
        Assert.False(await outsideServices.Service.CanUserApproveInterviewDecisionAsync(s.Application, null, default));

        // 4. Check route display info
        var routeInfo = await u1Services.Service.GetInterviewApprovalRouteInfoAsync(s.Application, default);
        Assert.True(routeInfo.IsConfigured);
        Assert.Equal(approverRole.Id, routeInfo.RoleId);
        Assert.Equal("Hiring Decision Approvers", routeInfo.RoleName);
        Assert.Equal("approver1@test.local", routeInfo.ApproverName);

        // 5. Saving without id for the same scope updates the existing rule without creating duplicates
        var reSavedId = await hrServices.Service.SaveInterviewApprovalRuleAsync(
            null, null, null,
            approverRole.Id, u2, null,
            true, default);
        Assert.Equal(ruleId, reSavedId);
        var activeRulesCount = await db.Set<InterviewApprovalRule>().CountAsync(r => r.CompanyId == company && r.DepartmentId == null && r.IsActive && r.DeletedAt == null);
        Assert.Equal(1, activeRulesCount);

        var updatedRouteInfo = await u1Services.Service.GetInterviewApprovalRouteInfoAsync(s.Application, default);
        Assert.Equal("approver2@test.local", updatedRouteInfo.ApproverName);

        // 6. Adding a department override does NOT overwrite the Company Default rule
        var deptRole = new Role
        {
            RoleCode = "DEPT_GROUP_" + company,
            RoleName = "Dept Approvers",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Roles.Add(deptRole);
        await db.SaveChangesAsync();

        var deptUser = await AddTwoStepUser(db, s, company + 84, "deptapprover@test.local", deptRole.Id);
        var deptId = await db.Positions.Where(p => p.Id == s.Position).Select(p => p.DepartmentId).FirstAsync();

        // Save a rule specifically for deptId
        var deptRuleId = await hrServices.Service.SaveInterviewApprovalRuleAsync(
            ruleId, null, deptId, // Even if loaded id was the company default rule, changing departmentId creates/updates the department rule
            deptRole.Id, deptUser, null,
            true, default);

        Assert.NotEqual(ruleId, deptRuleId);

        // Verify company default rule is still untouched and active
        var companyDefaultStillActive = await db.Set<InterviewApprovalRule>().SingleOrDefaultAsync(r => r.Id == ruleId && r.CompanyId == company && r.DepartmentId == null && r.IsActive);
        Assert.NotNull(companyDefaultStillActive);
        Assert.Equal(approverRole.Id, companyDefaultStillActive.RoleId);

        // Verify department-specific rule exists and is active
        var deptRule = await db.Set<InterviewApprovalRule>().SingleOrDefaultAsync(r => r.Id == deptRuleId && r.CompanyId == company && r.DepartmentId == deptId && r.IsActive);
        Assert.NotNull(deptRule);
        Assert.Equal(deptRole.Id, deptRule.RoleId);

        // Application belonging to deptId uses the department rule (deptUser can approve, u2 who only has company rule cannot)
        var deptServices = Services(db, s, deptUser);
        Assert.True(await deptServices.Service.CanUserApproveInterviewDecisionAsync(s.Application, null, default));

        var appRoute = await deptServices.Service.GetInterviewApprovalRouteInfoAsync(s.Application, default);
        Assert.Equal("Dept Approvers", appRoute.RoleName);
        Assert.Equal("deptapprover@test.local", appRoute.ApproverName);

        // 7. Re-saving Company Default again does NOT overwrite or deactivate individual department rules
        var updatedCompanyDefaultId = await hrServices.Service.SaveInterviewApprovalRuleAsync(
            ruleId, null, null, // Saving company default again
            approverRole.Id, u1, null,
            true, default);

        Assert.Equal(ruleId, updatedCompanyDefaultId);

        // Department rule must still be active and untouched
        var deptRuleStillIntact = await db.Set<InterviewApprovalRule>().SingleOrDefaultAsync(r => r.Id == deptRuleId && r.CompanyId == company && r.DepartmentId == deptId && r.IsActive);
        Assert.NotNull(deptRuleStillIntact);
        Assert.Equal(deptRole.Id, deptRuleStillIntact.RoleId);

        // Application belonging to deptId still resolves to the department rule
        var routeAfterCompanyDefaultUpdate = await deptServices.Service.GetInterviewApprovalRouteInfoAsync(s.Application, default);
        Assert.Equal("Dept Approvers", routeAfterCompanyDefaultUpdate.RoleName);
    }
}
