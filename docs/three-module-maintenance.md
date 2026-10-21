# System Setup, Employee Management and Asset Management maintenance

21 October 2026. Implemented locally on `Main_New_UI`; no GitHub push or HRMS database writes/migrations performed for this maintenance.

## System Setup

- Branch, Department and Position creation now uses the existing EF store-generated sequence defaults. The old composed `NEXT VALUE FOR` query failed on SQL Server.
- Company, Branch, Department, Position, Job Grade/company salary bands and HR reference saves use the existing transactional `HrSetupWriteService`. Occupied Positions cannot be deactivated or reassigned to another department/grade; occupied company grades cannot be deactivated. Existing employee-usage guards are retained.
- Successful changes produce structured, allowlisted before/after fields in the existing audit records. Actor identity and target company are retained; global references remain global. There is no duplicate audit store or historical reconstruction. If audit persistence fails, the business change rolls back.
- All six master edit/status handlers require a valid eight-byte rowversion and reject stale updates. Existing Create/Edit checks remain server-side.
- The six schema-readiness services now issue SELECT-only preflight checks instead of running schema repairs or backfills during page requests. Runtime system-parameter reads no longer insert defaults; Global inheritance and explicit company overrides remain supported. Explicit parameter-setup initialization remains separate.

## Employee Management

- Archived accounts are shown as **Archived login**, with a separate filter and recovery-review explanation. Archived email addresses are not exposed through that label. **No login account** means no linked account exists, including archived accounts; existing duplicate-account creation protection remains unchanged.
- The two former Team employment/contact placeholders redirect to the existing Team Employee List. Both aliases require the destination `team-employee-list` permission, retain TEAM scope, and do not grant company-wide access. A grant on only the old placeholder is not sufficient; review the existing destination grant separately if needed.
- No accounts, employee links, passwords, salaries or role assignments were changed.

## Asset Management

- Exit Clearance register, filters and detail use consistent review-required checks for completed cases, changed exits, outstanding/damaged items and foreign custody. Assignment snapshots and rehire boundaries are preserved. Register checks use one set-based query, not one detail query per row.
- Inventory edits retain one existing Asset audit event and now record allowlisted changed-field before/after values, including changed cost/serial fields. Sensitive audit details still require the existing View sensitive permission. Old incomplete events are not fabricated or backfilled.

## Database and deployment

The current HRMS database passed SELECT-only mapped-column readiness checks for all six master areas. **No migration is required on that checked database and none was applied.** A command interceptor blocked non-SELECT commands during verification; no normal host, email worker or scheduler was started.

`Database/CompanySupport.sql` is a manual compatibility script for an older schema, not an automatic migration. It requires explicit `ApproveHrMasterDataDeployment` session-context approval. The existing BranchSite, Department, Position, JobGrade and ReferenceData support scripts remain available for separately approved deployment; they contain legacy repair/backfill logic and must be reviewed and backed up before use. Do not run any support script merely to test this maintenance.

On a schema missing mapped columns, the master page fails closed with a deployment-preflight error rather than repairing the database. The check verifies mapped column presence, not every index, default, foreign key or SQL type. Deploy the normal built application and restart the local process to load code changes. This work does not add new menu rows or automatically alter access-right assignments.

## Verification and limits

- SQL-backed regression tests use newly created disposable `HRMS_Tests_*` databases, not HRMS business records.
- Tests cover real create handlers, employee-usage guards, required/stale versions, atomic audit failure, Global parameter inheritance, read-only readiness, archived login filtering, Team aliases, clearance register/detail parity, inventory audit fields and real Razor requests with CSRF/authentication/permission checks.
- UI tests are source/logic checks; they do not establish pixel-perfect browser rendering. No end-user password or real account was used for mutation tests.
- Existing compiler warnings remain. This is not a claim that every unrelated HRMS workflow is fixed; earlier e-Leave/payroll findings remain outside this three-module scope.
- The existing isolated browser suite ran after allowing the browser process to launch: 10/12 passed. Two recruitment approval-feedback fixtures timed out waiting for a success toast at desktop/mobile widths. Those fixtures and the toast code were not changed by this maintenance; this remains an outside-scope UI test limitation, not a passing result.
- Full .NET regression: **553/553 passed**, 0 skipped, 5m34s (`three-module-maintenance-full.trx`). Final expanded Grade/reference-data handler and Team-alias checks: **7/7 passed** (`three-module-last-assertions-final.trx`). UI logic: **117/117 passed**. Application build: **0 errors**, 38 existing warnings. Read-only current HRMS schema preflight: **6/6 passed**.
- No push should occur until separately approved.
