# Three-branch integration — 15 October 2026

## Scope and recovery

Target: local `Main_New_UI` in `/Users/lameehao/HQHRMS`. Integration was performed in the separate `integration/hrms-three-branches-20261015` worktree. No force pushes, history rewrites, live schema changes, real emails, or live payroll/approval operations were performed.

Source commits:

| Branch | Integrated commit |
| --- | --- |
| Main_New_UI | `9ee921385951aa021f31b60dd073fa9339b3e661` |
| fukit | `4d62a44b5328ff364c62544519b2b53b31808865` |
| leave-payroll-new-UI | `5cb2259b196148095bda031995cd8d736afbc9ad` |

`backup/Main_New_UI-pushed-before-merge-20261015` retains the pushed pre-merge target. The earlier source backup refs and local-work stash were retained. Integration merge commits are `17baf7c`, `dbfa3f6`, and `88c160c`; the subsequent compatibility commit records the fixes below.

## Conflict decisions and compatibility fixes

- Preserved Main_New_UI's automatic HR review routing, combined requisition/vacancy draft, salary checkpoint restrictions, application privacy/validation, history cards, compact actions, list/form separation, bottom return navigation, archive tools, and scroll-to-top idle fade.
- Integrated fukit's job-offer approval workflow and onboarding/pre-hire stages. Recruitment form footers keep the filter-preserving return link alongside offer-specific draft/submission actions. Interview screens retain history disclosures plus scorecard navigation and reopening actions.
- Retained pre-hire repeating-section handling when merging the candidate page. Notification routing preserves HR-review revision recipients and personal interview access while adding the leave/payroll events.
- Fixed an accidentally attributed test helper that prevented the test project from compiling, and restored the proper candidate-page inputs in the diagnostic tool after an automatic merge had inserted vacancy fields there.
- Made the return-navigation source test tolerate additional footer classes and whitespace without weakening its link/URL checks.
- Restricted claims approval, personal claims, and payroll carry-over queries and forged-ID mutations to employees in the current company. Existing role checks remain in place. Added database-backed tests for permitted operations, blocked cross-company actions, and sequential approval retries.
- Fixed working-day counting to apply the requested branch schedule rather than silently ignoring `branchId`.
- Removed a duplicate calendar middleware registration, retaining the shift-saving capability check.
- Corrected payroll migration column-creation order. Removed broad unrelated unique-index deletion. Calendar migration now refuses duplicate schedules for explicit reconciliation instead of silently deleting potentially different working-day records. Existing compatible index names are accepted on replay.

## Database handling

The metadata-only audit against the configured HRMS database checked **105 mapped tables with zero missing table/column mappings**. This checks presence, not every constraint, index, data value, or access-policy configuration. It made no database changes.

Historical scripts have overlapping numeric prefixes from separate branches. Keep their full filenames; do not execute all scripts by numeric prefix or rerun the development seed to deploy this merge. The current setup runner does not automatically deploy all incoming branch scripts.

For a separately approved deployment to a database missing these features, review dependencies and rehearse the exact scripts on a restored copy first:

1. Leave/payroll: `091_PayrollDisputesClaimsShifts.sql`, then `092_BranchEpfShifts.sql`, then `092_CompanyCalendarShifts.sql`.
2. Offers: `099_JobOfferApprovalWorkflow.sql`, followed by `100_VerifyJobOfferApprovalWorkflow.sql`.
3. Onboarding: `101_OnboardingStagesAndTemplates.sql`, followed by `102_VerifyOnboardingStagesAndTemplates.sql`.

These are distinct from the existing requisition HR-review `099`/`100` scripts. Some incoming model changes (including bonus setup and company-owned leave types) do not have complete fresh-install upgrade coverage in those scripts. Do not infer company ownership or fabricate backfills. A fresh/older database needs its own reviewed deployment plan; no such backfill was necessary or performed against the audited HRMS database.

## Verification

- UI behavior/source checks: **55 passed**, zero failed.
- Targeted leave/payroll and migration tests: **10 passed**, zero failed. Tests include first-upgrade column creation, script replay, preservation of duplicate calendars on refusal, branch working days, read-only calendar views, company boundaries, and protected payroll deletion.
- Full automated suite: **226 passed**, zero failed/skipped; successful final run completed in 5.18 minutes, including the real Razor HTTP integration test.
- Application, test project, recruitment diagnostics, lifecycle diagnostics, and asset diagnostics compile. Final full-suite result also confirms the application/test build.
- Interview and scroll-to-top JavaScript syntax checks pass. `git diff --check` passes; no unresolved merge markers remain.

State-changing tests use disposable `HRMS_Tests_*` databases and recording email senders, not real recruitment or payroll records. Earlier runs were interrupted while diagnosing slow progress/network permissions; the successful final run used detailed logging and a hang timeout. Interrupted test fixtures may remain on the test SQL server; they were not broadly deleted because unrelated test databases may coexist.

## Limits

- The combined branch is local only; it has not been pushed.
- No full manual browser acceptance pass or real email/external integration test was performed during this merge. Automated HTTP tests are included in the suite.
- Existing nullable/compiler warnings remain. NuGet reported a vulnerability-cache permission warning; dependency vulnerability retrieval was not independently verified.
- Legacy PayrollRun/PayrollSetup global aggregation was not redesigned. The new claims/carry-over isolation tests do not certify every legacy payroll data boundary; the previously documented payroll tenancy review remains necessary.
- No live migrations were applied. Schema presence and passing tests are not a guarantee that every production scenario is error-free.
