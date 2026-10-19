# Individual emergency access — development implementation

Disabled by default. This change is not authorization to migrate or enable live HRMS.
It does not convert, duplicate, delete or relink existing users, employees, groups,
salaries or historical audits. Real developers should retain their login ID and be
linked to their verified, existing staff record through the normal HR process. HR
must establish employment, salary and payroll eligibility independently of privileges.
Use the read-only inventory in `117_VerifyIndividualEmergencyAccess.sql` before
agreeing an account-to-employee mapping. No automatic mapping or invented salary.

## No independent approver / authentication unavailable

There is deliberately no in-app override, shared password, self-approval, automatic
escalation or hidden emergency login. Maintain at least two independently verified
operators/approvers, preferably an alternate on-call roster in different locations.
Contact the incident coordinator and alternate approver first. If none is available,
do not activate this feature. Contain the incident with already-authorized operational
controls; invoke the separately approved infrastructure recovery runbook instead.

That runbook must identify named custodians, independent authorization, out-of-band
identity verification, hardware-backed infrastructure authentication, ticketed scope,
short-lived access, external evidence, backups, rollback and retrospective review.
If a critical containment action is permitted by a pre-approved incident policy,
it uses that policy's infrastructure authority, not bypassed HRMS approval. Without
such policy/authority, stop and escalate to the owner. Restoring infrastructure does
not approve HR transactions or mint an HRMS emergency session.

Essential tasks intentionally outside initial in-app scope: authentication/provider
configuration repair; privileged-account recovery; lost-device/MFA reset; permission
repair; data-protection key recovery; backup restore; service/network/database recovery.
These can be essential during an outage but need separately approved runbooks and
infrastructure controls. Never add them as unrestricted “all modules” privileges.
MFA reset requires independent identity verification, revocation of existing sessions
and old credentials, protected re-enrollment, and an attributable incident record.

## Workflow and boundaries

1. Security custodian provisions explicit, expiring individual/company eligibility
   using a separately approved change. Existing roles alone confer no eligibility.
2. Individual signs in normally, re-enters password, enrolls their own authenticator
   and confirms a TOTP. Setup secret is shown once, never in logs or TempData.
3. Requester supplies an incident reason and minimum recovery task set, password and
   fresh TOTP. Request expires after 15 minutes; it grants no privileges.
4. Another eligible human signs in and approves or rejects with password + fresh TOTP.
   Same user or same linked employee cannot approve. Approval expires in five minutes.
5. Requester activates in the original login/company with password + fresh TOTP.
   Session lasts exactly 15 minutes without sliding extension. A separate HttpOnly,
   SameSite=Strict cookie contains a random secret; SQL stores only its hash.
6. Active login is restricted server-side to the console and approved technical tools,
   even if its normal group has Super Admin rights. Deleting the emergency cookie
   does not escape the active-login restriction. Other independent logins retain their
   normal rights; this feature is not a retroactive replacement for all-role policy.
7. Owner may terminate without another OTP to reduce privileges; an independent
   approver can revoke with reauthentication. Password/account/company/grant changes
   invalidate access. Relinking either individual's employee identity also invalidates
   the original approval. Expiry is checked on every request, not by a browser countdown.

Tools: redacted database reachability; unlock an eligible ordinary staff account;
revoke its normal login sessions. No employee listings, salary data, password changes,
MFA resets, role/company grants, recruitment/payroll/leave decisions or self-approvals.
Targets must be active linked staff in the current company, distinct from requester
and approver; privileged/approval/security-edit/action-granted accounts are excluded.
The target filter is deliberately conservative. Do not relax it to recover an admin.

## Audit protection

Session lifecycle, denied and failed commands, HTTP emergency attempts, list/review
reads and tool changes use the existing audit log with individual user ID, actual
employee ID when available, company, session UUID, reason, timestamps and redacted
before/after state. Passwords, OTPs, setup secrets, tokens and hashes are excluded.
Task changes and their audits commit together. Denials/lockout counters and consumed
OTP steps use a separate transaction so business rollback does not erase evidence.
Unavailable required audit storage fails closed. No claim is made that an unavailable
database can record its own outage; external infrastructure monitoring is necessary.
Normal application-wide audit coverage remains as before; this feature does not add
full before/after logging to every unrelated legacy workflow.

EF rejects modifying/deleting shared and payroll audits. Migration adds SQL triggers.
Use a non-owner, non-sysadmin application SQL identity with no ALTER/CONTROL, and DENY
UPDATE, DELETE on both audit tables; retain INSERT/SELECT only. Runtime identity must
not provision emergency eligibility: DENY INSERT, UPDATE, DELETE on
`dbo.emergency_access_grants` (provision with a separate custodian identity).
No in-app grant editor is provided. SQL owners can bypass application controls and
disable triggers. Independent append-only/off-host audit export and alerting are
deployment requirements, not capabilities implemented by a local database trigger.

## Deployment — requires separate approval

1. Backup and record counts/relationships; rehearse SQL 116 on a disposable restored
   database. Run verification 117 and all tests. Review framework/dependency warnings.
2. Approve the real-person account/staff mapping and a normal-permission transition
   matrix separately. Broad existing SYSTEM_DEVELOPER/SUPER_ADMIN bypasses are preserved,
   not silently removed. Production must not enable this feature until that policy
   is resolved; otherwise users may already possess equivalent normal privileges.
3. Approve live migration, least-privilege SQL identity, off-host audit retention,
   protected backup/data-protection keys, TLS, trusted proxy configuration, clock sync,
   monitoring and the independent recovery roster/runbook. Protect root keys separately
   from the database. Database-resident data-protection keys alone do not defend against
   a database administrator obtaining both keys and encrypted authenticator seeds.
4. Set SQL session context `HRMS_EmergencySchemaApproved` to integer 1 only after that
   approval; apply `116_IndividualEmergencyAccess.sql` manually as migration custodian. It adds
   four tables, constraints/indexes and append-only triggers; no existing user/audit
   columns or business rows are rewritten. Run 117, verify actual SQL permissions.
5. Provision individually approved, expiring grants using the reviewed template.
   No seed eligibility, default credentials or automatic MFA enrollment is included.
6. Deploy disabled; smoke-test existing login/HR/payroll. Development only: set
   `EmergencyAccess__Enabled=true` against a disposable database and navigate to
   `/Dashboard/EmergencyAccess` after signing in again. Default config remains false.
7. Production requires separate explicit approval and all three flags:
   `EmergencyAccess__Enabled`, `EmergencyAccess__ProductionEnabled`,
   `EmergencyAccess__ProductionControlsApproved`. HTTPS is mandatory outside Development.
   Flags are operational attestations, not automatic proof of infrastructure compliance.

Disable activation by clearing Enabled. Existing sessions are revoked when next
presented; per-request checks immediately prohibit tasks. Login revocations remain
effective even while activation is disabled. Never roll back by deleting audit or
staff data. Retain schema/history; do not roll back to a binary that ignores live
emergency sessions or login revocations. Terminate sessions and verify before rollback.

## Known limitations / verification obligations

TOTP is not phishing-resistant; protect against phishing, clock drift and stolen
session cookies. Codes accept current/previous 30-second step, never future steps,
and are single-use with persistent lockout. SQL serialization/rowversion protects
concurrent decisions. Physical key custody, external alert/export, reverse-proxy TLS
and infrastructure disaster recovery require environment-specific verification.
The session list is bounded to 100 and per-session audit to 200 latest events; full
retention remains in the existing audit store for authorized incident review.
Expiry persistence is lazy (next authenticated request/list); expired permissions
are never usable. No background expiry sweeper or notification email is introduced.
An uncertain SQL commit returns unavailable rather than replaying a security action;
inspect its recorded state before retrying. Do not claim production readiness from
development unit tests alone.

### Existing dependency advisory found during verification

NuGet's live vulnerability query on 19 October 2026 flagged the existing transitive
`System.Security.Cryptography.Pkcs` 10.0.0 package (not introduced by Otp.NET):
[high-severity advisory](https://github.com/advisories/GHSA-846f-f764-76mx) and
[moderate-severity advisory](https://github.com/advisories/GHSA-2fmv-rv2c-59x7).
Microsoft lists 10.0.13 as the high-severity package fix. The development test host
reports .NET 10.0.11. Schedule and verify the supported package/runtime security
updates before production enablement. This feature does not install or restart
the system runtime, nor claim those pre-existing advisories have been remediated.
