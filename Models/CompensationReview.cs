using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
namespace HrmsLogin.Models;
[Table("compensation_reviews")]
public sealed class CompensationReview
{
 public long Id {get;set;}
 public long CompanyId {get;set;}
 public long EmployeeId {get;set;}
 public long? AppraisalId {get;set;}
 public long? CertificateId {get;set;}
 public int? AppraisalRevision {get;set;}
 public long SalaryHistoryId {get;set;}
 [MaxLength(24)] public string SalaryVersion {get;set;}="";
 [Column(TypeName="decimal(18,2)")] public decimal PreviousSalary {get;set;}
 [Column(TypeName="decimal(18,2)")] public decimal? ProposedSalary {get;set;}
 [Column(TypeName="decimal(18,2)")] public decimal BonusAmount {get;set;}
 public DateOnly EffectiveDate {get;set;}
 [MaxLength(7)] public string PayPeriod {get;set;}="";
 [MaxLength(1000)] public string Reason {get;set;}="";
 public string Evidence {get;set;}="";
 [MaxLength(20)] public string Status {get;set;}="Draft";
 public bool ActiveEvidence {get;set;}=true;
 public long CreatedBy {get;set;}
 public long ProposerEmployeeId {get;set;}
 public long? ApprovedBy {get;set;}
 public DateTimeOffset CreatedAt {get;set;}=DateTimeOffset.UtcNow;
 public DateTimeOffset? ApprovedAt {get;set;}
 public DateTimeOffset? AppliedAt {get;set;}
 [MaxLength(1000)] public string? DecisionReason {get;set;}
 public long? AppliedSalaryId {get;set;}
 public long? AppliedBonusId {get;set;}
 [Timestamp] public byte[] RowVersion {get;set;}=[];
}
