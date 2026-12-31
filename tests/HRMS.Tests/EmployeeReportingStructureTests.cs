using HrmsLogin.Services;
using Xunit;
namespace HRMS.Tests;
public sealed class EmployeeReportingStructureTests
{
    private static ReportingPerson P(long id,long? superior)=>new(id,$"HQ{id}",$"Employee {id}","IT","Engineer",superior);
    [Fact] public void Hierarchy_preserves_direct_and_indirect_relationships_without_duplicates(){
        var rows=EmployeeReportingStructure.Build([P(1,null),P(2,1),P(3,2),P(4,null)]);
        Assert.Equal(new long[]{1,2,3,4},rows.Select(r=>r.Person.Id));
        Assert.Equal(new[]{0,1,2,0},rows.Select(r=>r.Depth));Assert.All(rows,r=>Assert.Null(r.Issue));
        Assert.Equal("Employee 2 · HQ2",rows[2].ReportsTo);
    }
    [Fact] public void Manager_view_excludes_peers_ancestors_and_unrelated_employees(){
        var rows=EmployeeReportingStructure.Build([P(1,null),P(2,1),P(3,2),P(4,1),P(5,null)],2);
        Assert.Equal(new long[]{2,3},rows.Select(r=>r.Person.Id));Assert.Equal("Outside displayed hierarchy",rows[0].ReportsTo);
        Assert.Empty(EmployeeReportingStructure.Build([P(1,null)],99));
    }
    [Fact] public void Invalid_links_are_flagged_and_cycles_do_not_loop_or_hide_employees(){
        var rows=EmployeeReportingStructure.Build([P(1,1),P(2,3),P(3,2),P(4,999),P(5,3)]);
        Assert.Equal(5,rows.Count);Assert.Equal(5,rows.Select(r=>r.Person.Id).Distinct().Count());
        Assert.Equal("Reports to self",rows.Single(r=>r.Person.Id==1).Issue);
        Assert.Equal("Circular reporting link",rows.Single(r=>r.Person.Id==2).Issue);
        Assert.Equal("Circular reporting link",rows.Single(r=>r.Person.Id==3).Issue);
        Assert.Equal("Supervisor unavailable or outside company",rows.Single(r=>r.Person.Id==4).Issue);
        Assert.Null(rows.Single(r=>r.Person.Id==5).Issue);
    }

    [Fact]
    public void An_existing_link_is_flagged_when_the_supervisor_changes_position()
    {
        var employee = P(2, 1) with { RequiredSupervisorPositionId = 10 };
        var supervisor = P(1, null) with { PositionId = 10 };
        Assert.Null(EmployeeReportingStructure.Build([supervisor, employee])[1].Issue);

        var rows = EmployeeReportingStructure.Build([supervisor with { PositionId = 20 }, employee]);
        Assert.Equal("Supervisor position mismatch.", rows[1].Issue);
        Assert.Equal("Employee 1 · HQ1", rows[1].ReportsTo);
    }

    [Fact]
    public void Supervisor_options_exclude_wrong_positions_lower_grades_and_subordinates()
    {
        var employee = P(1, 2) with { RequiredSupervisorPositionId = 10, PositionGradeLevel = 4, AssignmentGradeLevel = 4 };
        var oldSupervisor = P(2, null) with { PositionId = 20, AssignmentGradeLevel = 7 };
        var eligibleManager = P(3, null) with { PositionId = 10, AssignmentGradeLevel = 7 };
        var lowerGrade = P(4, null) with { PositionId = 10, AssignmentGradeLevel = 3 };
        var outsideDepartment = P(5, null) with { PositionId = 20, AssignmentGradeLevel = 10 };
        var subordinate = P(6, 1) with { PositionId = 10, AssignmentGradeLevel = 7 };
        ReportingPerson[] people = [employee, oldSupervisor, eligibleManager, lowerGrade, outsideDepartment, subordinate];
        var options = EmployeeReportingStructure.EligibleSupervisors(people, [employee], people);
        Assert.Equal(new[] { eligibleManager.Id }, options[employee.Id]);
    }
}
