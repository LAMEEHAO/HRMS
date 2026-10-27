namespace HrmsLogin.Options;

/// <summary>Enable only after the explicitly approved company-authorization migration.</summary>
public sealed class CompanyAuthorizationOptions
{
    public const string SectionName = "CompanyAuthorization";
    public bool Enabled { get; set; }
}
