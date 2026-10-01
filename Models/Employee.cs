using HrmsLogin.Models.EmployeeDetails;

namespace HrmsLogin.Models;

public sealed class Employee
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long BranchId { get; set; }
    public string? EmployeeNo { get; set; }
    public string? FullName { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    // Inverse Navigation Properties
    public ICollection<EmployeeOvertimePay> Overtimes { get; set; } = new List<EmployeeOvertimePay>();
    public ICollection<EmployeeSalary> Salaries { get; set; } = new List<EmployeeSalary>();
    public ICollection<Payslip> Payslips { get; set; } = new List<Payslip>();
}