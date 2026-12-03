namespace HrmsLogin.Models;

public class LeaveCarryForwardElection
{
    public int Id { get; set; }
    public long CompanyId { get; set; }
    public long EmployeeId { get; set; }
    public int LeaveTypeId { get; set; }
    public int FromYear { get; set; }
    public string Choice { get; set; } = "Carry";
    public decimal UnusedDays { get; set; }
    public int CapDays { get; set; }
    public DateTime ElectedAt { get; set; }
    public long? ElectedBy { get; set; }
}