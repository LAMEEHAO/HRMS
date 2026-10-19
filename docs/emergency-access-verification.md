# Emergency access implementation and verification

Historical verification report for the isolated implementation below. The same
feature is now also available in the local HQHRMS checkout; follow
[LOCAL-EMERGENCY-TEST.md](LOCAL-EMERGENCY-TEST.md) for its existing-HRMS local launcher.
The existing HRMS database was migrated on 19 October 2026 following separate explicit
approval; see the current deployment record below. Emergency access stays disabled
for normal runs. The original isolated worktree is retained separately.

Development worktree: `/Users/lameehao/Documents/Codex/hrms-integration-20261015`

Branch: `development/individual-emergency-access`, based on Main_New_UI `e829a6f`.
At the original verification, the primary
`/Users/lameehao/HQHRMS` Main_New_UI checkout had not been changed. The later local-only
copy/launcher and subsequently approved HRMS migration are documented below.

## Current deployment record — 19 October 2026

- Latest full tests from the HQHRMS checkout: **368 / 368 passed**, none skipped;
  test execution duration 4 minutes 56 seconds. UI logic: **57 / 57 passed**.
- Local app/launcher builds passed; known package advisories remain documented below.
- Applied SQL 116 to the configured HRMS database after a successful COPY_ONLY,
  CHECKSUM backup and RESTORE VERIFYONLY. Backup is retained in the SQL Server's
  configured backup directory as `HRMS_before_emergency_20261019_051654.bak`.
- Deployment wrapped all migration batches and before/after checks in one transaction.
  Row counts and BINARY_CHECKSUM aggregates matched across **137 existing tables**.
  These checks detect accidental data changes but are not a cryptographic integrity proof.
- Four feature tables and both enabled audit-protection triggers verified; SQL 117 passed.
- **Zero emergency grants; zero active emergency sessions.** No real account, employee,
  role assignment, salary, payroll row or historical audit was intentionally changed.
- No application restart, production feature enablement or live recovery action was
  performed. Select requester/independent approver separately before provisioning access.
- This change set is prepared for Main_New_UI publication at the user's request;
  the original isolated development worktree remains separate.

## Implemented

- Explicit individual/company eligibility, verified existing staff links and normal
  account authentication; no fake employee, shared login or automatic role grants.
- Protected authenticator enrollment, password + single-use TOTP for requests,
  decisions and activation; persistent password/MFA failure counters and lockouts.
- Independent approval (both user and employee identities), expiring request/approval
  windows, 15-minute active sessions, login/company binding and hashed session secrets.
- Server-side allowlist during emergency mode, including when normal role is Super Admin
  or the emergency cookie is deleted. Own/approver employee relinking invalidates approval.
- Diagnostics, ordinary same-company staff unlock and login revocation only. No
  payroll, salary, leave, recruitment, role, password or MFA-reset capabilities.
- Atomic task/audit changes, independently persisted denial evidence, audit review,
  append-only EF guards and SQL triggers; deletion of payroll test runs is forbidden.
- Dedicated responsive recovery screens, restricted navigation entry, CSRF validation,
  no-store responses, frame blocking and no-referrer policy. No passwords/OTPs in URLs,
  page model, redisplayed values, TempData or audit payloads.

## Files changed

| Area | Files |
| --- | --- |
| Models/options/mapping | `Models/EmergencyAccess.cs`, `Options/EmergencyAccessOptions.cs`, `Data/EmergencyAccessMapping.cs`, `Data/HrmsDbContext.cs` |
| Security engine | `Services/EmergencyAccessService.cs`, `Services/EmergencyAccessService.Sessions.cs`, `Services/EmergencyAccessService.Tasks.cs`, `Services/EmergencyAccessMiddleware.cs` |
| Normal login integration | `Program.cs`, `Pages/Login.cshtml.cs`, `Services/SessionStamp.cs`, `HRMS.Login.csproj` (Otp.NET 1.4.1) |
| Console/tools | `Pages/Dashboard/EmergencyAccess.cshtml`, `Pages/Dashboard/EmergencyAccess.cshtml.cs`, `Pages/Dashboard/EmergencyTasks.cshtml`, `Pages/Dashboard/EmergencyTasks.cshtml.cs` |
| Shared UI | `Pages/Shared/_EmergencyLayout.cshtml`, `Pages/Shared/_EmergencyFactors.cshtml`, `Pages/Shared/_DashboardLayout.cshtml`, `wwwroot/css/emergency-access.css` |
| Audit preservation | `Data/HrmsDbContext.Notifications.cs`, `Pages/Payroll/PayrollRecords.cshtml.cs` |
| Database artifacts | `Database/116_IndividualEmergencyAccess.sql`, `Database/117_VerifyIndividualEmergencyAccess.sql`, `Database/EmergencyEligibility.sql.template` |
| Tests | `tests/HRMS.Tests/EmergencyAccessTests.cs`, `tests/HRMS.Tests/EmergencyAccessHttpTests.cs`, `tests/HRMS.Tests/EmergencyAccessMigrationTests.cs`, `tests/HRMS.Tests/LeavePayrollMergeTests.cs` |
| Documentation | `docs/individual-emergency-access.md`, this report |

## Database requirements — manual approval only

Four new tables are necessary to avoid repurposing employees or changing required
columns in existing login/audit tables:

1. `emergency_access_grants`: independently authorized, expiring company/task scope.
2. `emergency_mfa_credentials`: protected seed, enrollment and replay/lockout state.
3. `emergency_access_sessions`: recorded subject snapshots, binding, independent
   approver, requested scope, expiry and lifecycle evidence.
4. `emergency_login_revocations`: login invalidation without changing passwords/salaries.

Migration 116 also adds append-only triggers to shared/payroll audit tables and requires
explicit SQL session-context approval. It is not wired into startup or automatic setup.
No existing account IDs, memberships, employee/salary rows or history are rewritten.
Existing account-to-staff mapping must be verified with HR before provisioning access;
no account or salary has been fabricated or automatically converted.

## Verification evidence

- Full regression suite: **366 / 366 passed**, 5.4046 minutes. Covers existing login,
  account recovery, employee/access-rights, leave/payroll, recruitment and audit workflows.
- Existing UI logic suite: **57 / 57 passed** (`node --test tests/ui/*.logic.cjs`).
- Final targeted rerun: **45 / 45 passed**, including the two new identity-relinking
  cases plus emergency, normal-cookie/session and leave/payroll compatibility checks.
- Final updated HTTP/cookie cases: **2 / 2 passed**, explicitly rechecking anonymous
  requests, CSRF, tampered/removed secrets, route blocking and factor-free termination.
- Application and Razor compilation succeeds; 37 existing nullable/unread-parameter
  warnings, plus an existing nullable warning in the test project. No new compiler errors.
- `git diff --check` passed. At original verification Main_New_UI was clean at `e829a6f`;
  the later local test integration is uncommitted on top of that base.

All database tests use disposable `HRMS_Tests_*` databases with fictional identities.
The general fixture disables legacy foreign keys to permit small fixtures; the separate
emergency migration test creates new feature FKs enabled and verifies rejection of an
invalid FK. Migration is rehearsed twice, existing user/audit data preserved, SQL audit
update/delete denied and audit append still works. No live migration or real email.

Emergency coverage includes anonymous/ineligible/disabled access, password/reason/scope
validation, enrollment, MFA replay after rollback, lockout, independent approval and
rejection, concurrent/retried requests/decisions, approval expiry, exact 15-minute expiry,
manual/independent termination, employee/grant/company/password invalidation, tampered
or removed cookie, forged cross-company/self/admin targets, normal login revocation,
CSRF forms, cookie flags, individual audit identity, append-only protection and simulated
audit-storage failure rolling back an account-unlock operation.

Raw full-suite evidence: `/private/tmp/hrms-emergency-full-suite.trx` (local, temporary).
The SQL runner obtains local test-server configuration without printing credentials and
creates/drops only disposable fixture databases. No SMTP integration is used for these tests.

## Production blockers / deployment

This is a verified development implementation, not a production-security certification.
Do not enable until the separate approvals and operational requirements in the
[deployment and recovery runbook](individual-emergency-access.md) are satisfied.

Important remaining issues:

- Existing broad normal SYSTEM_DEVELOPER/SUPER_ADMIN permissions were deliberately
  preserved. A separately approved normal-access transition is still required.
- No approver or no normal authentication means no in-app elevation. Essential
  privileged-account, MFA, configuration, key and backup recovery use the separately
  authorized infrastructure runbook, not a bypass or single-person self-approval.
- Production SQL least privilege, grant-provisioning separation, external append-only
  audit retention/alerting, independent key custody, TLS/proxy and clock controls still
  require environment-specific implementation/verification. SQL owners can bypass triggers.
- TOTP is not phishing-resistant. Expiry persistence is request-driven; session/audit
  UI shows bounded recent history. Audit database failure cannot log its own outage.
- Live NuGet scanning found pre-existing `System.Security.Cryptography.Pkcs` 10.0.0
  high/moderate advisories. Package and supported runtime security updates are required
  before production enablement; see advisory links in the runbook. No runtime was upgraded.

Deployment order: review mapping/policy → approve infrastructure controls and live
migration → backup/rehearse → apply SQL 116 + verify 117 → independently provision
time-bound individual grants → deploy disabled → approve production enablement separately.
All three feature flags default false. No production changes are included in this handoff.
