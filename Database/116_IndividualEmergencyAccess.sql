/* MANUAL migration. Never run automatically at application startup.
   Separate approval is required for any live database. No grants/accounts are seeded.
   Run with a migration identity, not the application's database identity. */
SET XACT_ABORT ON;
IF ISNULL(TRY_CONVERT(int, SESSION_CONTEXT(N'HRMS_EmergencySchemaApproved')),0) <> 1
 THROW 51159,'Explicit emergency schema approval is required.',1;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.emergency_access_grants','U') IS NULL
BEGIN
 CREATE TABLE dbo.emergency_access_grants (
  Id bigint IDENTITY PRIMARY KEY, UserId bigint NOT NULL, CompanyId bigint NOT NULL,
  ApprovedByUserId bigint NOT NULL, CanOperate bit NOT NULL, CanApprove bit NOT NULL,
  Tasks int NOT NULL, IsActive bit NOT NULL, ValidFrom datetimeoffset NOT NULL,
  ValidUntil datetimeoffset NOT NULL, RowVersion rowversion NOT NULL,
  CONSTRAINT FK_emergency_grant_user FOREIGN KEY(UserId) REFERENCES dbo.users(id),
  CONSTRAINT FK_emergency_grant_authorizer FOREIGN KEY(ApprovedByUserId) REFERENCES dbo.users(id),
  CONSTRAINT FK_emergency_grant_company FOREIGN KEY(CompanyId) REFERENCES dbo.companies(id),
  CONSTRAINT CK_emergency_grant_scope CHECK(Tasks BETWEEN 1 AND 7 AND UserId <> ApprovedByUserId
    AND ValidUntil > ValidFrom AND (CanOperate=1 OR CanApprove=1)),
  CONSTRAINT UX_emergency_grant UNIQUE(UserId,CompanyId));
END;
IF OBJECT_ID('dbo.emergency_mfa_credentials','U') IS NULL
BEGIN
 CREATE TABLE dbo.emergency_mfa_credentials (
  UserId bigint PRIMARY KEY, ProtectedSecret nvarchar(2000) NOT NULL,
  EnrollmentExpiresAt datetimeoffset NOT NULL, ConfirmedAt datetimeoffset NULL,
  LastAcceptedStep bigint NOT NULL, FailedAttempts int NOT NULL, LockedUntil datetimeoffset NULL,
  RowVersion rowversion NOT NULL,
  CONSTRAINT FK_emergency_mfa_user FOREIGN KEY(UserId) REFERENCES dbo.users(id),
  CONSTRAINT CK_emergency_mfa_attempts CHECK(FailedAttempts >= 0 AND LastAcceptedStep >= -1));
END;
IF OBJECT_ID('dbo.emergency_access_sessions','U') IS NULL
BEGIN
 CREATE TABLE dbo.emergency_access_sessions (
  Id uniqueidentifier PRIMARY KEY, UserId bigint NOT NULL, EmployeeId bigint NULL,
  CompanyId bigint NOT NULL, ApproverUserId bigint NULL, ApproverEmployeeId bigint NULL,
  LoginBindingHash nvarchar(64) NOT NULL, AuthenticationStamp nvarchar(100) NOT NULL,
  SecretHash nvarchar(64) NULL, Reason nvarchar(1000) NOT NULL, Tasks int NOT NULL,
  State nvarchar(20) NOT NULL, RequestedAt datetimeoffset NOT NULL, ApprovedAt datetimeoffset NULL,
  ActivatedAt datetimeoffset NULL, ExpiresAt datetimeoffset NOT NULL,
  TerminatedAt datetimeoffset NULL, TerminatedByUserId bigint NULL, RowVersion rowversion NOT NULL,
  CONSTRAINT FK_emergency_session_user FOREIGN KEY(UserId) REFERENCES dbo.users(id),
  CONSTRAINT FK_emergency_session_approver FOREIGN KEY(ApproverUserId) REFERENCES dbo.users(id),
  CONSTRAINT FK_emergency_session_company FOREIGN KEY(CompanyId) REFERENCES dbo.companies(id),
  CONSTRAINT CK_emergency_session_scope CHECK(Tasks BETWEEN 1 AND 7 AND LEN(Reason) >= 10
    AND (ApproverUserId IS NULL OR ApproverUserId <> UserId)
    AND State IN ('PENDING','APPROVED','ACTIVE','REJECTED','EXPIRED','REVOKED','TERMINATED')),
  CONSTRAINT CK_emergency_session_expiry CHECK(State <> 'ACTIVE' OR
    (ActivatedAt IS NOT NULL AND ApprovedAt IS NOT NULL AND ApproverUserId IS NOT NULL
     AND SecretHash IS NOT NULL AND ExpiresAt <= DATEADD(minute,15,ActivatedAt))));
 CREATE INDEX IX_emergency_session_binding ON dbo.emergency_access_sessions(UserId,LoginBindingHash,State);
 CREATE INDEX IX_emergency_session_company ON dbo.emergency_access_sessions(CompanyId,RequestedAt);
 CREATE UNIQUE INDEX UX_emergency_active_binding ON dbo.emergency_access_sessions(UserId,LoginBindingHash) WHERE State=N'ACTIVE';
END;
IF OBJECT_ID('dbo.emergency_login_revocations','U') IS NULL
BEGIN
 CREATE TABLE dbo.emergency_login_revocations (
  UserId bigint PRIMARY KEY, RevokedAt datetimeoffset NOT NULL,
  CONSTRAINT FK_emergency_revocation_user FOREIGN KEY(UserId) REFERENCES dbo.users(id));
END;
COMMIT;
GO
/* Defense in depth: application EF also rejects these operations. SQL owners can
   disable triggers; deploy a non-owner application identity and external audit sink. */
CREATE OR ALTER TRIGGER dbo.TR_audit_logs_append_only ON dbo.audit_logs
AFTER UPDATE, DELETE AS
BEGIN
 SET NOCOUNT ON;
 THROW 51160, 'Audit records are append-only.', 1;
END;
GO
IF OBJECT_ID('dbo.PayrollAuditLogs','U') IS NOT NULL
 EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_payroll_audit_append_only ON dbo.PayrollAuditLogs
 AFTER UPDATE, DELETE AS BEGIN SET NOCOUNT ON; THROW 51161, ''Payroll audit records are append-only.'', 1; END;');
GO
