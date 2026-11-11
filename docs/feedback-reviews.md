# Peer and 360° feedback

Implemented on `Main_New_UI` using the existing login, company-scoped module grants, audit writer and notification outbox. Feedback supports development; it does not alter official appraisal scores, salary, compensation reviews, or payroll.

## Pages and permissions

- **Feedback → 360° Appraisal**: requires the current company's `APPRAISAL_360` View + View sensitive information grants and COMPANY data scope. Create prepares draft rounds; Edit manages draft questions/assignments and changes deadlines/cancels rounds; Approve opens rounds and releases summaries. No administrator bypass.
- **Feedback → Assigned Reviews**: one inbox, with To complete / Submitted and an All / Peer / 360° filter. The original `ASSIGNED_PEER_REVIEWS` and `ASSIGNED_360_REVIEWS` IDs, routes and permissions are retained. Each assignment requires its actual type's View grant; saving and submitting additionally require that type's Edit grant. One type never grants the other.
- **My Appraisal**: displays released grouped feedback only to the employee, as soon as independent HR releases the feedback summary, including when no official appraisal exists. No reviewer names or raw comments are included in this projection.

All page handlers recheck the authenticated account, active company, current memberships, enabled module ancestors and saved grants. Assignment URLs only expose the assigned reviewer’s task. Staff must be active, in the company, and linked to an active unlocked login. HR cannot manage a round about themselves. Release requires a different HR employee who is neither a reviewee nor a reviewer in that round.

## Workflow

1. HR creates a draft: choose an appraisal cycle, name, deadline, Peer / 360°, questions, reviewees and reviewers. The initial reviewers are assigned to each reviewee; self-pairs are skipped, duplicate pairs rejected. A maximum of 500 assignments is allowed.
2. In the draft round, HR checks Assignments and can add/remove reviewers with a perspective: Peer, Manager, Direct report, Collaborator. Settings allows changes to the name and questions before opening.
3. HR opens the round with confirmation. The questions, type, cycle and assignments lock. Assigned reviewers receive ordinary HRMS notifications, subject to their grants. The inbox badge counts their editable pending tasks.
4. Reviewers open a full page, rate each question from 1 (Rarely) to 5 (Exceptionally), optionally comment, and Save draft. They can return later. Submit requires all ratings and explicit confirmation; submitted responses cannot be edited. Unsaved navigation prompts the reviewer.
5. HR monitors completion and reads submitted responses. Summary shows perspective averages only when that perspective has at least 3 submitted responses for that employee. Smaller groups display “Not enough responses to display.” All assigned responses for the employee must be submitted before release.
6. Independent HR writes strengths and development areas without names or quotations, then confirms release. Each summary is immutable. Once every reviewee's summary is released, the round becomes Released. The summary is supporting information in My Appraisal.
7. Deadlines can be extended/changed with an audited reason. Existing notification deadlines update. Cancellation requires a reason, retains records, and stops remaining submissions. Rounds with released summaries cannot be cancelled.

A small round or a one-person perspective cannot produce an employee-visible numerical summary. Plan sufficient reviewers before opening. This version deliberately does not reopen submitted responses, replace reviewers after opening, or lower the privacy threshold. Cancel an unreleased round and create a corrected one if its assignments are wrong. No self-review is included; official self-assessment remains in My Appraisal.

## Database deployment

Migration **177_FeedbackReviews.sql** creates three additive tables: `feedback_rounds`, `feedback_assignments`, `feedback_summaries`. SQL foreign keys, JSON/check constraints, unique assignment/summary indexes, rowversions and immutable-history/company guards enforce integrity. **178_VerifyFeedbackReviews.sql** verifies installation. No existing accounts, employees, permission rows, official appraisals or audit records are deleted or rewritten. Module labels/capabilities are updated; existing grants are not broadened or manufactured.

This change is not installed automatically at app startup. Before approved live deployment:

1. Back up HRMS and stop all HRMS apps and workers. Rehearse on a disposable restored database first.
2. Deploy matching application code.
3. In one SQL connection to the approved HRMS target, run:

   ```sql
   EXEC sys.sp_set_session_context @key=N'ApproveFeedbackReviews', @value=1;
   -- Execute Database/177_FeedbackReviews.sql, then Database/178_VerifyFeedbackReviews.sql in this connection.
   ```

4. Keep CompanyAuthorization enabled. Review the company's existing feedback grants in Access Right Setup. Give only designated HR the HR sensitive view/create/edit/approve capabilities; give assigned reviewers the appropriate review type's view/edit rights. Check both original reviewer-type permission rows. Legacy grants on these formerly placeholder pages must be reviewed before use.
5. Restart apps/workers on the new code. Sign out/in and verify the two Feedback sidebar items. Until installation, the items show Soon and the page shows a setup notice.

Do not apply the new database schema or enable this feature in production without the user's separate deployment approval.

## Confidentiality and limits

- Authorized HR can see individual submitted responses. This is confidential feedback, not anonymous feedback to HR.
- Employee summaries exclude reviewer identity and raw comments. HR must still review their own narrative for identifying details; automatic semantic anonymization is not provided.
- Drafts save on the explicit Save draft action, not on every keystroke. The UI warns about unsaved changes; a browser crash can still lose unsaved text.
- The fixed labeled rating scale is 1–5. Questions lock on opening. No configurable weighted feedback scoring, anonymous external reviewers, or official-score integration is provided.
- Due dates sort/highlight overdue work; they do not silently discard or lock late responses. Cancellation/release locks the round.
- No new outbound email transport is added. Assigned-review notifications use the existing notification worker and its configured channels. No real external email is sent by the isolated tests.
- Audit events capture actors, company, identifiers and operations, not response bodies. Existing audit protections continue to apply. A SQL Server sysadmin can disable database guards; this implementation cannot prevent a database owner from altering the database itself.

## Verification

Run the feedback SQL/service/HTTP/notification tests and existing KPI regression tests against generated `HRMS_Tests_*` databases, never the live data. Cover migration reruns, cross-company denial, current grant revocation, CSRF, reviewer-only access, partial draft binding, final submission lock, stale rowversions, independent release, threshold suppression, safe My Appraisal summaries, audit/outbox rollback, and notification resolution. Verify page layouts at desktop, tablet and mobile widths and keyboard modal behavior.

## Deployment findings (read-only HRMS check, 10 November 2026)

The live HRMS database has not received migration 177. None of its current `APPRAISAL_360` grants has Create or View sensitive information. Installing the schema alone therefore does not give anyone HR feedback-management access. Several employee reviewer grants are also view-only. This is preserved intentionally; the feature does not interpret a broad administrator role name as permission to read private responses.

Before activation, confirm the intended company and HR group. A candidate is **HQ Holdings Sdn Bhd → HR Manager**, which already has confidential Staff Scorecard access; the new feedback permissions still need explicit approval/configuration. Give reviewers Edit on their actual Peer / 360° review module if they should submit responses. Keep the two underlying reviewer grants separate even though the sidebar has one Assigned Reviews item.

## Main implementation files

- `Models/FeedbackModels.cs`, `Data/AppraisalMapping.cs`: separate round, assignment and released-summary storage.
- `Services/FeedbackService.cs`, `AppraisalAuthorization.cs`: company/individual authorization, workflow, validation, transactions, concurrency and safe summary projection.
- `Services/FeedbackNotificationPolicy.cs`, `NotificationRouter.Feedback.cs`, existing router/access integration: reviewer-only outbox notifications and resolved-task checks.
- `Pages/Dashboard/Feedback.cshtml(.cs)`, `_FeedbackCreate`, `_FeedbackReview`, `_FeedbackRound`, `_FeedbackEmployeeSummary`: full-page forms, centered short-action dialogs and summary presentation.
- `Pages/Shared/_DashboardLayout.cshtml`, `NavigationPermissionService.cs`, `ModuleSetup.cshtml`, `Module.cshtml.cs`, `DatabaseNavigationAccessMiddleware.cs`: shared navigation, badge, routes and live permission boundaries.
- `Pages/Dashboard/Appraisals.cshtml(.cs)`: employee summary integration in appraisal details.
- `wwwroot/css/feedback.css`, `wwwroot/js/feedback.js`: theme-based responsive UI, wizard, focus restoration, draft progress and unsaved-navigation protection.
- `Database/177_FeedbackReviews.sql`, `178_VerifyFeedbackReviews.sql`: additive installation and verification.
- `tests/HRMS.Tests/FeedbackTests.cs`, `FeedbackHttpTests.cs`: SQL/service/HTTP/notification coverage. Existing KPI HTTP tests register the new scoped service.


## Verification results — 10 November 2026

- Broader KPI/appraisal + feedback + scoring regression run: **43 passed, 0 failed, 0 skipped**.
- Final focused feedback run, including inactive-cycle validation: **11 passed, 0 failed, 0 skipped**. An additional schema-failure test passed, verifying that a missing rowversion makes both readiness and the SQL verifier fail closed. The runs cover **45 distinct relevant tests** in total; the focused runs repeat the shared feedback cases.
- Browser verification: **24 checks**, at **1440 / 1024 / 768 / 390px**, with no remaining page overflow, wizard-step, or focus-return failures. Screenshots and measurements: `/Users/lameehao/Documents/Codex/feedback-ui-20261110/`.
- The real HTTP test exercised CSRF rejection, a partial draft save, final submission, locked responses, role/sensitive-access denial, and the released employee summary in My Appraisal.
- JavaScript syntax and `git diff --check` passed. The app/test builds compile; existing warnings in unrelated recruitment/payroll/leave/LMS code and two older test files remain. No new feedback-file compiler warnings were reported.
- Tests used generated isolated `HRMS_Tests_*` databases and synthetic staff only. Live HRMS received read-only schema/permission inspection. No production migration, account/employee/payroll edit, permission grant or GitHub push was performed.

## Cycle integration

Cycle details and participant progress link to feedback rounds using the existing CycleId. These panels require the separate sensitive HR feedback grant; they never expose raw responses. The create wizard preselects the cycle and defaults to current appraisal participants, with an explicit standalone developmental-feedback option enforced on the server. Historical rounds are preserved.

Assigned managers (Team Appraisals) and assigned HR finalizers (Staff Scorecard) with sensitive-content permission may read only released grouped ratings and HR themes for their assigned appraisal. Unassigned administrators cannot use this projection. My Appraisal groups released feedback by cycle beside matching official reviews and labels feedback without a current official appraisal as standalone. Official scoring, review transitions, confidentiality thresholds and independent feedback release remain unchanged. Closing a cycle does not automatically cancel or finish its feedback; the cycle panel warns about unfinished rounds. No new schema or mandatory-feedback policy is introduced.
