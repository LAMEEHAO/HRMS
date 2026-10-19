namespace HrmsLogin.Options;

public sealed class EmergencyAccessOptions
{
    public const string SectionName = "EmergencyAccess";
    public bool Enabled { get; set; } = false;
    public bool ProductionEnabled { get; set; } = false;
    // Production remains blocked until the independently reviewed normal-role transition
    // and infrastructure audit controls have been deployed. No role is changed here.
    public bool ProductionControlsApproved { get; set; } = false;
}
