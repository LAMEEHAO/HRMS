using HQHRMS.Models;

namespace HQHRMS.Services;

public record NavModule(string Id, string Label, string Short, string Href, string[] Roles);
public record KpiNavItem(string Href, string Label, string Match, string[] Roles);
public record LearningNavItem(string Href, string Label, string Match, string[] Roles);
public record PayrollNavItem(string Href, string Label, string Match, string[] Roles);
public record eLeaveNavItem(string Href, string Label, string Match, string[] Roles);

public static class NavCatalog
{
    public static readonly NavModule[] Modules =
    [
        new("employee", "Employee List","EL","/EmployeeDetails/List", ["hr_manager","superadmin"]),
        new("recruitment", "Recruitment", "RC", "/Recruitment", ["hr_manager", "superadmin"]),
        new("kpi", "KPI & Appraisal", "KPI", "/Kpi", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("payroll", "Payroll", "PR", "/HrPayroll/Payslip/Payslip", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("e-leave", "E-Leaves", "EL", "/HrPayroll/Leave/Leave", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("learning", "Learning (LMS)", "LMS", "/Learning", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("tasks", "Task & Maintenance", "TM", "/Tasks", ["building_manager", "staff", "superadmin"]),
        new("applications", "My Applications", "AP", "/Applications", ["candidate"]),
        new("requests", "My Requests", "RQ", "/Requests", ["resident"]),
    ];

    public static readonly KpiNavItem[] KpiSubnav =
      [
        new("/Kpi", "Corporate KPI", "exact", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("/Kpi/Site", "Site Operational KPI", "prefix", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("/Kpi/Scorecard", "Staff Scorecard", "prefix", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("/Kpi/Appraisal", "360° Appraisal", "prefix", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("/Kpi/Cycles", "Appraisal Cycles", "prefix", ["hr_manager", "superadmin"]),
        new("/Kpi/Resignation", "AI Resignation Risk", "prefix", ["hr_manager"]),
        new("/Kpi/Training", "AI Training Recs", "prefix", ["hr_manager", "building_manager", "superadmin"]),
    ];


    /* test for employee view only
        public static readonly EmployeeNavItem[] EmployeeSubnav =
        [
            new("/Kpi", "Corporate KPI", "exact", ["hr_manager", "building_manager", "staff", "superadmin"]),
            new("/Kpi/Site", "Site Operational KPI", "prefix", ["hr_manager", "building_manager", "staff", "superadmin"]),
            new("/Kpi/Scorecard", "Staff Scorecard", "prefix", ["hr_manager", "building_manager", "staff", "superadmin"]),
            new("/Kpi/Appraisal", "360° Appraisal", "prefix", ["hr_manager", "building_manager", "staff", "superadmin"]),
            new("/Kpi/Cycles", "Appraisal Cycles", "prefix", ["hr_manager", "superadmin"]),
            new("/Kpi/Resignation", "AI Resignation Risk", "prefix", ["hr_manager"]),
            new("/Kpi/Training", "AI Training Recs", "prefix", ["hr_manager", "building_manager", "superadmin"]),
        ];
    */
    public static readonly LearningNavItem[] LearningSubnav =
    [
        new("/Learning/Dashboard", "Learning Dashboard", "exact", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("/Learning/Catalog", "Course Catalog", "prefix", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("/Learning/Courses", "Course Management", "prefix", ["hr_manager", "superadmin"]),
        new("/Learning/Catalog/Certificates", "My Certificates", "exact", ["hr_manager", "building_manager", "staff", "superadmin"]),
    ];

    public static readonly PayrollNavItem[] PayrollSubnav =
    [
        new("/HrPayroll/Payslip/Payslip", "My Payslips", "exact", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("/HrPayroll/Payroll/Payroll", "Payroll Run", "exact", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("/HrPayroll/Payroll/PayrollSetup", "Payroll Setup", "exact", ["hr_manager", "building_manager", "staff", "superadmin"])
    ];

    public static readonly eLeaveNavItem[] eLeaveSubnav =
    [
        new("/HrPayroll/Leave/Leave", "My Leave", "exact", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("/HrPayroll/Leave/LeavePolicy", "Leave Policy", "exact", ["hr_manager", "building_manager", "staff", "superadmin"]),
        new("/HrPayroll/Leave/LeaveSetup", "LeaveSetup", "exact", ["hr_manager","superadmin"]),
        new("/HrPayroll/Leave/HolidayCalendar", "Holiday Calendar", "exact", ["hr_manager", "superadmin"]),
        new("/HrPayroll/Approval/LeaveApprovals", "Leave Approvals", "exact", ["hr_manager", "building_manager", "staff", "superadmin"])

    ];

    public static IEnumerable<NavModule> ForRole(string role) =>
        Modules.Where(m => m.Roles.Contains(role));

    public static bool CanAccess(string role, string path)
    {
        if (string.IsNullOrEmpty(path) || path == "/") return true;
        var mod = Modules.FirstOrDefault(m =>
            path.Equals(m.Href, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(m.Href + "/", StringComparison.OrdinalIgnoreCase) ||
            (m.Id == "payroll" && path.StartsWith("/HrPayroll", StringComparison.OrdinalIgnoreCase)) ||
            (m.Href == "/Kpi" && path.StartsWith("/Kpi", StringComparison.OrdinalIgnoreCase)));
        return mod is null || mod.Roles.Contains(role);
    }

    public static bool CanManageKpi(string role) =>
        role is "superadmin" or "hr_manager";

    public static string RoleLabel(string role) => role switch
    {
        "superadmin" => "Super Admin",
        "hr_manager" => "HR Manager",
        "building_manager" => "Building Manager",
        "staff" => "Staff / Technician",
        "candidate" => "Candidate",
        "resident" => "Resident",
        _ => role
    };
}
