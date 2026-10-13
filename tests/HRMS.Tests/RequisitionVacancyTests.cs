using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class InterviewWorkflowTests
{
    private async Task<Scenario> SeedCombinedRequisition(HrmsDbContext db, Scenario? existing = null)
    {
        var s = existing ?? await Seed(db);
        foreach (var (type, codes) in new Dictionary<string,string[]> {
            ["REQUISITION_STATUS"] = ["DRAFT","SUBMITTED","APPROVED","FULFILLED","REJECTED","CANCELLED"],
            ["REQUISITION_REASON"] = ["NEW_POSITION"], ["VACANCY_STATUS"] = ["DRAFT","OPEN","CLOSED","CANCELLED"] })
        {
            var t = await db.ReferenceTypes.SingleOrDefaultAsync(t => t.TypeCode == type);
            if (t == null) { t = new() { TypeCode = type, Name = type, IsActive = true }; db.Add(t); await db.SaveChangesAsync(); }
            foreach (var code in codes)
            {
                var value = await db.ReferenceValues.SingleOrDefaultAsync(r => r.ReferenceTypeId == t.Id && r.ValueCode == code && r.CompanyId == null);
                if (value == null) { value = new() { ReferenceTypeId = t.Id, ValueCode = code, ValueName = code, IsActive = true }; db.Add(value); await db.SaveChangesAsync(); }
                s.Ref[type + ":" + code] = value.Id;
            }
        }
        foreach (var (user, code) in new[] { (s.Hr, "HR_MANAGER"), (s.Second, "SUPER_ADMIN") })
        {
            var role = await db.Roles.SingleOrDefaultAsync(r => r.RoleCode == code);
            if (role == null) { role = new() { RoleCode = code, RoleName = code, IsActive = true }; db.Add(role); await db.SaveChangesAsync(); }
            if (!await db.UserRoles.AnyAsync(r => r.UserId == user && r.RoleId == role.Id))
                db.UserRoles.Add(new() { UserId = user, RoleId = role.Id, ValidFrom = new(2000,1,1), IsPrimary = true });
        }
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_application_numbers','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_application_numbers AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-TEST-'',NEXT VALUE FOR dbo.test_application_numbers)');
            """);
        return s;
    }
    private static RecruitmentWorkflowInput CombinedInput(Scenario s) => new() {
        CreationKey = Guid.NewGuid(), PositionId = s.Position, Headcount = 2, ReasonId = s.Ref["REQUISITION_REASON:NEW_POSITION"],
        TargetDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)), Notes = "Fictional business justification", FirstApproverId = s.Hr, Action = "submit",
        Vacancy = new() { Title = "Combined test vacancy", Description = "Fictional job description", Requirements = "Fictional qualifications",
            OpeningDate = new(2020,1,1), HiringManagerId = s.First } };
    private static async Task<JobRequisition> Request(HrmsDbContext db, long id) => await db.Set<JobRequisition>().AsNoTracking().SingleAsync(r => r.Id == id);
    private async Task<long> RequestAction(HrmsDbContext db, Scenario s, long actor, long id, string action, decimal? min = null, decimal? max = null)
    {
        var r = await Request(db,id);
        if (actor == s.Second && r.SecondApproverId.HasValue) actor = r.SecondApproverId.Value;
        return await Services(db,s,actor,true,true).Service.RequisitionAsync(new() { Id = id, RowVersion = Version(r.RowVersion), Action = action,
            ApprovalComment = "Fictional review", Vacancy = new() { SalaryMinimum = min, SalaryMaximum = max, Title = "FORGED LOCKED TITLE" } }, default);
    }
    [Fact]
    public async Task Combined_requisition_incomplete_draft_retry_and_failed_submit_are_atomic()
    {
        await using var db = fixture.NewContext(); var s = await SeedCombinedRequisition(db);
        var service = Services(db,s,s.First,true,true).Service;
        var i = new RecruitmentWorkflowInput { CreationKey = Guid.NewGuid(), Action = "save" };
        var id = await service.RequisitionAsync(i,default);
        Assert.Equal(id,await service.RequisitionAsync(i,default));
        var r = await Request(db,id); Assert.Null(r.PositionId); Assert.Null(r.ReasonId); Assert.Null(r.DepartmentId);
        Assert.Equal(s.Ref["REQUISITION_STATUS:DRAFT"],r.StatusId);
        Assert.Equal(1,await db.Set<RequisitionVacancyDraft>().CountAsync(d => d.RequisitionId == id));
        Assert.False(await db.Set<JobVacancy>().AnyAsync(v => v.RequisitionId == id));
        var mail = await db.Set<RecruitmentEmail>().CountAsync();
        i = CombinedInput(s); i.Id = id; i.RowVersion = Version(r.RowVersion); i.Vacancy.Requirements = null;
        var error = await Assert.ThrowsAsync<RecruitmentFieldRuleException>(() => service.RequisitionAsync(i,default));
        Assert.Equal("Input.Vacancy.Requirements",error.Field);
        r = await Request(db,id); Assert.Null(r.PositionId); Assert.Equal(s.Ref["REQUISITION_STATUS:DRAFT"],r.StatusId);
        Assert.Equal(mail,await db.Set<RecruitmentEmail>().CountAsync());
    }
    [Fact]
    public async Task Combined_requisition_non_HR_submit_first_approval_salary_gate_final_creates_one_inactive_vacancy()
    {
        await using var db = fixture.NewContext(); var s = await SeedCombinedRequisition(db);
        var i = CombinedInput(s); var service = Services(db,s,s.First,true,true).Service;
        var id = await service.RequisitionAsync(i,default); Assert.Equal(id,await service.RequisitionAsync(i,default));
        Assert.False(await db.Set<JobVacancy>().AnyAsync(v => v.RequisitionId == id));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => RequestAction(db,s,s.Second,id,"approve"));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => RequestAction(db,s,s.Hr,id,"salary",1000,2000));
        await RequestAction(db,s,s.Hr,id,"approve");
        Assert.Contains("Pending HR completion",(await Assert.ThrowsAsync<EmployeeRuleException>(() => RequestAction(db,s,s.Second,id,"approve"))).Message);
        Assert.Equal(1,await db.Set<JobRequisitionApproval>().CountAsync(a => a.RequisitionId == id));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => RequestAction(db,s,s.First,id,"salary",1000,2000));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => RequestAction(db,s,s.Second,id,"salary",1000,2000)); // Super Admin is not HR.
        await RequestAction(db,s,s.Hr,id,"salary",3000,6000);
        var draft = await Services(db,s,s.Hr,true,true).Service.RequisitionVacancyAsync(id,default);
        Assert.True(draft.SalaryComplete); Assert.Equal("Combined test vacancy",draft.Details!.Title);
        await RequestAction(db,s,s.Second,id,"approve");
        var v = await db.Set<JobVacancy>().AsNoTracking().SingleAsync(v => v.RequisitionId == id);
        Assert.False(v.IsActive); Assert.Equal(s.Ref["VACANCY_STATUS:DRAFT"],v.StatusId); Assert.Equal(2,v.Openings);
        Assert.Equal(3000m,v.SalaryMinimum); Assert.Equal(s.Position,v.PositionId); Assert.Equal(i.TargetDate,v.TargetStartDate);
        Assert.Equal(2,await db.Set<JobRequisitionApproval>().CountAsync(a => a.RequisitionId == id));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => RequestAction(db,s,s.Second,id,"approve"));
        Assert.Equal(1,await db.Set<JobVacancy>().CountAsync(v => v.RequisitionId == id));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => Services(db,s,s.Hr,true,true).Service.CreatePublicVacancyTokenAsync(v.Id,protection,default));
    }
    [Fact]
    public async Task Combined_requisition_HR_membership_not_role_claim_controls_salary_and_preserves_hidden_values()
    {
        await using var db = fixture.NewContext(); var s = await SeedCombinedRequisition(db);
        var i = CombinedInput(s); i.Action = "save"; i.Vacancy.SalaryMinimum = 3000; i.Vacancy.SalaryMaximum = 6000;
        var forged = Services(db,s,s.First,true,true).Service;
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(() => forged.RequisitionAsync(i,default));
        Assert.False(await db.Set<RequisitionVacancyDraft>().AnyAsync(d => d.CompanyId == s.Company));
        var hr = Services(db,s,s.Hr,true,true).Service; var id = await hr.RequisitionAsync(i,default);
        var membership = await db.UserRoles.SingleAsync(r => r.UserId == s.Hr && r.Role.RoleCode == "HR_MANAGER");
        membership.ValidUntil = new(2001,1,1); await db.SaveChangesAsync();
        i.Id = id; i.RowVersion = Version((await Request(db,id)).RowVersion); i.Vacancy.SalaryMinimum = i.Vacancy.SalaryMaximum = null;
        i.Vacancy.Title = "Non-HR update, salary retained";
        await hr.RequisitionAsync(i,default);
        var stored = await hr.RequisitionVacancyAsync(id,default);
        Assert.Null(stored.Details!.SalaryMinimum); Assert.Null(stored.Details.SalaryMaximum); // Expired HR membership cannot view salary, even with sensitive access.
        membership = await db.UserRoles.SingleAsync(r => r.UserId == s.Hr && r.Role.RoleCode == "HR_MANAGER");
        membership.ValidUntil = null; await db.SaveChangesAsync();
        stored = await hr.RequisitionVacancyAsync(id,default);
        Assert.Equal(3000m,stored.Details!.SalaryMinimum); Assert.Equal(6000m,stored.Details.SalaryMaximum);
        var readOnlyHr = Services(db,s,s.Hr,true,false).Service;
        Assert.True(await readOnlyHr.CanViewVacancySalaryAsync(default));
        Assert.False(await readOnlyHr.CanEditVacancySalaryAsync(default));
        Assert.Equal(3000m,(await readOnlyHr.RequisitionVacancyAsync(id,default)).Details!.SalaryMinimum);
        Assert.False(await forged.CanViewVacancySalaryAsync(default));
        var assignedOnly = Services(db,s,s.First).Service;
        Assert.False(await assignedOnly.CanViewVacancySalaryAsync(default));
        Assert.False(await assignedOnly.CanEditVacancySalaryAsync(default));
        var restricted = await Services(db,s,s.Hr,false,true).Service.RequisitionVacancyAsync(id,default);
        Assert.Null(restricted.Details!.SalaryMinimum); Assert.Null(restricted.Details.SalaryMaximum);
        var ciphertext = (await db.Set<RequisitionVacancyDraft>().AsNoTracking().SingleAsync(d => d.RequisitionId == id)).DetailsCiphertext;
        Assert.DoesNotContain("3000",System.Text.Encoding.UTF8.GetString(ciphertext));
    }
    [Theory]
    [InlineData(-1,2000)][InlineData(3000,-1)][InlineData(6000,3000)]
    public async Task Combined_requisition_invalid_HR_salary_never_saves(int min,int max)
    {
        await using var db = fixture.NewContext(); var s = await SeedCombinedRequisition(db);
        var i = CombinedInput(s); i.Action = "save"; i.Vacancy.SalaryMinimum = min; i.Vacancy.SalaryMaximum = max;
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(() => Services(db,s,s.Hr,true,true).Service.RequisitionAsync(i,default));
        Assert.False(await db.Set<RequisitionVacancyDraft>().AnyAsync(d => d.CompanyId == s.Company));
    }
    [Fact]
    public async Task Combined_requisition_reject_cancel_scope_and_stale_salary_do_not_create_vacancies()
    {
        await using var db = fixture.NewContext(); var s = await SeedCombinedRequisition(db);
        var i = CombinedInput(s); var id = await Services(db,s,s.First,true,true).Service.RequisitionAsync(i,default);
        await RequestAction(db,s,s.Hr,id,"reject");
        Assert.False(await db.Set<JobVacancy>().AnyAsync(v => v.RequisitionId == id));
        var other = await SeedCombinedRequisition(db);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => RequestAction(db,other,other.Hr,id,"salary",1000,2000));
        i = new() { CreationKey = Guid.NewGuid(), Action = "save" }; id = await Services(db,s,s.First,true,true).Service.RequisitionAsync(i,default);
        await RequestAction(db,s,s.First,id,"cancel");
        Assert.Equal(s.Ref["REQUISITION_STATUS:CANCELLED"],(await Request(db,id)).StatusId);
        i = CombinedInput(s); id = await Services(db,s,s.First,true,true).Service.RequisitionAsync(i,default);
        await RequestAction(db,s,s.Hr,id,"approve"); var stale = (await Request(db,id)).RowVersion;
        await RequestAction(db,s,s.Hr,id,"salary",3000,6000);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => Services(db,s,s.Hr,true,true).Service.RequisitionAsync(new() { Id = id, RowVersion = Version(stale), Action = "salary", Vacancy = new() { SalaryMinimum = 1, SalaryMaximum = 2 } },default));
        Assert.Equal(3000m,(await Services(db,s,s.Hr,true,true).Service.RequisitionVacancyAsync(id,default)).Details!.SalaryMinimum);
    }
    [Fact]
    public async Task Combined_requisition_legacy_approved_completion_preserves_approval_history()
    {
        await using var db = fixture.NewContext(); var s = await SeedCombinedRequisition(db);
        var r = new JobRequisition { CompanyId = s.Company, PositionId = s.Position, DepartmentId = s.Company, ReasonId = s.Ref["REQUISITION_REASON:NEW_POSITION"],
            RequisitionNo = "LEGACY" + s.Company, Headcount = 2, StatusId = s.Ref["REQUISITION_STATUS:APPROVED"], CreatedBy = s.First, TargetStartDate = new(2027,1,1) };
        db.Add(r); await db.SaveChangesAsync();
        db.Add(new JobRequisitionApproval { RequisitionId = r.Id, LevelNo = 1, ApproverUserId = s.Hr, Decision = "APPROVED", Comment = "Original permanent record" }); await db.SaveChangesAsync();
        var i = CombinedInput(s); i.Id = r.Id; i.RowVersion = Version(r.RowVersion); i.Action = "complete-vacancy";
        await Services(db,s,s.First,true,true).Service.RequisitionAsync(i,default);
        Assert.False(await db.Set<JobVacancy>().AnyAsync(v => v.RequisitionId == r.Id));
        await RequestAction(db,s,s.Hr,r.Id,"salary",2000,4000);
        Assert.Equal(1,await db.Set<JobVacancy>().CountAsync(v => v.RequisitionId == r.Id));
        Assert.Equal("Original permanent record",(await db.Set<JobRequisitionApproval>().SingleAsync(a => a.RequisitionId == r.Id)).Comment);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => RequestAction(db,s,s.Hr,r.Id,"complete-vacancy"));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => Services(db,s,s.Hr,true,true).Service.SaveAsync("job-vacancies",new() { RequisitionId = r.Id, PositionId = s.Position, Title = "FORGED STANDALONE", Openings = 1, OpeningDate = new(2020,1,1), Status = "DRAFT" },default));
    }
    [Fact]
    public async Task Combined_requisition_approved_specification_locked_but_open_close_still_work()
    {
        await using var db = fixture.NewContext(); var s = await SeedCombinedRequisition(db); var i = CombinedInput(s);
        var id = await Services(db,s,s.First,true,true).Service.RequisitionAsync(i,default);
        await RequestAction(db,s,s.Hr,id,"approve"); await RequestAction(db,s,s.Hr,id,"salary",3000,6000); await RequestAction(db,s,s.Second,id,"approve");
        var service = Services(db,s,s.Hr,true,true).Service;
        async Task<RecruitmentInput> Operational(string status)
        {
            var v = await db.Set<JobVacancy>().AsNoTracking().SingleAsync(v => v.RequisitionId == id);
            return new() { Id = v.Id, RowVersion = Version(v.RowVersion), RequisitionId = id, Title = v.Title, Description = v.Description, Requirements = v.Requirements,
                Openings = v.Openings, PositionId = v.PositionId, OpeningDate = v.OpeningDate, ClosingDate = v.ClosingDate, HiringManagerId = v.HiringManagerId,
                VacancyBranchId = v.BranchId, VacancyEmploymentTypeId = v.EmploymentTypeId, Status = status };
        }
        var forged = await Operational("DRAFT"); forged.Description = "Unauthorised material change";
        await Assert.ThrowsAsync<EmployeeRuleException>(() => service.SaveAsync("job-vacancies",forged,default));
        var open = await Operational("OPEN"); await service.SaveAsync("job-vacancies",open,default);
        Assert.NotEmpty(await service.CreatePublicVacancyTokenAsync(open.Id!.Value,protection,default));
        await service.SaveAsync("job-vacancies",await Operational("CLOSED"),default);
        var closed = await db.Set<JobVacancy>().AsNoTracking().SingleAsync(v => v.RequisitionId == id);
        Assert.False(closed.IsActive); Assert.Equal(3000m,closed.SalaryMinimum);
    }
}
