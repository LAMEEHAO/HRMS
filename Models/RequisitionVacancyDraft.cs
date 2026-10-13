namespace HrmsLogin.Models;

// One protected vacancy specification per requisition. No advertised vacancy exists until approval.
public sealed class RequisitionVacancyDraft
{
    public long RequisitionId { get; set; }
    public long CompanyId { get; set; }
    public long CreatedBy { get; set; }
    public Guid CreationKey { get; set; }
    public byte[] DetailsCiphertext { get; set; } = [];
    public long? SalaryCompletedBy { get; set; }
    public DateTimeOffset? SalaryCompletedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
