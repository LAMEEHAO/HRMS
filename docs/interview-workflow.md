# Interview workflow implementation and verification

Branch: `Main_New_UI`. This extends the existing HRMS recruitment implementation; it is not a separate application.

## Deployment status

**Deployed to HRMS on 12 October 2026 after explicit user approval.** Migration 093 and verification 094 completed successfully. Before/after hashes confirmed that every original row and column in 18 recruitment and dependent tables remained unchanged.

The first live page check exposed the deployment mismatch: Recruitment Management returned SQL errors for missing `on_hold_at` and `waived_at` columns. Applying the approved schema update resolved the failure; the existing signed-in browser session successfully opened Requisitions, Job vacancies, Candidates / Applicants, Employee Fill-Up Forms, the new Interviews workspace, Job offers and Onboarding. Verification 094 also passed in a second read-only check. No real records were submitted or changed in these browser checks.

The setup tool now provides `--interview-only` and requires `--approved-interview-schema` for schema writes; ordinary setup does not silently include the interview migration. `--interview-only --verify-only` performs its verification separately.

The preflight read on 12 October 2026 found zero duplicate active rounds, zero duplicate active panel assignments, zero existing feedback rows, and no new scorecard-template table. This is a point-in-time check, not a guarantee about later data.

A recoverable source snapshot (including prior uncommitted work) exists at `/Users/lameehao/Documents/Codex/hrms-interview-backup.ycB7Zv/`. This is a source backup, not a database backup. A backup branch was not created because Git metadata writes were unavailable. Existing unrelated edits were preserved.

## Features

Interview navigation now separates records, details and schedules. Recruitment Management → Interviews opens the existing records/Active/History/Archived list. View opens only that candidate's dossier, scorecard, panel progress and review. Interview Schedules appears between Recruitment Management and Recruitment Tools in the shared sidebar and opens the searchable schedule table. It inherits Recruitment Management visibility and the existing interview endpoint's permission checks; no new database permission grant is created. Duplicate History / archive and Schedule interview header buttons were removed; creating a round remains available through Add record in the interview records list and the existing next-round workflow.

- Recruitment's interview links and My interviews route lead to the shared interview workspace. Existing history/archive lists remain available.
- Templates support 1–20 weighted criteria, descriptions, evidence prompts, five rating anchors, required/optional settings and permitted Not assessed. Templates can be scoped by company, vacancy, position and round. Each round snapshots its criteria.
- New scorecards start unrated. Each assigned interviewer owns a private draft; final submission validates required ratings, evidence and recommendation, then locks the submission. Weighted averages are computed on the server with three-decimal storage and two-decimal presentation. Not assessed is excluded, not treated as zero.
- An authorised coordinator can reopen another person's submission with a reason. The original is retained as an encrypted revision. Waivers, restorations, panel changes, releases and decisions retain history.
- Scheduling uses company-local controls and UTC storage; historical round numbers are never reused. One lead must belong to the active panel. Conflict checks and duplicate protection run inside the save transaction. Minute-resolution controls preserve unchanged historical seconds. Completion is explicit, never inferred from a passed end time.
- Rescheduling, cancellation and no-show require reasons. Meeting actions render only HTTPS links. There is no new external calendar integration.
- The candidate dossier reuses application facts, protected CV access and the latest encrypted, candidate-authored pre-interview questionnaire. It does not ask candidates to re-enter information.
- Filtered, company/assignment-scoped counts distinguish upcoming interviews, pending final evaluations and released rounds ready for HR decision. Lists have search, vacancy/status filters and 25-row pagination.
- Existing notification routing, reminders, transactional events and email outbox are reused. Drafts do not count as final evaluations. Candidate-facing rejection messages exclude evaluation notes and internal decision reasons. Queued mail is not described as delivered.
- Next round, offer handoff, hold/resume and rejection remain human decisions. Next round opens scheduling; offer handoff opens the existing offer workflow. Neither creates an approved offer or employee automatically.
- Existing bottom-right feedback and smooth dashboard submissions are reused. Interview forms opt into scroll-preserving saves. Explicit form-binding prefixes prevent unrelated empty filters from blocking drafts.

## Permission and independent-evaluation rules

| Operation | Requirement |
| --- | --- |
| Own scorecard | Authenticated employee actively assigned to the round, within the current company; not removed/waived; open for evaluation. No unrestricted recruitment edit grant is added. |
| Schedule | Existing recruitment create/edit access with company/organisation scope. |
| Templates | Existing Recruitment Tools create/edit **and** approve access with company/organisation scope. |
| Coordinator review/decision | Existing recruitment approve **and** sensitive access with company/organisation scope. |
| Peer review by panel | Own required evaluation completed, all required panel evaluations resolved, explicit coordinator release. |
| Non-panel coordinator | Submitted evaluations only; never peers' private drafts. |

An HR approver who is also a pending evaluator cannot bypass blindness. Pending evaluators are redirected away from broader candidate evaluative screens and do not receive previous-round scores, screening ratings, internal notes or hidden peer payloads. Candidate facts remain available. Contact details are restricted to permitted independent coordinators; salary/bank/statutory records are not added to the panel dossier.

Removed assignments do not provide narrow access or count toward required feedback. Waived assignments cannot submit, and do not count toward required feedback. Their historical records remain. Reopening/restoring revokes release until requirements are resolved again.

## Decisions and archive compatibility

Normal decisions require a completed round, resolved required evaluations and release. Cancellation/no-show permit next round, hold/resume or rejection without invented feedback, but never an offer based on an unevaluated exception round.

Hold is stored on the interview; the application retains its existing stage. A held round cannot be bypassed by scheduling or archiving, including cancelled/no-show rounds. Resume is explicit and audited. Pending drafts still block completed-round resolution/archive. Removed/waived assignments do not create false missing-feedback blockers.

## Database rollout (approval required)

1. Obtain explicit approval for the HRMS schema update and a recoverable database backup through the database administrator/deployment process. Coordinate the application/schema rollout; do not mix old and new binaries.
2. Recheck the active database name and duplicate preflight. Do not delete/merge conflicting business rows automatically.
3. Use `Database/093_InterviewScorecards.sql` against the approved HRMS target. In that same connection, set `HRMS_InterviewSchemaApproved` session context to integer `1` **only after approval**. Without that context the script refuses non-test databases.
4. Run `Database/094_VerifyInterviewScorecards.sql`, then build/start the new application and perform the smoke checks below. Clear the approval session context or close the deployment connection.

The migration adds three tables (templates, encrypted feedback revisions and interview events), round criteria/mode/release/hold fields, panel waiver fields, structured feedback fields, foreign keys, indexes and JSON/range constraints. It makes existing overall score, recommendation and submitted timestamp nullable so drafts are representable. Existing values/timestamps are not overwritten; legacy scores remain legacy, not synthetic criterion ratings. New reference codes cover Strong No and No show. Payroll, leave, employee and unrelated schemas are not changed.

The migration is transactional and repeatable; the verification script is read-only. Existing recruitment/archive prerequisites must already exist. There is deliberately no destructive down script: after structured drafts exist, do not roll back to old binaries that assume every feedback row is final. Use a tested coordinated restore or forward correction.

## Verification and limitations

- .NET build and the complete automated suite are run against uniquely named disposable SQL Server databases, with fictional candidates and no email delivery workers.
- Workflow fixtures use the existing test convention of disabling foreign keys for sparse business fixtures. A separate migration test keeps constraints enabled, applies migration 093 twice and runs verification 094; it checks preserved legacy timestamps/scores, draft decimals, uniqueness, foreign keys and invalid JSON/rating rejection.
- HTTP tests start the real compiled Razor pages/shared layout on a loopback Kestrel test host. Authentication is fictional and exists only in the test assembly; no test identity handler is registered in HRMS. Checks cover CSRF, blind HTML, posted form context, validation, protected questionnaire, CV scan/integrity/missing-file responses and coordinator release.
- Source build has 12 existing warnings in Module, EmployeeLifecycleService, Leave and Payroll. They are outside this task. The temporary test launcher also reports a NuGet vulnerability-cache write restriction; a fresh vulnerability audit was not completed.
- The separate shell-launched browser specification suite could not launch Chromium in this environment (macOS process/port restriction); those specifications are not reported as passing. Interactive browser checks use the in-app browser and the isolated test host instead.
- Real mail delivery, real-user sessions, live deployment and every device/browser combination remain unverified. No real business records are archived, rejected, cancelled or deleted during testing.

### Manual smoke checks after approved deployment

1. As an authorised coordinator, open Interview Schedules → Scorecard templates. Save a job-related template. Use Recruitment Management → Interviews → Add record to schedule a fictional test candidate and select two panel members with exactly one lead. Confirm the company time zone and next round number.
2. As interviewer A, open My interviews. Read the permitted dossier and protected CV; confirm peers' notes/scores are absent. Save an incomplete draft, then try final submission without evidence: the affected fields should show errors. Supply evidence/recommendation and submit.
3. As interviewer B (including an HR approver assigned to evaluate), confirm A's submission is still hidden. Submit B's own evaluation. A coordinator should see only submitted evaluations and explicitly release the round before panel discussion.
4. Mark the interview completed. Test hold/resume, next round and offer handoff with disposable records. Next round should only open scheduling; offer handoff should not create or approve an offer.
5. Reopen another evaluator's submission with a reason; confirm its original remains in history and release is revoked. Check waiver/restoration and removed-panel access. Cross-company records must remain inaccessible.
6. Check filtered counts, reminders, notification deduplication and archive eligibility. Cancel/no-show exceptions must not fabricate feedback; a held round must remain blocked until resumed.
7. Check desktop split view and mobile stacked view, keyboard controls, bottom-right feedback, preserved save position and inline errors. Verify notification/outbox delivery separately using a controlled test recipient only after authorisation.

### Recorded results — 12 October 2026

- Full .NET suite: **148 passed, 0 failed, 0 skipped**, including isolated migration and real Razor HTTP tests. Final incremental application build: **0 errors**. The full compilation reports the 12 existing warnings described above; incremental output does not repeat them.
- JavaScript/UI logic: **31 passed, 0 failed**. JavaScript syntax checks and `git diff --check` pass.
- In-app browser: desktop split view and 390px mobile stacked view inspected; mobile document width was exactly 390px (no page-level horizontal overflow). Private draft save succeeded with a green bottom-right message and without navigating to the page top. Keyboard tab reached Save draft. Missing evidence on final submission produced an inline error with `aria-invalid=true` and the explicit summary “Record evidence supporting this rating.”
- Browser checks uncovered and fixed both the missing smooth-submit hookup and cross-form binding of empty optional filters. The HTTP regression now includes the actual shared form fields.
- Screenshot evidence (fictional test data only): `/Users/lameehao/Documents/Codex/hrms-interview-verification/mobile.jpg`, `draft-saved.jpg`, and `validation.jpg`.
- Disposable databases were cleaned up by their test fixtures. One database from an earlier interrupted test was inspected to verify its exact fictional company/application/CV identity, then removed. No HRMS business data was removed.

The schema verification and live recruitment page smoke checks passed after deployment. Real candidate mutations and email delivery were not tested. The passing results above do not constitute a claim that every HRMS module or production workflow is error-free.
