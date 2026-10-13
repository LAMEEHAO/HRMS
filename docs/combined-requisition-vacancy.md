# Combined requisition and vacancy workflow

New vacancy specifications are entered in **Recruitment Management → Requisitions** below request details. Shared company, position/department/grade, requested openings and target start date come from the requisition, not separate entry. Job Vacancies is the approved-record/operational view, not a creation route.

## Workflow

1. Save draft stores both sections together, including incomplete drafts. A protected one-to-one specification is stored; no publishable vacancy exists yet.
2. Submit validates the request and vacancy specification, preserves field-level errors and entered values, and locks the submitted details.
3. The assigned first approver reviews both sections. Self-approval and out-of-order approval remain blocked.
4. If salary is incomplete, authorised HR uses **Complete HR salary** on the requisition. This is salary-only completion, not a third approval stage. Final approval remains blocked until both salary values are valid.
5. Final Super Admin approval creates exactly one linked **inactive DRAFT** vacancy using the approved headcount/details. Full headcount allocation can mark the requisition FULFILLED under the existing allocation rules. It does not publish or activate an application link.
6. Existing authorised opening, publishing, closing, cancellation and archiving actions remain in Job Vacancies. Material details approved with a combined requisition are locked; use a new requisition and its approval process for a material amendment. Proposed posting dates can still be maintained operationally, subject to existing validation.

Salary viewing requires active, effective **HR_MANAGER** membership, current-company assignment and sensitive-data access. Non-HR users do not see salary fields or amounts in requisition/vacancy forms, even when they have general sensitive-data access. Editing additionally requires recruitment editing permission. Selecting an HR dashboard or possessing a role claim alone does not qualify. Non-HR users may submit without salary; hidden/omitted salary fields never clear saved values. Forged salary edits are rejected.

## Existing records

- Existing requisition/vacancy/application/document relationships and approval history are not rewritten or deleted.
- Approved legacy requisitions without any vacancy relationship use **Complete vacancy details** from Requisitions, subject to creation permission and scope. Missing information is entered explicitly. If salary needs completion, HR completes it there before the inactive vacancy is created. No details are fabricated.
- Existing submitted legacy requests without the combined specification retain their original approval workflow. After approval, the same controlled completion action can supply their vacancy details.
- Historical multi-vacancy relationships are preserved; they are not consolidated. A requisition with any existing vacancy relationship cannot create another vacancy through the new completion action.
- Existing unlinked legacy vacancies remain visible under current scope/status/history/archive filters. The existing rule still prevents opening an unlinked legacy vacancy without an approved requisition.
- Direct standalone creation GETs redirect to Requisitions; standalone creation POSTs are forbidden, and the service rejects creation outside the combined workflow.

## Database deployment (separate administrator approval required)

`097_CombinedRequisitionVacancy.sql` adds an encrypted `requisition_vacancy_drafts` table and makes the requisition position, department and reason nullable so incomplete drafts can be saved. Submission still requires them. Existing FK relationships are retained. A unique company/creator/form-key constraint and serializable save transaction prevent duplicate new-request retries. Row versions protect existing-record changes.

`098_VerifyCombinedRequisitionVacancy.sql` checks schema and relationships. The scoped setup runner compares protected existing rows before/after and rolls back if they change. It does not run unrelated schema scripts or seed business records.

Only after explicit live-update approval:

```sh
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --project-dir /Users/lameehao/HQHRMS --combined-requisition-only --approved-combined-requisition-schema --rehearse
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --project-dir /Users/lameehao/HQHRMS --combined-requisition-only --approved-combined-requisition-schema
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --project-dir /Users/lameehao/HQHRMS --combined-requisition-only --verify-only
```

Until the schema is ready, the new requisition editor reports pending database setup instead of attempting incompatible writes. Reloading deployed application code requires the normal deployment/restart procedure; no automatic restart is performed by these source changes.

## Acceptance checks

- Save an empty draft, reopen it, complete both sections and submit. Missing values must be highlighted without losing entered data.
- Retry/double-click a new save/submit with the same form key: one requisition/specification only.
- Verify first approval cannot be bypassed, HR completion cannot alter non-salary details, and incomplete salary blocks final approval.
- Check non-HR, expired HR membership, forged role claims, missing editing/sensitive permission, cross-company/scope and forged salary requests.
- Complete final approval: one inactive DRAFT vacancy, copied openings/target date, original approval history, no automatic publishing/application link.
- Verify approved material edits are blocked while permitted operational opening/closing/cancelling still works.
- Complete an existing approved request with no vacancy; verify no historical relationship or original approval is rewritten.
- Reject/cancel a request and verify no vacancy was created.
- Verify list/history/archive filters, old creation URL/POST blocking, and existing public candidate application validation.

Automated SQL tests use unique disposable `HRMS_Tests_*` databases and fake/recording email senders. No real SMTP delivery is used. Live migration and commit/push require separate authorisation.

## Verification on 13 October 2026

- Full `HRMS.Tests` suite: **168 passed, 0 failed, 0 skipped**. Includes combined workflow, approval/salary security, atomic rollback/retries, legacy completion, migration preservation/repeatability, approval notifications and real Razor HTTP/CSRF/form-binding checks.
- Rerun after the HR-only visibility update: **168 passed, 0 failed, 0 skipped**. Real HTTP checks confirm salary controls are absent for non-HR users despite general sensitive access; service checks cover expired membership, read-only HR viewing and preservation of hidden salary values.
- Public validation, dashboard feedback and requisition progress UI logic: **31 passed**.
- Application compilation: no errors; 15 existing unrelated warnings in leave/payroll/module/interview code remain.
- `git diff --check`: passed.
- Pixel-level browser appearance and application restart/deployment have not been verified by these tests.

## Approved live schema update on 13 October 2026

Following explicit user approval after the tests passed, the scoped `097`/`098` update was rehearsed against live HRMS and rolled back, then applied successfully. Both runs verified that all original columns and rows across 16 recruitment/dependent tables were unchanged. A separate verification-only run passed. No application restart, commit/push or SMTP testing was performed.
