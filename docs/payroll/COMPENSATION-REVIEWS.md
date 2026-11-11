# Compensation reviews (4 November 2026)

Manual recommendations connect finalized KPI results and current system-issued LMS certificates to existing salary history and employee bonuses. No thresholds, salary entitlements, or automatic rewards are introduced.

## Operation

Payroll → Compensation Reviews. Select an active employee and at least one finalized appraisal/current completed-course certificate. Enter the new total basic salary and/or one-time bonus, dates and justification. Save a draft, amend it if needed, then submit it. A different active staff-linked authorized user, who is neither the recipient nor the proposer, approves or rejects it with a reason. An authorized non-recipient applies approved rewards. Draft owners may cancel drafts; an independent approver can cancel submitted/approved reviews. Applied reviews cannot be cancelled here.

“Recommend reward” on released appraisal details and LMS Training Records opens the form with employee/evidence selected. Controls are shown only with compensation create and sensitive-view grants. Every operation independently rechecks live company membership, module/ancestor activation and saved permissions; it does not rely on the button.

### Payroll handoff

Salary increases close the previous effective-dated salary and add a new approved salary record. Salary type and currency are preserved. Salary changes must start on a future month's first day; prior periods, overlapping/future changes, changed baseline rowversions, and payroll runs already generated for that month or later block application. No existing payroll run is recalculated.

Bonuses enter existing EmployeeBonuses. Payroll Setup BonusEnabled is enforced. When BonusRequireApproval is enabled, bonuses remain PendingApproval and enter the existing bonus approval flow if one matches; otherwise existing single-step bonus approval remains necessary. Compensation approval never skips that requirement. The register's Applied status means handed off, not paid. Payroll remains responsible for statutory calculations, inclusion and payment.

A review may contain both an appraisal and a certificate. Each piece of evidence can belong to only one active review for that employee/company, enforced by filtered unique indexes. Rejected/cancelled recommendations release evidence; applied evidence remains reserved. Rowversions plus serializable transactions prevent stale actions and repeat payouts. An ambiguous network retry may report a stale/duplicate action; reload the register before retrying.

Evidence is snapshotted with IDs, appraisal revision/score and certificate code/issue date. Eligibility is rechecked at submission/approval/application. Expired/deleted/superseded certificates, unfinished enrollments, foreign employees/sources and reopened appraisals are rejected. This first version recognizes system-issued course certificates only, not arbitrary uploaded external qualifications. HR still decides whether the qualification is relevant and deserving.

## Deployment (not applied to live HRMS)

1. Back up HRMS. Stop old HRMS apps/workers before deploying the new code.
2. On one approved SQL connection to HRMS run:
   `EXEC sys.sp_set_session_context @key=N'ApproveCompensationReviews', @value=1;`
   Then execute Database/161_CompensationReviews.sql and Database/162_VerifyCompensationReviews.sql on that connection.
3. CompanyAuthorization must be enabled. In Company Access Right Setup explicitly grant the new sensitive COMPANY module. View + View sensitive is required to read; Create recommends; Edit submits/applies; Approve decides. There are **no automatic grants**, including to existing administrators. Keep approvers separate from proposers and recipients.
4. Restart the app and sign in again. Payroll → Compensation Reviews appears only for granted users. Without migration, the module is absent; a directly authorized page displays setup-required status.
5. Rehearse with test staff, finalized appraisals and completed courses before real recommendations. Payroll must not already exist for the chosen future periods.

Schema: one additive table, compensation_reviews, plus one module row. Existing employee/account IDs, role assignments, salaries, bonuses and audit history are preserved. No schema auto-creation at web startup. Proposer employee identity is stored alongside user ID to prevent second-account approval by the same person. No live migration, role grants or GitHub push performed for this feature.

## Verification

Tests in tests/HRMS.Tests/CompensationReviewTests.cs cover validation, independence, live rights and company isolation, actual repeatable migration, salary history, stale actions, duplicate evidence/application, certificate eligibility, cancellation, bonus approval handoff, audit attribution, Razor rendering and anti-forgery. SQL integration uses a disposable HRMS_Tests database, not HRMS. Verification: the 28-test related regression set passed 27 initially; the remaining appraisal notification test exposed catalog entries lost in the preceding merge. Restoring appraisal update/reminder definitions made its targeted retest pass. All seven compensation tests passed, including SQL workflow, actual migration, bonus handoff and HTTP form checks. The clean application build has zero errors and 60 existing nullable/unused-parameter and Pkcs dependency warnings. A real-account visual and production rehearsal remains a deployment step.

Limitations: first version lists the latest 100 reviews; grants are module-level finance rights rather than amount thresholds or budget approval matrices. Payroll Setup remains the existing global configuration with its legacy optional Guid CompanyId; this feature does not reinterpret it as numeric company settings. No email/notification or automatic percentage calculations are introduced. Existing audit viewer sensitivity rules apply; compensation audit amounts use the same protected metadata path as other audited changes.
