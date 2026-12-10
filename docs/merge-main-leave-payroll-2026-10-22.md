# Main_New_UI integration — 22 October 2026

## Scope and recovery

- Repository: `/Users/lameehao/HQHRMS`, local `Main_New_UI`.
- Saved the pending local UI/access fixes in `4dff098` before merging.
- Recovery branch: `backup/main-new-ui-local-before-merge-20261022`.
- Verified Git bundle: `/private/tmp/hqhrms-before-merge-20261022.bundle` (temporary storage; copy elsewhere for durable retention).
- Merged GitHub `Main_New_UI` at `26eb07b` (recruitment updates) in local merge commit `0452cb4`.
- Integrated `origin/leave-payroll-new-UI` at `5019870` next, without rebasing, force-pushing, or replacing either branch wholesale.
- No GitHub push or HRMS database write is authorized/performed in this task.

## Conflict and regression decisions

Three textual conflicts were resolved:

1. `Pages/Shared/_DashboardLayout.cshtml`: retain the current profile, notification, help, theme, company-logo and company-chooser features; include the incoming EPF stylesheet. Keep the chooser available even when only one company is assigned.
2. `Services/AuditTrailCatalog.cs`: retain recruitment form-configuration events and include incoming shift event sources. Register the new employee EPF event source with Payroll Audit rather than creating a second audit page.
3. `Services/AuditTrailDisplay.cs`: retain the existing master-data, asset and display-name allowlists alongside incoming shift fields and recruitment form-configuration support. Add an explicit employee EPF field allowlist; private EPF remarks are not logged/rendered.

Integration corrections:

- Do not reinstate incoming payroll hard deletion. Both the old `DeleteTestRun` and incoming `DeletePayrollRun` handlers deny deletion, including in Development and for administrator roles. Payroll records/audit history remain intact.
- Retain payroll-history run selection/closing and its sensitive employee-breakdown permission check.
- Database-driven payroll module grants take precedence over named-role claims in the incoming shared action helper, carry-over and EPF authorization. Missing grants and View-only grants cannot become Edit/Approve merely because a role is named HR_MANAGER, SUPER_ADMIN or SYSTEM_DEVELOPER. Legacy non-database-driven role fallback remains supported.
- Remove the company-calendar null-navigation unconditional allow path; legacy fallback requires an authenticated authorized role.
- Update direct PageModel tests to execute the new permission filters with a valid Razor Page context instead of skipping them.

The incoming recruitment form versions, EPF editor, payroll report/correction/carry-over changes, payroll filters, calendar/shift improvements and related UI are retained. Earlier local asset styling, menu error handling, payroll icon and company-card action changes are also retained.

## Database and migration status

- HRMS was inspected only with a metadata SELECT: `dbo.job_applications.form_config_version` and `dbo.EmployeeEpfSettings` are already present.
- No migration, data update, role change, payroll calculation, or recruitment save was performed against HRMS.
- Recruitment commit `26eb07b` includes `133_RecruitmentFormVersioning.sql`, which adds a nullable form-version column and records a setup-version marker. Its companion `134_VerifyRecruitmentFormVersioning.sql` is a read-only verifier. The metadata probe did not validate the setup-version marker.
- New regression coverage removes the column only in a uniquely named disposable test database, runs migration 133 twice, runs verifier 134, and verifies that the old application and audit row survive and that a new form version can be saved.
- Existing leave/payroll migration replay tests remain part of the full suite. EF-generated test databases have foreign-key checks disabled by the existing fixture, so service tests are not proof that every production constraint/deployment path is valid.

## Verification

- Fresh compiler build: `dotnet build tests/HRMS.Tests/HRMS.Tests.csproj --no-restore -p:UseSharedCompilation=false` — succeeded, zero errors. Existing nullability and dependency vulnerability warnings remain.
- Targeted merge/permission/retention/EPF audit and recruitment migration checks: **19 passed, zero failed**.
- UI logic suite: `node --test tests/ui/*.logic.cjs` — **157 passed, zero failed**.
- Final complete .NET regression suite: **684 passed, zero failed, zero skipped** (6 minutes 7 seconds), including authentication, employee/account access, company boundaries, audit pages, recruitment, leave/payroll and migration regression tests.
- `git diff --check`: passed; no unresolved merge markers or unmerged index entries.
- Initial full run: 673 passed and two failures from direct PageModel tests skipping the new authorization filters; corrected and included in the rerun.
- One incremental shared-compiler rebuild emitted widespread Razor errors in unchanged files. A fresh compiler build succeeded without source changes to those files; subsequent verification uses shared compilation disabled.

Test commands use the existing fixture and uniquely named disposable `HRMS_Tests_*` databases. Test email is captured, not sent. No production HRMS data is used for mutation tests.

Local verification evidence (temporary files): `/private/tmp/hrms-merge-full-final-20261022.log`, `/private/tmp/hrms-merge-results-20261022/merge-tests.trx`, `/private/tmp/hrms-merge-focused-final-20261022.log`, `/private/tmp/hrms-merge-ui-final-20261022.log`, and `/private/tmp/hrms-merge-build-final-20261022.log`.

Local browser inspection confirmed the existing company UI and recruitment setup/form-field UI render, without submitting forms. The already-running `dotnet watch` instance still showed the previous Employee EPF placeholder, so this is not an end-to-end verification of the rebuilt EPF endpoint. Restart the local process to load the new handlers. No server process was restarted by this task.

## Remaining limitations and release steps

This is a verified branch integration, not a claim that every HRMS workflow is secure or production-ready.

- Legacy payroll runs have no company identifier. Existing payroll-run/history selection and some administrative handlers remain global or named-role based; full company isolation and granular payroll authorization were not redesigned in this merge. Review these before multi-company production rollout.
- The incoming page-level Approve/Edit semantics are retained; the merge does not replace the underlying approval policy or independently certify statutory payroll calculations.
- Build warnings include known `System.Security.Cryptography.Pkcs` 10.0.0 advisory warnings. Dependency remediation is separate work.
- Production database migration/verification and GitHub publication require separate user approval.

After approval: take a database backup, verify the target schema/version marker with script 134, apply script 133 only if needed and explicitly approved, rebuild, restart the development application, and smoke-test the new EPF page, recruitment forms, payroll report/correction/carry-over and calendar/shift flows with intended role grants. Use non-production records for any mutating manual tests. Recheck remote branch tips before publishing; merge intervening commits normally rather than force-pushing.
