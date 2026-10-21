using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class InterviewWorkflowTests
{
    private async Task<long> AddTwoStepUser(HrmsDbContext db, Scenario s, long id, string email, long roleId)
    {
        db.Employees.Add(new() { Id = id, CompanyId = s.Company, FullName = email, EmployeeNo = "EMP" + id, IsActive = true });
        db.Users.Add(new() { Id = id, EmployeeId = id, Email = email, PasswordHash = "unused", IsActive = true, CreatedAt = DateTimeOffset.UtcNow });
        db.UserRoles.Add(new() { UserId = id, RoleId = roleId, ValidFrom = new(2000, 1, 1) });
        await db.SaveChangesAsync();
        return id;
    }

    [Fact]
    public Task HrReview_two_step_user_group_approval_allows_any_group_member_to_approve() => WithHrReview(async (db, s) =>
    {
        var step1Role = new Role { RoleCode = "S1_GROUP_" + s.Company, RoleName = "Step 1 Reviewers", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        var step2Role = new Role { RoleCode = "S2_GROUP_" + s.Company, RoleName = "Step 2 Approvers", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Roles.AddRange(step1Role, step2Role);
        await db.SaveChangesAsync();

        var u1 = await AddTwoStepUser(db, s, s.Company + 51, "u1@test.local", step1Role.Id);
        var u2 = await AddTwoStepUser(db, s, s.Company + 52, "u2@test.local", step1Role.Id);
        var m1 = await AddTwoStepUser(db, s, s.Company + 61, "m1@test.local", step2Role.Id);
        var m2 = await AddTwoStepUser(db, s, s.Company + 62, "m2@test.local", step2Role.Id);

        var rule = await db.Set<RequisitionHrRule>().SingleAsync(x => x.CompanyId == s.Company);
        await HrServices(db, s, s.Second).Service.SaveHrRuleAsync(
            rule.Id, Version(rule.RowVersion), null,
            step1Role.Id, u1, null,
            step2Role.Id, m1, null,
            true, default);

        var id = await HrServices(db, s, s.First).Service.RequisitionAsync(CombinedInput(s), default);
        var route = await HrRoute(db, id);
        Assert.Equal(step1Role.Id, route.Step1RoleId);
        Assert.Equal(step2Role.Id, route.Step2RoleId);
        Assert.Equal("PENDING_HR", route.Stage);

        // A user outside Step 1 role cannot review
        await Assert.ThrowsAsync<EmployeeRuleException>(() => HrAction(db, s, m2, id, "hr-complete", 3000, 6000));
        // Requester cannot review
        await Assert.ThrowsAsync<EmployeeRuleException>(() => HrAction(db, s, s.First, id, "hr-complete", 3000, 6000));

        // u2 is in Step 1 group (even though u1 is the primary reviewer), and can review & complete Step 1!
        await HrAction(db, s, u2, id, "hr-complete", 3000, 6000);
        route = await HrRoute(db, id);
        Assert.Equal("PENDING_MANAGEMENT", route.Stage);
        Assert.Equal(u2, route.ReviewedBy);

        // Step 1 reviewer cannot approve Step 2 (separation of duties)
        await Assert.ThrowsAsync<EmployeeRuleException>(() => HrAction(db, s, u2, id, "approve"));
        // Requester cannot approve Step 2
        await Assert.ThrowsAsync<EmployeeRuleException>(() => HrAction(db, s, s.First, id, "approve"));
        // User outside Step 2 group cannot approve
        await Assert.ThrowsAsync<EmployeeRuleException>(() => HrAction(db, s, u1, id, "approve"));

        // m2 is in Step 2 group (even though m1 is the primary approver), and can approve Step 2!
        await HrAction(db, s, m2, id, "approve");
        route = await HrRoute(db, id);
        Assert.Equal("APPROVED", route.Stage);
        Assert.True(await db.Set<JobRequisitionApproval>().AnyAsync(a => a.RequisitionId == id && a.LevelNo == 2 && a.ApproverUserId == m2 && a.Decision == "APPROVED"));
    });

    [Fact]
    public Task HrReview_two_step_setup_rejects_reviewer_or_approver_outside_selected_user_group() => WithHrReview(async (db, s) =>
    {
        var step1Role = new Role { RoleCode = "S1_VGRP_" + s.Company, RoleName = "Step 1 Group", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        var step2Role = new Role { RoleCode = "S2_VGRP_" + s.Company, RoleName = "Step 2 Group", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Roles.AddRange(step1Role, step2Role);
        await db.SaveChangesAsync();

        var u1 = await AddTwoStepUser(db, s, s.Company + 71, "u1_val@test.local", step1Role.Id);
        var m1 = await AddTwoStepUser(db, s, s.Company + 72, "m1_val@test.local", step2Role.Id);

        var rule = await db.Set<RequisitionHrRule>().SingleAsync(x => x.CompanyId == s.Company);

        // Reviewer outside Step 1 group is rejected
        var exRev = await Assert.ThrowsAsync<RecruitmentFieldRuleException>(() => HrServices(db, s, s.Second).Service.SaveHrRuleAsync(
            rule.Id, Version(rule.RowVersion), null,
            step1Role.Id, m1, null, // m1 is in step 2 role, not step 1!
            step2Role.Id, null, null,
            true, default));
        Assert.Equal("ReviewerId", exRev.Field);

        // Alternate outside Step 1 group is rejected
        var exAlt = await Assert.ThrowsAsync<RecruitmentFieldRuleException>(() => HrServices(db, s, s.Second).Service.SaveHrRuleAsync(
            rule.Id, Version(rule.RowVersion), null,
            step1Role.Id, u1, m1, // m1 is not in step 1 role!
            step2Role.Id, null, null,
            true, default));
        Assert.Equal("AlternateId", exAlt.Field);

        // Approver outside Step 2 group is rejected
        var exApp = await Assert.ThrowsAsync<RecruitmentFieldRuleException>(() => HrServices(db, s, s.Second).Service.SaveHrRuleAsync(
            rule.Id, Version(rule.RowVersion), null,
            step1Role.Id, u1, null,
            step2Role.Id, u1, null, // u1 is in step 1 role, not step 2!
            true, default));
        Assert.Equal("Step2ReviewerId", exApp.Field);

        // Alternate approver outside Step 2 group is rejected
        var exAppAlt = await Assert.ThrowsAsync<RecruitmentFieldRuleException>(() => HrServices(db, s, s.Second).Service.SaveHrRuleAsync(
            rule.Id, Version(rule.RowVersion), null,
            step1Role.Id, u1, null,
            step2Role.Id, m1, u1, // u1 is not in step 2 role!
            true, default));
        Assert.Equal("Step2AlternateId", exAppAlt.Field);

        // Alternate identical to primary reviewer is rejected
        var exSameRev = await Assert.ThrowsAsync<RecruitmentFieldRuleException>(() => HrServices(db, s, s.Second).Service.SaveHrRuleAsync(
            rule.Id, Version(rule.RowVersion), null,
            step1Role.Id, u1, u1,
            step2Role.Id, m1, null,
            true, default));
        Assert.Equal("AlternateId", exSameRev.Field);

        // Alternate identical to primary approver is rejected
        var exSameApp = await Assert.ThrowsAsync<RecruitmentFieldRuleException>(() => HrServices(db, s, s.Second).Service.SaveHrRuleAsync(
            rule.Id, Version(rule.RowVersion), null,
            step1Role.Id, u1, null,
            step2Role.Id, m1, m1,
            true, default));
        Assert.Equal("Step2AlternateId", exSameApp.Field);
    });
}
