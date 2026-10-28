# HRMS branch integration — 28 October 2026

Target: `Main_New_UI`, starting at `a5f4ca7`. GitHub's default branch was confirmed as `Main_New_UI`. The user approved GitHub publication after the merge and verification completed.

## Imported work

- `origin/leave-payroll-new-UI` at `91d63d5`: leave, calendar, claims, approvals and payroll screen redesign; overtime time-range/day-type handling; configurable EPF rates for age 60+; payroll bank PDF; consolidated validation/approval workflow; shared module panels and breadcrumbs.
- `origin/fukit` at `da7d903`: suppress the interview-panel shortcut for unassigned/non-current-company employee accounts; enable company authorization in Development.
- Merge commits: `4054fd4` for leave/payroll and `04f5ac3` for fukit. Both source histories are ancestors of the merged target. A recovery branch, `backup/main-new-ui-before-merge-20261028`, preserves the starting point.

The existing company email templates, platform/company authorization, setup guidance controls and prior Main_New_UI work were retained. The merges had no textual conflicts; functional integration fixes were still necessary.

## Integration fixes

1. Removed an imported duplicate `OvertimeApprovalOutcomeHandler` registration.
2. Removed automatic payroll recalculation from GET/page opening. Recalculation remains an explicit POST through the existing refresh handler.
3. Replaced the stale `ValidateBatch` form target with working Refresh and Validate & Approve actions. Approval still runs validation and unresolved-report checks. Existing `Validated` runs can proceed, preserving compatibility with the old workflow; the stage indicator handles them too.
4. Added the new bank PDF link and enforced saved Export permission for both bank text/PDF endpoints. Existing company filtering and masked bank-account display remain in use; no payment or external bank submission is performed by these downloads.
5. Restored the old payroll-deletion endpoints as unconditional Forbid results. Payroll/history deletion remains unavailable, including replayed legacy form URLs.
6. Replaced imported GET-time overtime approval-chain backfilling with an explicit, authorized, transactional POST. Existing chains are skipped. Claim listing and approval/cancellation queries are constrained to the active company. Staff identity is resolved from the authenticated account/employee link rather than trusting only the employee cookie claim.
7. Updated three UI assertions to tolerate formatting whitespace while retaining their navigation, accessibility and audit-module checks.

## Database compatibility

The shared `HRMS` database already has `PayrollSetup.EpfEmployeeRateAge60Plus` and `EpfEmployerRateAge60Plus`, both non-null `decimal(18,6)`. Read-only verification against the merged model passed. **No HRMS migration or rate update was applied during this merge.**

Added separately gated, idempotent `Database/139_PayrollAge60EpfSettings.sql` and read-only `140_VerifyPayrollAge60EpfSettings.sql` for installations missing these fields. 139 adds the incoming branch's defaults only when columns are absent; it preserves existing configured rates and does not recalculate payroll. Running it on another shared/live database requires separate approval.

Development now explicitly enables company authorization, as requested by the fukit change. A database lacking previously required authorization/email migrations will correctly fail startup readiness; do not bypass the guard. Other machines must use the compatible code/schema combination.

## Verification

- Clean merged build: passed with zero errors. Existing compiler/package warnings remain.
- Full SQL-backed .NET suite: **727 passed, zero failed/skipped**.
- Final focused payroll/overtime suite after the last fixes: **26 passed**, including no-write payroll GET, calculated/legacy-validated approval with validation enforcement, Export permission denial, synthetic bank PDF generation, configured EPF rates/overrides/exemption, gated/idempotent schema upgrade and overtime explicit routing/company isolation.
- UI logic suite: **175 passed, zero failed**. JavaScript syntax/diff checks were also performed.
- Two separate browser-dependent Node spec files could not launch their bundled Chromium in the local sandbox; those results are not counted as passing. Browser checks were instead carried out through the connected browser.
- Restarted local HRMS: **30 selected menu destinations opened**, each with the expected page heading, no displayed server exception and no document-level horizontal overflow. Coverage includes changed leave/payroll/claims/approval pages and retained global/company templates, employee directory and asset dashboard.
- Opened/closed the new overtime side panel without submitting a claim; it stayed within the viewport. No live approval, calculation, payment or bank-submission action was performed during browser verification.

Evidence: workspace `artifacts/branch-merge-2026-10-28/`, including TRX files, test logs, read-only schema verification, browser smoke JSON and the calendar screenshot.

## Practical limits

These checks establish the covered behaviours, not that every possible business scenario is flawless. The EPF tests verify configured-rate selection and overrides; they do not certify statutory rate correctness for every employee category. External email receipt, bank acceptance/payment and a real payroll cycle were not executed. Team acceptance testing remains appropriate before a production rollout.

The local app was paused to avoid watch/build races and restarted from the user's VS Code terminal for final checks. GitHub publication to `Main_New_UI` was subsequently approved by the user. Do not force-push over teammates' newer work.
