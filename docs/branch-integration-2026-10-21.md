# Leave/payroll and recruitment branch integration

Local integration into `Main_New_UI`, 21 October 2026. No GitHub push, normal application startup, HRMS data updates or migrations were performed.

## Sources and recovery

- Starting Main: `c5a5afc` (also the unchanged GitHub branch at integration time).
- Leave/payroll source: `origin/leave-payroll-new-UI`, `5da4f50`.
- Recruitment source: `origin/fukit`, `c3f0554`.
- Backup: `backup/Main_New_UI-before-integration-20261021-c5a5afc`.
- `8e7c844` reapplies the Main features removed by leave/payroll's `200a07e` revert, without removing its independent work. `09db6ad` merges that corrected history. `0641d7e` fixes the leave/payroll integration. `66e17a9` merges and reconciles fukit.

No force push, branch reset or deletion of existing business records was used. The backup still references the original Main commit; source branches were not changed remotely.

## Features integrated

- Leave/payroll: department/employee shifts, branch-based holidays, leave proration/company scope, multi-level approval setup/inbox for leave, claims, overtime and bonus, and salary-history-based payroll lookup.
- Recruitment: public career portal/settings, two-step requisition user-group approvals, one-step interview user-group approval, department-routed offer approvals, vacancy/candidate/offer UI updates and conversion to employee without the Onboarding stage.
- Existing Main profile pictures/cropping/viewer/settings, display names, company logos, email templates, notification/help panels, Exit Clearance, scoped audit viewers and master-data fixes are retained.
- **Onboarding removal was explicitly approved.** Its pages/models/workflow/notifications and obsolete tests are removed, with old navigation aliases pointing to Offers/setup. Historical database tables, audit events and stored template revisions are not deleted by this integration. The retirement SQL preserves Onboarding business history but revokes its module/action grants when separately approved and applied.

## Conflict and regression decisions

- Combined the shared EF model changes, host registrations/rate limits, recruitment routing and shared layout instead of choosing a whole branch's version. One duplicated layout block was removed; only one body, content renderer and header inbox remains.
- Retained the existing user-group grant restrictions. The incoming broadening that would allow granting arbitrary privileged/inactive groups was not accepted. This avoids turning employee creation/conversion into privilege escalation.
- Retained editable email rendering in active recruitment messages and tests. Removed obsolete Onboarding help references. Legacy Onboarding email definitions remain for saved-history/queued-message compatibility; they do not reinstate an Onboarding workflow.
- Restored company-scoped My Claims listing/submission/cancellation while retaining the new approval engine. Existing forged-company/record regression tests pass.
- Preserved strict master rowversions and shared integrity/audit writer. Removed an unused manual Branch sequence allocation that the merge would otherwise run in addition to the existing store-generated default.
- Updated old salary/account tests to exercise `employee_salary_history` instead of the retired `EmployeeSalary` mapping. Login/account tests still verify unchanged employee, salary and role data.
- Adjusted test-host dependency registration for shift assignment, retained optional existing-login integration and corrected whitespace-sensitive UI assertions without weakening the underlying authorization checks.

## Database deployment — separate approval required

Migration numbers overlap across feature streams. **Do not execute all SQL files by numeric glob or assume one migration per number.** Use exact filenames and verify the target first. The generic recruitment setup tools do not substitute for a reviewed combined deployment plan.

New leave/payroll sequence (after its existing base schema):

1. `103_DepartmentShiftsAndLeaveProration.sql` and `104_VerifyDepartmentShiftsAndLeaveProration.sql`.
2. `105_LeaveTypeUniquePerCompany .sql` and `106_VerifyLeavetypeUniquePerCompany .sql` (the existing filenames contain a space).
3. `109_MultilevalApproval.sql`, `119_ApprovalFlowLeaveOvertimeBonus.sql`, `120_SplitApprovalSetuppages.sql`, then `VerifyMultilevalApproval.sql`.
4. `121_RetireEmployeeSalaryTable.sql`: review existing salary data first. It copies legacy-only salaries into history when a valid MONTHLY type exists and renames the old table, without dropping it. Review missing/overlapping history and currency assumptions before approval; payroll now reads the salary-history source regardless of whether this optional legacy-table migration is run.

New recruitment sequence (after existing recruitment prerequisites):

1. `116_CompanyCareerSettingsAndVacancyPublicFields.sql`, `117_CareerPageSetupModule.sql`, `118_SplitMyInterviewsAndInterviewsModules.sql`.
2. `119_RequisitionTwoStepUserGroupApproval.sql`, `120_InterviewOneStepUserGroupApproval.sql`, `121_OfferApprovalDepartmentRouting.sql`.
3. `122_RetireOnboarding.sql`.
4. Corresponding named verification scripts. Review menu/action grants: several incoming scripts seed default permissions or retire existing grants, and the career migration enables seeded company career settings. Public recruitment publication must be reviewed before deployment.

The existing Main migrations for audit navigation, Exit Clearance, templates and profiles remain separate and retain their approval requirements. Do not rerun them just because of this merge.

Migration compatibility fixes made during integration:

- A legacy `nvarchar(max)` Leave UserId cannot be an index key; the new company index includes it instead of changing/truncating identities.
- Legacy salary retirement now dynamically compiles only while its source table exists and runs transactionally, so a repeat run after rename does not fail on an absent table.
- Offer department-index creation uses deferred compilation after adding the department column. EF's process-code length matches the existing SQL definition (`nvarchar(60)`).
- Three career migration guards now also accept `HRMS_Tests_*`, enabling real isolated migration tests while still rejecting unrelated database names.

All merged-model mapped tables/columns were present in a SELECT-only inspection of the configured HRMS database. This is **not** verification of index/constraint/type parity, salary data quality, menu/action registration, publication state or deployment approval. No migrations were applied there.

## Verification and remaining limits

- Leave/payroll focused regression: **81/81 passed**; UI logic at that point: **117/117 passed**.
- First combined full regression: **642/642 passed**, 0 skipped (6m13s).
- Combined UI logic: **137/137 passed**.
- Application/test projects and the DatabaseSetup, RecruitmentCheck and LifecycleCheck tools compile with **0 errors**. The verification tools were built, not executed against HRMS.
- Added migration compatibility/retirement tests: **2/2 passed**. Incoming migrations run twice in a fresh disposable database, exercising new shift/approval/career tables, legacy salary copy/rename, department-column addition and selected verification scripts. Fictional employee/audit/retired Onboarding history is preserved; self-approval remains denied.
- Final full regression: **644/644 passed**, 0 skipped, 7m49s (`merge-combined-final.trx`), including the added migration/retirement checks. Results are in `/private/tmp/hrms-profile-settings.2bBZW7/results/` on the implementation machine.
- Isolated browser fixtures: **10/12 passed**. Two recruitment feedback cases at 1440px/390px time out waiting for the success toast, matching the pre-merge failures recorded in `three-module-maintenance.md`. They are not passing acceptance checks; recruitment toast behavior still needs separate investigation.
- Tests use disposable `HRMS_Tests_*` databases and fictional identities. No real account credentials, SMTP sending or normal background workers are used. Schema reads do not test real business workflows against the HRMS database.
- Build reports existing compiler warnings plus NuGet warnings NU1902/NU1903 for transitive `System.Security.Cryptography.Pkcs` 10.0.0. Dependency security remediation is outstanding; the merge is not a security sign-off.
- Existing e-Leave/payroll issues outside the integration checks are not automatically resolved by passing these tests. Final real-user acceptance should cover application, approval, payroll calculation/payslip, public recruitment and accepted-offer conversion on an approved test environment.
- Do not push or deploy until separately approved.
