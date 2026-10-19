namespace HrmsLogin.Models;

[Flags]
public enum EmergencyTask { Diagnostics = 1, UnlockAccount = 2, RevokeSessions = 4 }

public sealed class EmergencyAccessGrant
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public long CompanyId { get; set; }
    public long ApprovedByUserId { get; set; }
    public bool CanOperate { get; set; }
    public bool CanApprove { get; set; }
    public EmergencyTask Tasks { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset ValidFrom { get; set; }
    public DateTimeOffset ValidUntil { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class EmergencyMfaCredential
{
    public long UserId { get; set; }
    public string ProtectedSecret { get; set; } = "";
    public DateTimeOffset EnrollmentExpiresAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public long LastAcceptedStep { get; set; } = -1;
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class EmergencyAccessSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long UserId { get; set; }
    public long? EmployeeId { get; set; }
    public long CompanyId { get; set; }
    public long? ApproverUserId { get; set; }
    public long? ApproverEmployeeId { get; set; }
    public string LoginBindingHash { get; set; } = "";
    public string AuthenticationStamp { get; set; } = "";
    public string? SecretHash { get; set; }
    public string Reason { get; set; } = "";
    public EmergencyTask Tasks { get; set; }
    public string State { get; set; } = "PENDING";
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? TerminatedAt { get; set; }
    public long? TerminatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class EmergencyLoginRevocation
{
    public long UserId { get; set; }
    public DateTimeOffset RevokedAt { get; set; }
}
