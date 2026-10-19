# Follow-up fukit merge — 19 October 2026

## Source and destination

- Destination: local `Main_New_UI` at `baf1679`, including the previous recruitment compatibility fixes and local UI work.
- New source: `origin/fukit` at `01338f9` — one new commit after `74bc6b4`.
- Incoming files: `Database/115_CleanRecruitmentTestData.sql`, `Tools/RecruitmentCheck/CleanRecruitmentPagesChecks.cs`, and the corresponding command-line entry in `Tools/RecruitmentCheck/Program.cs`.
- The merge has no conflicts and does not change application pages, services, models, permissions, or the previous integration fixes.
- Recovery refs: `backup/Main_New_UI-before-fukit-01338f9` and `backup/fukit-source-01338f9`.

`Main_New_UI` remains the GitHub default branch. This integration is local; no push is requested or performed.

## Important database safety boundary

The newly imported SQL file is a **destructive, all-record reset**, despite its “test data” name. It has no test-record or company selection filter. It deletes requisitions, vacancies, candidates, interviews, offers, onboarding records, recruitment documents/file metadata, email/outbox records, recruitment notifications, and all rows from the approval task/request tables. It also clears recruitment source pointers on employee education/employment history.

**This script is not executed during this merge or testing.** It is not added to the default database setup sequence. There is no authorization here to clear live HRMS data. Any future use requires a separate explicit decision, a reviewed backup/recovery plan, and an appropriate isolated test environment. Merging a SQL file is not approval to run it.

The incoming `--clean-pages-only` command signs a cookie for an existing HR account using configured protection keys and contacts an existing loopback application. It is compiled, but deliberately not executed against live HRMS. Its HTTP checks are not evidence that a database is empty; it follows redirects and does not assert empty-record counts. Account selection, page permissions, authentication redirects and execution safety need review before relying on it for a deployment acceptance check.

No live schema change, data cleanup, account/permission edit, real email, server restart or application deployment is performed. Previous pending recruitment schema/permission migrations remain a separate approved deployment step.

## Verification

The application and updated `Hrms.RecruitmentCheck` tool both build with **0 errors**. All **57 UI logic tests pass**, and `git diff --check` passes. Application runtime sources and existing tests are identical to the previously integrated `baf1679`; the incoming tool remains excluded from the web application's compilation.

Existing nullable/unread-parameter and NuGet cache-access warnings remain (41 warnings in the combined tool/application build). Vulnerability-feed verification is not claimed. The destructive SQL reset and the account-based live page checker are intentionally not executed.

The final full .NET regression run passed **334/334 tests**, including the real Razor HTTP test of recruitment forms and stage pages, requisition/HR salary approval checks, interviews, offers, onboarding, company isolation, document access and notifications. The application's own test harness uses fictional identities and disposable `HRMS_Tests_*` databases; real delivery workers are not started.
