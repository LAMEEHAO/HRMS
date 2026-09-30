using System.ComponentModel.DataAnnotations;
namespace HrmsLogin.Services;
public sealed class OnboardingInput
{
    public long Id {get;set;}
    [Required] public string RowVersion {get;set;}="";
    [Required] public string EmployeeVersion {get;set;}="";
    public string Operation {get;set;}="";
    public long? BankId {get;set;}
    [StringLength(200)] public string? AccountHolder {get;set;}
    [RegularExpression("^[0-9 -]{4,40}$")] public string? AccountNumber {get;set;}
    [StringLength(200)] public string? ContactName {get;set;}
    [Phone,StringLength(50)] public string? ContactNumber {get;set;}
    public long? RelationshipId {get;set;}
    [StringLength(200)] public string? DependantName {get;set;}
    public DateOnly? DateOfBirth {get;set;}
    public bool DependantsReviewed {get;set;}
}
