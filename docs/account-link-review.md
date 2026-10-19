# Account-link review and removal of Emergency Access

## Scope and current status — 19 October 2026

Emergency Access has been removed from the local application source: pages, sidebar
entry, middleware, services, models/mapping, options, authenticator dependency,
special login claims/revocation integration, local launcher, provisioning SQL and
feature-specific tests/documentation/styles. No replacement recovery system is added.
Normal cookie authentication, password/session-stamp validation, account-state checks,
company access, role permissions, payroll and shared audit writers remain in place.
Generic append-only audit guards and the prohibition on payroll audit deletion remain.

The production database has only been queried read-only for this request. No account
ID, email, password, employee link, membership, salary, payroll or audit row was changed.
Existing Emergency Access tables are left intact but no longer mapped or used by this
application. The inspection found zero eligibility grants, zero live sessions, zero
login revocations and five existing audit records. Audit history and the SQL append-only
triggers are preserved. Schema cleanup would require separate approval; no cleanup or
other migration is provided or executed. No app restart is included.
An already-running old binary will still need a deliberate restart on the rebuilt app.

## Unlinked-account findings and proposed mapping decisions

All five accounts below are active, not deleted, not locked, status ACTIVE and do not
currently require a password change. There are no additional unlinked deleted/inactive
accounts or broken employee references in the inspected result. The legacy demo seeder
lists these emails; that is evidence of their origin, not evidence of a real owner.

| User | Login email | Assigned roles | Explicit companies | Likely purpose / mapping proposal |
| --- | --- | --- | --- | --- |
| 3 | system.developer@hrms.local | SYSTEM_DEVELOPER | 1, 2, 3 | Seeded technical/platform login; real operator unverified. HOLD—no proposed employee ID. |
| 4 | super.admin@hrms.local | SUPER_ADMIN | 1, 2 | Seeded administration login; real operator unverified. HOLD—no proposed employee ID. |
| 5 | hr.manager@hrms.local | HR_MANAGER | 1 | Seeded HR login; real owner unverified. HOLD. |
| 6 | manager.supervisor@hrms.local | MANAGER_SUPERVISOR | 1 | Seeded manager login. An employee's matching generic label is not identity proof. HOLD. |
| 7 | employee@hrms.local | IRUMA_1; OI_1 (inactive membership) | 1, 2 | Seeded employee login with subsequently customized groups. Preserve both memberships. HOLD. |

None can be safely declared an actual staff member, service or recovery identity from
these records alone. Do not fabricate employees or link based on role, name, company
access, row ID or email similarity. There are zero verified account-to-employee mappings
to apply at this stage. The owner must provide a verified employee number/name and home
company for each real human account; service/demo/uncertain accounts remain unlinked.
Reuse existing employees only after checking for other linked logins and company scope.

Available unassigned employees at inspection (not account-to-person assignments):

| Employee | Name | Company | Active | Current-month payroll salary matches |
| --- | --- | --- | --- | --- |
| HQ2 / ID 2 | Benjamin Lim | 1 | No | 1 |
| HQ3 / ID 3 | Daniel Wong | 1 | Yes | 1 |
| HQ4 / ID 4 | Ethan Lee | 1 | Yes | 1 |
| HQ5 / ID 5 | Grace Chong | 1 | Yes | 1 |
| HQ6 / ID 9 | Jason Yap | 1 | No | 1 |
| HQ10 / ID 13 | Manager / Supervisor | 1 | Yes | 0 |
| HQ16 / ID 515 | Fu Kit | 1 | Yes | 0 |
| HQ17 / ID 516 | Test | 1 | Yes | 0 |
| OI2 / ID 7 | Michael Koh | 2 | Yes | 1 |
| OI3 / ID 8 | Kevin Tan | 2 | Yes | 1 |

The label on Employee 13 makes it a review candidate for User 6, not a confirmed
mapping. Several technical positions could superficially fit User 3, but no recorded
owner establishes any of those identities. Zero duplicate active employee-login
links were returned by the read-only review query.

Existing User ID 1 links to Employee ID 1 / HQ1 (Alice Tan); the login email alone does
not prove or disprove that identity. Preserve the link pending owner confirmation.

## Payroll prerequisites and observations

The SYSTEM_DEVELOPER and SUPER_ADMIN logins are both unlinked, so their actual owners'
employee/salary prerequisites cannot be verified. No salary record is created or inferred.
Existing employees can already appear in payroll without any login account: the current
PayrollRun selection is based on an active positive salary with dates overlapping the
pay period, not on administrative permissions or login linkage. Linking a login does
not automatically create or grant payroll eligibility.

Candidate records include active staff with and without salary records and inactive
staff who still have salaries. They are candidates for human identity review only.
The payroll query currently does not itself filter Employee.IsActive/DeletedAt; this
existing behavior is flagged for separate review and is not silently changed here.
Do not re-enable inactive employees or create salaries to make an account selectable.

`Database/118_ReviewUserEmployeeLinks.sql` is a reusable READ-ONLY inventory of unlinked
users, unassigned employees, administrator payroll prerequisites and duplicate active
employee links. It returns no password hashes, private identifiers or salary amounts.
It is not added to the database setup/migration runner. The payroll report mirrors the
existing positive-salary/pay-period filter and is not a payroll approval or guarantee
that statutory/bank/setup prerequisites are complete.

## Next database action — requires reviewed mappings and separate approval

1. Confirm which generic accounts are real humans, and supply the exact employee ID/no.
2. Review the account/employee/company pair, other logins, current permissions and payroll
   prerequisites. Do not silently move the account's default company or alter role grants.
3. Present the explicit mapping list for approval before any production write.
4. After approval, use a transaction, recheck unchanged account/employee state, update only
   EmployeeId plus normal metadata, and append an attributable before/after audit entry.
5. Verify the existing password still authenticates, role grants are unchanged and salary
   rows remain identical. Do not create duplicate logins, employees or payroll records.

## Verification

Tests use disposable databases with fictional records and no real email delivery.
The new account-link compatibility cases check unlinked and linked administrator login,
existing group-based permissions, company scope, approved test-only linking without
password/membership/salary changes, salary-based payroll selection, audit retention and
absence of Emergency Access model/pages. Full results are recorded after execution.
Known existing cryptography-package advisories remain; removal of the TOTP package does
not fix the pre-existing mail/security dependency or upgrade the installed runtime.

Final verification on 19 October 2026:

- Application/Razor build: passed, zero errors (37 existing nullable/unread-parameter warnings).
- Full .NET suite: **341 passed, 0 failed, 0 skipped**, 5 minutes 12 seconds.
- Focused account/link compatibility suite: **7 passed**.
- Existing UI logic suite: **57 passed**.
- `git diff --check`: passed. Runtime source contains no Emergency Access types,
  middleware, pages, options, special login claims or TOTP dependency. Restored package
  assets confirm Otp.NET is no longer a dependency.
- The first test pass exposed duplicate role insertion in a new test fixture; the
  fixture was corrected to reuse existing roles. Both focused and full suites were
  rerun successfully; no application or production data change was needed for that fix.
- Local test evidence: `/private/tmp/hrms-emergency-deploy/results/removal-final-full.trx`.
- Production operations for this request were SELECT/read-only only. Five unlinked
  accounts and all five historical feature audit entries are still present. No real
  email was sent and the running production application was not restarted by this work.

Removal was implemented in `/Users/lameehao/HQHRMS` on Main_New_UI. The owner subsequently
authorized committing and pushing this removal and review; that does not authorize any
database changes. Deleted source is recoverable from Git commit `3b61057`. Restart/rebuild the local
application normally to load the removal; an old running binary is not retroactively
changed by deleting its source. Do not run the removed special test launcher.
