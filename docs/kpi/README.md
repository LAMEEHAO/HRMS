# KPI & Appraisal workflow (version 2)

This feature reuses the existing appraisal cycles, forms, immutable form versions, criteria, appraisals, official scores, status history and historical HR actions. It does not change employee or payroll eligibility and does not create users, employee profiles, salary records or permission grants.

## Pages

- **Appraisal Cycles:** configure templates and section weights, publish versions, prepare cycles/deadlines, assign eligible employees and independent reviewers, inspect participant progress, close/reopen cycles.
- **Corporate KPI / Site Operational KPI:** draft and publish measurable objectives, preserve definition history and track actual progress. Employee goals reference published objective versions explicitly.
- **My Scorecard / My Appraisal / Self Assessment:** scoped views of the same employee appraisal, goal agreement, self-assessment, released results and acknowledgement.
- **Team Scorecards / Team Appraisals / Review Subordinates:** shared workflow for appraisals explicitly assigned to the reviewer.
- **Staff Scorecard:** company HR register, returns, independent finalization, reopening, reviewer reassignment and separately protected private HR notes.
- **Audit Trail:** the existing shared audit page, restricted to the new company appraisal audit module and sensitive-content permission.

Peer and 360-degree reviews remain unavailable. Evidence notes are supported; binary evidence uploads are deferred. Published objective owner/site identity stays fixed; create a different objective to change that identity.

## Configuration and permissions

Requires the existing company-authorization migration and `CompanyAuthorization:Enabled=true`. `KpiAppraisal:Enabled` controls writes. Production defaults remain disabled; explicitly configure deployment environments after migration. Readiness checking does not automatically install SQL.

Existing grants are deliberately preserved. A permission administrator must configure company role grants before staff can operate the new workflow. Platform membership and a role's name do not bypass these checks.

| Responsibility | Existing module(s) | Base permissions and named actions |
|---|---|---|
| Cycle/template administration | Appraisal Cycles | View; Create/Edit as appropriate; `appraisal.cycle.manage`, `appraisal.template.manage`, `appraisal.template.publish`, `appraisal.cycle.open`, `appraisal.cycle.close`, `appraisal.assign`; reassignment/cancellation actions if delegated |
| Company/site objectives | Corporate KPI / Site Operational KPI | View/Create/Edit as appropriate; Approve plus `appraisal.objective.publish` to publish |
| Employee | My Scorecard / My Appraisal / Self Assessment | View/Edit; `appraisal.goals.submit`, `appraisal.self.submit`, `appraisal.acknowledge` for the chosen entry route |
| Assigned reviewer | Team Scorecards / Team Appraisals / Review Subordinates | View/Edit/Approve/View sensitive; `appraisal.goals.agree`, `appraisal.goals.return`, `appraisal.manager.submit`, `appraisal.return` as delegated |
| Company HR | Staff Scorecard | COMPANY data scope, View/View sensitive; Approve + `appraisal.finalize`, `appraisal.return`, `appraisal.reopen`; Edit + `appraisal.reassign`, `appraisal.cancel`, `appraisal.goals.change` as delegated |
| Private HR notes | Staff Scorecard | Explicit `appraisal.private_notes`; Edit to change notes; subject cannot view or edit their own private HR notes through this facility |
| Appraisal audit | Audit Trail under KPI & Appraisal | View and View sensitive; no editing/deletion handlers |

Configure named actions in the existing **Company Access Right Setup** for the appropriate company and group. A named action does not substitute for its required base permission. No migration seeds newly allowed actions or audit-view grants. Existing personal-review modules are marked sensitive; SELF access remains confined to the authenticated person's own permitted record without granting access to anyone else's information.

Assignment requires an active company employee with an active, unlocked linked login. Reviewers must be different employees in the same company and have an appropriate active review membership, sensitive access and goal-agreement/manager-submission rights. Missing account links are shown as eligibility problems; they are not fixed by generating accounts. A finalizer must differ from both the subject and the submitting manager.

## Workflow and scoring

`Goal preparation -> goal agreement -> self-assessment -> manager review -> HR review -> finalized -> acknowledged`.

Returns, goal revisions and reopening preserve prior snapshots. Reassigning a reviewer preserves prior attribution and requires the new reviewer to submit if a manager review was already submitted. Closing does not mark incomplete appraisals complete. Explicitly cancel unresolved participants with a reason before closure; finalized records can still be acknowledged after closure. Reopen a closed cycle before reopening an individual result.

Section weights are company/template configured and total 100%. Criterion/goal weights within a section total 100%. Manager inputs determine the official score; self-ratings are context. Each item and the final result are capped at 100. No salary, bonus, promotion, employment status or payroll action follows automatically.

- Rating: `100 * (rating - minimum) / (maximum - minimum)`.
- Higher is better: `min(100, 100 * actual / target)`.
- Lower is better: `min(100, 100 * target / actual)`; zero actual explicitly earns 100 without division.
- Milestone: 0 or 1, normalized to 0 or 100.
- Numeric targets must be positive. Negative targets/results are unsupported.
- Missing items block submission. Optional N/A requires a reason and no value; remaining items are reweighted within that section. Entirely N/A sections are invalid.
- Decimal calculation precedes final two-decimal AwayFromZero rounding. Stored contribution rounding is reconciled deterministically and disclosed in the breakdown.

Example: a configured 60% KPI section scoring 94 and 40% competency section scoring 70 yields `84.40`. These weights are an example, not a hardcoded split. Published policy/template/goal references and submission/final-result snapshots permit reproduction of historical results. Legacy records retain their stored scores and show only recorded history; missing acknowledgements or self-ratings are never invented.

Employee results and manager feedback are released only at HR finalization. HR-private notes do not enter employee view models, result snapshots, CSV exports, emails or bell previews. The latest released result remains visible while a newer revision is under review.

## Schema and deployment

- `143_KpiAppraisalWorkflow.sql`: transactional, approval-gated, repeatable migration.
- `144_VerifyKpiAppraisalWorkflow.sql`: read-only verification.
- Six new business tables: form sections, goal identities, goal agreements, goal versions, separate review inputs and immutable review/result versions. A migration marker records installation.
- Additive fields on cycles, form versions, criteria and appraisals distinguish the new engine and retain deadlines/release/revision metadata.
- Reuse original bigint sequences. Where an existing sequence is behind manually inserted IDs, advance it forward past the table maximum; never change an existing ID or reset a sequence backwards.
- Database triggers protect immutable published/submitted content and reject cross-company/incorrect appraisal references. App writes also check company, individual scope, base grants, named actions, stage, rowversion and independence.

Back up HRMS, verify the backup and rehearse on a restored isolated copy first. In one explicitly authorized connection:

```sql
EXEC sys.sp_set_session_context @key=N'ApproveKpiAppraisal', @value=1;
-- Run Database/143_KpiAppraisalWorkflow.sql
-- Then Database/144_VerifyKpiAppraisalWorkflow.sql
```

Do not run development seeds against HRMS. Restart application instances/workers with the updated code before staff start using the new workflow; old notification workers do not understand appraisal events. Enable the feature and configure explicit company permissions. Audit and notification outbox writes participate in successful business transactions; notification delivery uses the existing deduplicated worker and pinned company/global email templates.

Disabling writes is not a database rollback. Preserve the new tables and snapshots after use; prefer a forward fix. Restoring a backup requires an explicit plan for writes made since that backup. No automatic destructive rollback script is provided.

## Local testing

Use synthetic records in an isolated `HRMS_Tests_*` database, never real staff appraisals. The test fixture accepts `HRMS_TEST_SQL_SERVER` through its environment; do not commit or print credentials. An optional `HRMS_TEST_DATABASE_MANIFEST` records database names owned by the test runner for cleanup after a test-host crash.

```sh
dotnet test tests/HRMS.Tests/HRMS.Tests.csproj --filter 'FullyQualifiedName~Kpi|FullyQualifiedName~Appraisal'
node --test tests/ui/*.logic.cjs
```

For a manual company test, use three distinct, explicitly authorized staff accounts: employee, assigned reviewer and HR finalizer. Publish a template, assign the employee in a draft cycle, open the cycle, then complete the workflow in those roles. Verify that self/manager/HR cannot finalize their own review, other-company IDs are denied, revoked permissions take effect, manager drafts stay hidden from the employee, and old results survive returns/reopening. Use a non-delivering test mail sender. No live email is sent by the automated tests.

Review registers use server-side pagination; cycle/template/objective registers have search/filter controls. Selection lists are bounded (cycles 100, template choices 200, objectives 200, people/participant metadata 2,000) and histories show up to 100 recent entries. These limits do not delete historical records. Large-directory searchable selectors and additional history pagination are future enhancements.

### Task calendar

After the KPI workflow and My Space / My Team navigation are installed, run
`Database/196_AppraisalTaskCalendar.sql` against HRMS. It creates calendar, attachment,
comment and scoring-policy tables. On first install it copies company page grants
from My Scorecard and Team Scorecards. Manage subsequent grants through Access Right
Setup. Team Tasks checks the employee's current reporting hierarchy on each request.

Assignments and submissions use the existing `Recruitment:Files:ScannerPath`
scanner (exit zero for a clean file). Configure `KpiAppraisal:Tasks:MaxFileBytes`
to set the per-file limit. The default is 10 MB, with 25 MB and ten files per request.
The private database stores files and downloads require a current task grant and a
signed ten-minute link. For an isolated development environment only, explicitly
set `KpiAppraisal:Tasks:AllowUnscannedDevelopmentUploads` to permit uploads without
a scanner.

Under Appraisal Cycles, open a cycle to configure task scoring. The default
completion/on-time/quality weights are 40/30/30 and the default appraisal
contribution is 0%. An unavailable signal is omitted and the available weights
are rescaled. The first submission is compared to the original deadline in
company time. Finalization snapshots the score and contribution for that revision.

### Task attachments (phase 1)

Install `Database/197_TaskAttachments.sql` after the task calendar migration.
It adds attachment metadata and private SQL blob storage for existing task IDs.
The original calendar upload flow remains in use while the new components are
integrated. The new API is available to Razor pages through `_TaskFilePanel`,
with `task-files.css` and `task-files.js`.

The authenticated Razor Page is `/Dashboard/{roleDashboard}/tasks/{section}/files`.
Use the My Tasks or Team Tasks section for the owner or reporting line. Use the
Staff Scorecard section for authorized HR readers of assigned tasks. All POSTs
use the standard Razor antiforgery header.

| Method and handler | Request |
| --- | --- |
| GET | `taskId` and optional `history=true` |
| POST `Upload` | Multipart `taskId`, `kind`, `uploadId` (a request GUID), and repeated `attachments` |
| POST `Replace` | Multipart `taskId`, `uploadId`, `expectedVersion` from the list response, and repeated `attachments` |
| POST `Remove` | `taskId` and `fileId` |
| GET `Download` | Use the signed download URL from the list response |

Uploads require `Recruitment:Files:ScannerPath`. The API saves only scanned files.
Configure `KpiAppraisal:Tasks:MaxFileBytes`, `MaxFilesPerTask` and
`DeniedExtensions` in the same section. The default is 10 MB per file and ten
active files per task, with a 30 MB per request limit. Replacement keeps
superseded submissions available through history and excludes them from the
active file limit. Soft-deleted files disappear from both lists and can no
longer be downloaded. Downloads expire after five minutes and remain subject to
current access and scan status. PDF preview depends on browser support, with
download available as a fallback.
