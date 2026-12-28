using System.ComponentModel.DataAnnotations;

namespace HrmsLogin.Services;

public sealed class RequisitionVacancyInput
{
    [StringLength(200)] public string? Title { get; set; }
    public long? HiringManagerId { get; set; }
    public long? BranchId { get; set; }
    public long? EmploymentTypeId { get; set; }
    public DateOnly? OpeningDate { get; set; }
    public DateOnly? ClosingDate { get; set; }
    [StringLength(2000)] public string? PublicSummary { get; set; }
    [StringLength(4000)] public string? Description { get; set; }
    [StringLength(4000)] public string? Requirements { get; set; }
    [StringLength(4000)] public string? PublicBenefits { get; set; }
    public decimal? SalaryMinimum { get; set; }
    public decimal? SalaryMaximum { get; set; }
}
