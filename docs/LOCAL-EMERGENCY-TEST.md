# Test from HQHRMS using the current HRMS database

This profile uses your existing configured **HRMS** database and existing accounts,
not a separate database or fabricated employees. Your actions and audit entries persist.
No migration, account linking or eligibility grant is performed by the launcher.

## Database ready; individual eligibility still required

On 19 October 2026, following explicit user approval, migration
`116_IndividualEmergencyAccess.sql` was applied to the existing HRMS database after a
verified COPY_ONLY backup. All 137 existing tables retained matching row counts and
checksums. Four feature tables and two enabled append-only audit triggers were verified.
No emergency eligibility grants, employee mappings or production enablement were applied.

Before testing, choose two real, distinct staff-linked individuals in the intended company and
independently authorize their time-limited emergency eligibility. Existing SYSTEM_DEVELOPER
and SUPER_ADMIN accounts currently have no staff link and cannot activate emergency
access until their correct existing employee mappings are verified. Do not invent links,
create duplicate employees or change salary records just to pass the eligibility check.

## Run after individual eligibility is independently authorized

```sh
cd /Users/lameehao/HQHRMS
dotnet run --project Tools/LocalEmergencyTest/LocalEmergencyTest.csproj
```

Open **http://127.0.0.1:7258/Dashboard/EmergencyAccess** and use your existing login.
Use another browser/private window for the independently approved reviewer. Each user
enrolls their own authenticator, then follows request → independent approval → activation.
Never share passwords or TOTP secrets. Choose only approved targets and recovery actions;
unlocking a real account or revoking its sessions changes its real authentication state.

The launcher first checks schema read-only and stops if migration is missing. It never
creates a database, applies schema changes, seeds test accounts, links employees or grants
privileges. It uses Development on loopback port 7258, a separate local authentication
cookie, the existing data-protection application/keys (to preserve encrypted records),
and disables outgoing emails and background message delivery in this local process.
Normal launch settings and production activation flags are unchanged. Emergency access
remains disabled on normal launches. Other already-running app instances are not muted.

For a read-only readiness check, append `-- --inspect`. Stop the local server with Ctrl+C.
Do not test payroll/leave/salary approvals or mass account recovery on real records.
Known production blockers remain documented in `individual-emergency-access.md`.
