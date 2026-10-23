# Asset Management registers — 23 October 2026

Implemented locally on Main_New_UI (baseline b0c8b2d). Existing pending Access Right Setup changes are preserved. No GitHub push, schema migration, permission changes, or manual HRMS record updates were performed.

## Page responsibilities

- **Assets:** existing company inventory, master-data editors and details, with serial number and warranty information added to the register.
- **Assignments & Returns:** one row per issue/return, including historical custodians, issue/due/return dates, active/overdue/returned filters, current-custody summaries and permission-gated Return links.
- **Maintenance:** one row per service job, including asset identity, issue/type, provider, dates, cost, service status and existing Start/Complete/Cancel editors. Search, category, provider and job-status filters operate on the job query.
- **Selection:** Assign an asset / Schedule maintenance open an explicit asset picker. Its actions continue into the existing assignment/service forms; they do not create duplicate assets.
- **Shared details:** existing assignment/return history, maintenance history and audit activity remain available from Asset Details. Company, SELF/TEAM scope and server-side write authorization are reused. Scoped maintenance users do not receive the company-wide job register.

All registers use existing asset tables. The overdue date uses the company's existing time service. Workflow statuses are separate from inventory condition/status. Pagination retains the workflow filters. The old repeated inventory/history panels are not rendered beneath each workflow register.

## Files

- Pages/Dashboard/Assets.cshtml and Assets.cshtml.cs
- Pages/Dashboard/_AssetWorkflowRegister.cshtml (new)
- wwwroot/css/asset-registers.css (new)
- tests/HRMS.Tests/AssetExitClearanceHttpTests.cs
- tests/ui/asset-registers.logic.cjs (new)

## Verification

- Application/Razor and test project compile; existing nullability/dependency advisory warnings remain.
- **16 .NET asset/clearance tests passed** against disposable HRMS_Tests databases. Extended real Razor HTTP coverage verifies distinct registers, company isolation, overdue/returned/job/provider/search filters, picker routing and denied page access. Existing custody/clearance mutation tests remain passing.
- **11 focused asset UI logic tests passed.**
- Wider UI suite: **163 passed, 3 failed**. Failures concern exact whitespace-sensitive header markup assertions in company-browse.logic.cjs, dashboard-back-to-top.logic.cjs and header-panels.logic.cjs. Pages/Shared/_DashboardLayout.cshtml is unchanged from the baseline; those failures were not introduced by the asset redesign. No unrelated production header edits were made to silence them.
- Local browser: after the user restarted dotnet watch, the new assignment and maintenance registers rendered using existing HRMS records. No assignment, return, maintenance, clearance or payroll POST was submitted to HRMS during browser inspection.
- Full system regression suite was not rerun for this UI/query redesign.

Local logs: /private/tmp/hrms-asset-redesign-tests.log, /private/tmp/hrms-assets-ui-20261023.log, /private/tmp/hrms-asset-final-build-20261023.log.

## Test manually

Open the three menu entries and compare their distinct columns. Filter assignments by Overdue and Returned; filter maintenance by Scheduled/In progress/Completed/Cancelled and provider. Check picker Back to register navigation. Use test-only records for any real assign/return/service submissions. Verify a View-only user has no write-action buttons and cannot submit the corresponding existing handlers. No new module grant or database migration is required.

## Follow-up: page-specific detail actions

Assets → View details now contains only Edit asset (when permitted) and Back to list. The existing condition/retirement action is reached from the authorized Assets edit flow, retaining its status restrictions, reason requirement, concurrency validation and audit handling. Removing an unused asset is also moved into that edit flow and still requires Delete permission and unused-history eligibility. No action is executed automatically when editing.

Assignment details expose only assignment/return operations; Maintenance details expose only service operations. Master-data editing is confined to Assets. Read-only asset, assignment, service and audit information remains visible under the existing scope rules. Existing server-side handlers and permissions are unchanged, including rejection of assignment/service operations posted to the Assets section.

Added HTTP regression assertions for available, assigned and under-maintenance inventory details (exactly two action links), edit lifecycle links, page-specific operational controls and forbidden cross-section action URLs. Focused UI checks now total **12 passing**. The running local process may need restarting after a build if dotnet watch reports a loaded-assembly error; restarting is not a database migration.

Follow-up build and **all 16 .NET asset/clearance regression tests passed**, with zero skipped tests. Evidence: `/private/tmp/hrms-asset-detail-actions-tests-20261023.log` and `/private/tmp/hrms-asset-details-ui-20261023.log`.
