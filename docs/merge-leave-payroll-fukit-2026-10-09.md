# Main_New_UI merge report

## Branches and recovery points

Target: `Main_New_UI`.

Fetched source commits:

| Branch | Commit |
| --- | --- |
| origin/Main_New_UI | `9227f34d4a3df97d236909303f6673eeb103b11a` |
| origin/leave-payroll-new-UI | `a3452445ef67ce3ce9040421685280f571711322` |
| origin/fukit | `4452bbd75eeae465c94ad5016f370c4005529267` |

Backups created before merging:

- `backup/Main_New_UI-before-leave-payroll-fukit-20261009`: original target HEAD `09fca1bd4fc4c84d285a8dffecf44a08298cec4b`.
- `backup/Main_New_UI-local-updates-20261009`: recoverable stash snapshot `414a86edc399e1c04e950f8a75f2503245b26a20`, including all 29 modified tracked files and 19 previously untracked files. The stash entry is retained rather than popped/dropped. Its third parent retains the untracked files.
- `backup/leave-payroll-source-20261009` and `backup/fukit-source-20261009`: pinned fetched source histories.

The target was fast-forwarded to its current remote commit, then merged with Leave/Payroll, then with fukit. Both source commits are ancestors of the result. Merge commits are `2cf0840` (Leave/Payroll) and `75d78e2` (fukit). The newer shared session-expiration fixes were retained; previously integrated fukit history was not duplicated.

## Conflicts and preserved work

1. `wwwroot/css/recruitment-workflow.css`: the Leave/Payroll branch had reformatted and extended the shared recruitment stylesheet, while fukit added candidate cards and status/history tabs. Resolution retained the full existing stylesheet and layered only the new fukit selectors/changes over it, rather than choosing one entire file.
2. Reapplying local edits conflicted at the end of `wwwroot/css/dashboard.css`. Both company working-day styling and the sensitive-field hide/mask rules were retained, with correct block boundaries.

The prior sidebar/profile/My Profile shortcut, System Name retirement, distinct asset icon, module archive/restore and Sensitive-access work was reapplied and remains uncommitted. All 19 original untracked files were verified byte-for-byte against the backup. No unrelated local updates were committed or discarded.

The incoming rename of Payroll `Status.cs` was preserved. Its removed `HQHRMS.Models.PayrollSetup` duplicate was checked for references: the application uses the surviving `HrmsLogin.Models.PayrollSetup`, so no working model mapping was replaced.

## Integration fixes

- Calendar GET requests now show unsaved default working days without inserting rows. Defaults have stable temporary form IDs. The first explicit save correctly maps those IDs to persisted records, and subsequent saves update rather than duplicate them.
- Working-day saving uses a retry-compatible transaction, preventing partially persisted defaults/settings.
- Calendar defaults to the active company, only lists that company, and rejects other-company IDs on every write. Users switch workspaces through the existing company switcher. Direct calendar access requires authentication/module visibility; Add/Edit/Delete/working-day writes require the appropriate capability.
- Payroll Audit now combines the new Payroll Setup audit records with existing calculation audit history, rather than hiding the older implementation. Calculation history is scoped through its employee's company; malformed setup metadata is safely skipped without deleting records.
- Payroll Records keeps the prior HR/Super Admin role restriction plus direct module-visibility checks. The newly added hard-delete convenience action is disabled for the normal HRMS database and Production; it is available only to authorized HR/admin users in Development against explicitly named disposable `HRMS_Tests_*` databases. Both UI and backend enforce this. Test-only deletion also uses the configured SQL retry strategy.
- The history page's bank-file link now targets the existing Payroll Run download handler instead of a nonexistent handler on the history page. No bank file was sent, and no run was finalized.
- Added read-only schema and HR-page diagnostic modes and SQL-backed integration regression tests.

## Verification

- Dependency restore completed; application and diagnostic tool builds succeeded with zero compilation errors.
- Automated suite: **54 passed**, zero failed/skipped. State-changing integration tests ran only against disposable SQL Server test databases. These cover calendar read-only behavior, first/save-again behavior, company boundaries, combined payroll audit, blocked live/Production-style deletion and valid disposable-test deletion, in addition to the existing recruitment, session, module lifecycle, Sensitive and account tests.
- Metadata-only SQL audit: **78 mapped tables, zero missing tables/columns** against the configured HRMS database. No schema migration was run.
- The merged application started successfully against HRMS on an isolated QA port, with SMTP disabled for that process only.
- System-developer route smoke checks in HQ/OI/TS: **43 pages rendered per company**; **39 per company remained permission/employee-scoped** (403/404). Those scoped pages were not reported as verified workflows.
- HR-specific checks in HQ/OI: **27 affected pages rendered**, **one OI calendar permission denial**. Existing access rights were preserved rather than granting access to make a test pass. Views included leave setup/approval/records, calendar settings, payroll records/audit/setup/overtime approval, requisition active/fulfilled/all/create views, candidate cards and vacancies. Calendar GET checks confirmed no working-day rows were inserted.
- Browser: fulfilled requisition tab displayed seven records with seven linked vacancies; candidate workspace displayed 12 new status cards; company calendar displayed seven working-day controls. Recruitment layout at 390px had document width 390px, no horizontal page overflow. Browser error log was empty for the inspected pages.
- Shared CSS block-balance checks, JavaScript syntax checks and current-diff whitespace checks passed. No unresolved merge markers/index conflicts remain.

## Limitations / remaining issues

- This is **not** an assertion that the whole HRMS is error-free. Real recruitment submissions, live approval actions, leave-balance mutations, payroll calculation/finalization, real email delivery and external integrations were not exercised against live business data.
- Inherited nullable/unused-parameter compiler warnings and EF decimal precision warnings remain. The local NuGet vulnerability-cache permission warning does not prevent building, but vulnerability retrieval was not independently verified.
- The legacy PayrollRun/PayrollSetup structures remain as originally designed, without new tenant columns; global payroll aggregation/setup was not redesigned during this merge. Company-sensitive payroll deployment should undergo a dedicated tenant-isolation review rather than interpreting page-render tests as proof of every financial data boundary.
- Existing scoped access (including employee-less developer accounts and OI calendar access for the tested HR membership) is retained. A 403 is not treated as a successful functional test.
- Current HRMS schema is compatible; fresh database provisioning from every historical SQL script was not tested.
- Merge/integration commits are local. Pre-existing local updates remain uncommitted and recoverably backed up. Nothing was pushed.

## Re-running checks

Restart the normal application with `dotnet watch run` after stopping its previous process. Use a separate QA server with SMTP disabled when testing without sending real messages.

Read-only checks:

```sh
dotnet run --project Tools/RecruitmentCheck -- /Users/lameehao/HQHRMS --merge-schema-only
dotnet run --project Tools/RecruitmentCheck -- /Users/lameehao/HQHRMS http://127.0.0.1:7258 --merge-pages-only
dotnet run --project Tools/RecruitmentCheck -- /Users/lameehao/HQHRMS http://127.0.0.1:7258 --http-only --all-modules
```

For automated SQL tests, use the existing `HRMS_TEST_SQL_SERVER` configuration pointing to a development server that permits creation/removal of disposable `HRMS_Tests_*` databases. Do not reset or drop the live HRMS database.
