# KPI & Appraisal implementation report

Date: 29 October 2026. Branch: `Main_New_UI`. Changes are local and have not been committed or pushed to GitHub.

## Implemented

Company-scoped templates and immutable published versions; weighted sections and rating guidance; cycle deadlines, eligibility and reviewer assignment; corporate/site objectives and versioned parent links; employee goals and agreement; separate self/manager assessment; independent HR finalization, returns/reopening/reassignment; released results and acknowledgement; protected private HR notes; CSV registers; shared audit and durable notifications/email template pinning. Existing overlapping menu pages use the same records and service with their own permission-bearing route.

Employee, assigned reviewer and company HR scopes are checked on the server with fresh company grants, base permissions, named actions, active membership, record ownership/assignment and rowversion checks. Platform membership or an administrator role name does not bypass these checks. Official results use manager inputs; no automatic pay, promotion or employee-status changes are performed.

The module uses the existing dashboard layout, themes, rounded cards/forms, responsive registers and compact Read Guidance control. All new CSS is scoped to `.kpi-appraisal-page`; a collision with an older global `.appraisal-page` rule was found and removed by choosing a distinct scope.

## HRMS migration completed

Migration `143_KpiAppraisalWorkflow.sql` and read-only verification `144_VerifyKpiAppraisalWorkflow.sql` were run successfully against HRMS after a successful restored-copy rehearsal. A fresh COPY_ONLY/CHECKSUM backup was verified before the HRMS update. The migration was run twice to verify idempotency and committed only after original-column row-count/SHA256 comparisons passed for 22 existing tables.

- Six new business tables plus a migration marker; additive columns on existing appraisal tables.
- Company/snapshot/ownership constraints, immutable-history triggers, rowversions and indexes.
- Existing module identities/routes retained; necessary edit/approval capabilities and action definitions advertised; personal-review modules marked sensitive; one company appraisal audit entry added.
- No existing grants expanded, no accounts/employee/salary records created, no live test appraisals inserted, and existing appraisal/HR-action/audit history preserved.
- Existing sequences that lag manually assigned IDs advance forward beyond the current maximum. No existing IDs change.

Backup: `C:\Program Files\Microsoft SQL Server\MSSQL15.SQL19\MSSQL\Backup\HRMS_before_KpiAppraisal_20261029_121742_90abe413.bak`.

Verification completed at `2026-10-29T12:17:45.582091+00:00`.

| Preserved table | Existing rows unchanged |
|---|---:|
| `appraisal_cycles` | 1 |
| `appraisal_forms` | 1 |
| `appraisal_form_versions` | 1 |
| `appraisal_form_criteria` | 5 |
| `appraisals` | 1 |
| `appraisal_scores` | 5 |
| `appraisal_status_history` | 4 |
| `appraisal_hr_actions` | 1 |
| `users` | 14 |
| `employees` | 22 |
| `roles` | 15 |
| `user_company_roles` | 22 |
| `user_platform_roles` | 4 |
| `role_module_permissions` | 2261 |
| `role_module_action_permissions` | 101 |
| `user_company_access` | 18 |
| `employee_salary_history` | 19 |
| `EmployeeSalary_retired` | 9 |
| `PayrollRuns` | 3 |
| `PayrollItems` | 41 |
| `Payslips` | 25 |
| `audit_logs` | 2292 |

## Tests

- Application build: **succeeded, 0 errors, 46 warnings** (existing dependency/nullable warnings noted below).
- KPI/scoring/transition/integration tests: **47 passed**, including full workflow, independent finalizer, release confidentiality, immutable versions, legacy read-only behavior, return/reopen/reassignment, concurrency/replay, company/SELF/TEAM isolation, revoked permissions, actual Razor rendering/CSRF/POST validation, audit atomicity and notification deduplication/company-template pinning.
- Targeted existing login/access regressions: **28 passed**.
- Targeted existing payroll, employee-account, HR setup and audit regressions: **88 passed**.
- Existing UI logic suite: **175 passed**. New script syntax checked.
- These are targeted runs, not a claim that the entire repository suite passed. An earlier broad run aborted in the host's configuration/file-watcher path; relevant tests were rerun successfully in smaller groups with configuration reload disabled. No global application workaround was added for that test-host issue.
- Synthetic browser screenshots cover desktop/mobile cycle registers, template preview, the employee review, empty objective register, and blue/green/brown/black/custom themes; the complete synthetic browser workflow reached acknowledgement with a calculated result of 80.00, and private HR notes remained absent from the employee view. HRMS has restarted in the existing VS Code terminal using `dotnet watch --no-hot-reload run`; the authenticated local page check awaits the user signing in. HTTP tests render all ten entry routes and exercise actual form posting. No real staff appraisal was edited or real email sent for testing. The disposable browser host has stopped and the owned-test database manifest check found **0 remaining databases**; the restored rehearsal copy was also removed.

## Local configuration and permissions

`KpiAppraisal:Enabled=false` remains the global default. The local `appsettings.Development.json` enables writes after the approved HRMS migration. Existing `CompanyAuthorization` settings are retained.

Use **Company Access Right Setup** to configure the appropriate employee, assigned-reviewer and HR groups. Newly introduced action rights and audit-sensitive rights were deliberately not granted automatically. See [README.md](README.md) for the exact rights matrix and three-person test sequence. Active employees lacking active linked logins remain ineligible and are shown with a reason; no fake accounts are generated.

Restart every app/worker using this database with the updated code before starting new appraisal workflows. Older notification workers do not understand the new appraisal event. The previous version's generic placeholder pages do not provide this workflow.

## Limitations and deferred work

- Peer/360 reviews and binary evidence uploads are deferred; evidence notes are supported.
- Rating bands are not configured by this release; final totals are provided without inventing a rating label.
- Selection/history limits and larger-directory improvements are documented in README.md.
- Database administrators can bypass application/trigger protections with privileged SQL; database operational access remains a separate security boundary.
- Pre-existing build warnings include nullable/unread-parameter warnings and NU1902/NU1903 advisories for `System.Security.Cryptography.Pkcs` 10.0.0. No dependency version was changed in this implementation.
- Backup verification and passing tests do not prove every production scenario. Representative company-role acceptance testing remains necessary before real staff reviews.

## Files

New implementation: `Models/AppraisalModels.cs`, `Data/AppraisalMapping.cs`, `Services/AppraisalAuthorization.cs`, `AppraisalScoring.cs`, `AppraisalTransitions.cs`, `AppraisalService*.cs`, `AppraisalNotificationPolicy.cs`, `NotificationRouter.Appraisals.cs`; `Pages/Dashboard/Appraisals.cshtml(.cs)` and `_Appraisal*.cshtml` partials; `wwwroot/css/appraisals.css`, `wwwroot/js/appraisals.js`; migration/verify scripts and `docs/kpi`.

Integration changes: `Data/HrmsDbContext.cs`, `Program.cs`, dashboard module routing and middleware, shared audit catalog/reader, help content, email catalog, notification access/inbox/router, appsettings files. Tests include new KPI/scoring/transition coverage and narrowly adapted existing audit navigation/test-fixture support. No unrelated module or payroll business logic was changed.

## Navigation and audit-access follow-up — 29 October 2026

Applied `145_KpiNavigationSections.sql` and `146_VerifyKpiNavigationSections.sql` to HRMS after a fresh verified COPY_ONLY backup. Five GROUP containers now organize the existing pages: Planning & Setup; My Performance; Team Reviews; HR & Audit; Peer & 360 Reviews (Coming Later). Module Setup and the sidebar derive this hierarchy from the same module rows. Page IDs, routes, activation states and permissions are preserved by the repeatable navigation migration; no appraisal data or tables are changed.

The signed-in account `lameehao@gmail.com` was checked in HQ Holdings Sdn Bhd. Its company System Developer group had no `APPRAISAL_AUDIT_TRAIL` row. As requested, a separate audited permission correction grants this group View and ViewSensitive for that page **only in HQ Holdings (company 1)**. It grants no Create/Edit/Delete/Approve/Export and no additional companies. Other members of the same company group receive the same read-only access. Permission correction and navigation maintenance are recorded in the existing audit log. This correction is deliberately not an automatic grant in migration 145.

Two targeted SQL-backed tests passed: repeatable section migration/navigation with unchanged permission rows, and fresh company-sensitive audit authorization/revocation. Verified the real signed-in account can open the KPI Audit Trail, with the new section headings visible. The page correctly reports zero attributable KPI workflow events in this company; historical events were not fabricated. GitHub push remains unperformed.

## Template-save correction — 30 October 2026

Reproduced a client-side submission failure after smooth navigation between KPI pages: each script reload attached another document-level submit listener. The first listener marked the form as sending; a later listener cancelled the same submit. The user's form was valid and had `aria-busy=true` without a request reaching the server.

`appraisals.js` now initializes each page root once, attaches its submit handler to that root rather than the long-lived document, and installs the back-navigation reset once. Actual duplicate submits remain blocked. The button is now **Save template**, with explicit guidance that saving persists a draft and publication makes it eligible for new cycles. Success messages distinguish template saving/publication, cycle saving and assignment.

Verified the user's ANNUAL-REVIEW / Test draft with the Testing KPI section weighted 100% was saved in HQ Holdings as template version ID 2 and reloads correctly. Left it unpublished. The original browser tab now opens the saved draft. No schema migration, permission changes, real employee assignment or real cycle opening was performed for this correction.

Regression verification: **48 KPI/scoring/authorization/integration tests passed**, including expanded real HTTP form submissions for KPI-only template save, publication, cycle save, employee/reviewer assignment and cycle opening on isolated synthetic data. **177 UI logic tests passed**, including repeated smooth-navigation/script-initialization regression and actual double-submit protection. Updated an older audit-catalog assertion to recognize the already implemented KPI audit extension while preserving checks on legacy migration 119. Existing dependency/nullable build warnings remain. No GitHub push.

## Historical template clarity — 30 October 2026

Corrected the misleading universal Preview / edit link: historical templates now say View historical template, published versions say View published version, and permitted editable drafts say Edit draft. The historical preview has specific read-only guidance and Back to templates / Create new template links. Existing scoring versions, criteria and results remain unchanged; no legacy-to-new-engine conversion or historical editing was introduced. Application build passed with zero errors (existing warnings remain); verified the historical page and template register in the local signed-in browser. No migration or GitHub push.

## Cycle details and assignment clarity — 30 October 2026

Confirmed the active HQ register contains only the historical FY2026 cycle. Added See details for historical as well as new cycles. Historical details show the recorded name/code/period and explicitly explain that new employee assignments require a new cycle; no invented deadline defaults are shown. Historical progress now reports historical appraisal count rather than misleading new-workflow completion totals. Eligible new draft/open cycle details also offer Assign employee, with a permission explanation when assignment rights are absent. Existing assignment and transition server checks remain unchanged.

Build succeeded with zero errors (existing warnings retained). Two targeted tests passed: real Razor CRUD setup workflow including template publication/cycle save/assignment/open, and historical appraisal read-only preservation. Verified See details opens the real historical cycle after restarting the local watcher to clear a Razor hot-reload MissingMethodException. No new live cycles or employee assignments were created, no migration or permission change was made, and no GitHub push was performed.

## Cycle details / assignment layout — 30 October 2026

Participant Progress is now loaded and rendered only in Assign Employee (`Mode=assign`), including an explicit empty state before the first assignment. See Details (`Mode=cycle`) shows settings only and no longer queries participant rows. The assignment view also omits the unrelated cycle-register statistics and empty register. Cycle details uses one separated action footer: Save cycle and Assign employee on the left, Back to cycles on the right, with responsive wrapping on narrow screens. Existing authorization and assignment handlers are unchanged.

Verified both real local views read-only and captured desktop/narrow-screen spacing; no live cycle or assignment was edited. Expanded the isolated HTTP workflow test to check absence of progress on details and presence of empty/populated progress on assignment. Two initial runs used stale incremental Razor output and failed the added assertion about the unwanted empty cycle register. Cleared the isolated test artifacts and rebuilt; the final workflow test passed, including template publication, cycle creation, assignment and opening. Existing compiler/dependency warnings remain. No database migration, permission change or GitHub push.

## Cycle register spacing — 30 October 2026

Grouped See details / Assign employee in a compact aligned link row and kept the cycle-state reason and action together in a separate grid row with a subtle divider. Added register-specific column widths, consistent cell padding, matching control heights and unbroken date lines. The table retains horizontal scrolling on narrow screens. All styles are scoped to the KPI cycle register; existing form operations, required reasons, permission checks and confirmation behavior are preserved. Build passed with zero errors (existing warnings remain) and the real HQ register was visually checked without submitting any business action. No database or permission changes; no push.

## Eligibility panel design — 30 October 2026 (verified)

Replaced the plain eligibility bullet list with a dedicated `_AppraisalEligibility` partial: a keyboard-accessible collapsible summary, review count, inactive/login-unavailable totals, employee initial avatars, names/IDs, exact existing eligibility reasons and labelled status badges. Responsive cards and panel styles use the existing dashboard theme variables, with an explicit no-issues state. Eligibility rules, employee records and account provisioning are unchanged. Build passed with zero errors (46 existing warnings). After the user restarted the app, verified the redesigned panel in the signed-in HQ assignment page: 7 entries displayed as cards with matching reasons (3 inactive, 4 login unavailable). Confirmed collapse/expand and checked all seven cards fit at a 390px viewport without internal horizontal overflow; restored the browser viewport. Screenshot saved in the task artifacts. No database migration or GitHub push.

### Eligibility spacing and category filters (30 October 2026)
- Excluded the eligibility header from the generic details-summary padding rule that removed its horizontal inset.
- Added accessible category buttons, selected styling and a live result count. Initial view shows all blocked employees; choosing a category reveals All employees, which restores the complete list and hides itself.
- Verified in the signed-in local app: 7 initial cards, 3 inactive, 4 login unavailable, and reset to 7. Header computed padding is 17.6px by 19.2px. No employee or permission records changed.
- Clean application build: 0 errors, 46 existing warnings. Existing appraisal submit regression checks: 2 passed. No migration or GitHub push.

### Appraisal Cycles review fixes — 2 November 2026

- Saving cycle dates refreshes outstanding appraisal task deadlines in the same transaction, using the company timezone. Changed deadlines reset reminder counters. Existing email content is not rewritten.
- Existing cycles retain their pinned retired template for settings changes; retired versions remain unavailable for new cycles or replacement selection. The selected version is included even beyond the normal template picker limit.
- Exact-ID cycle loading supplements the recent-cycle list for cycle details and assignments. Template IDs never enter the cycle lookup.
- Cycle Create/Update audit values include CycleCode and TemplateVersionId before and after changes.
- Draft sections and rating criteria can be removed before saving; remaining field names/IDs are renumbered for Razor binding. Published versions remain immutable.
- Bulk assignment supports 1–100 employees and one independent reviewer. The existing assignment rules, audits and notification events are reused inside one transaction. Invalid employees, duplicates, stale versions and self-review reject the batch without partial assignments.
- Reviewer choices use a batched calculation of current active staff/logins, company role memberships, saved review/edit/approve/sensitive grants and required named actions. The same rule is checked server-side on assignment/reassignment.
- The HTTP regression assertion checks the actual Participant progress heading rather than matching guidance text.

Verification: 15 KPI SQL/HTTP regression tests passed. A strengthened actual two-employee batch test and older-cycle isolation test were then rerun (2 passed). Submit/navigation JavaScript checks passed (2). Application build passed with 46 pre-existing warnings and zero errors. Local browser checks verified the bulk panel and reviewer choices; an unsaved template demonstrated section/criterion removal preserving values and contiguous indexes. No real appraisal submissions were made during browser checks.

No schema migration required. No HRMS business records were changed by implementation/testing, and no GitHub push was performed. New behavior takes effect when the updated app is running; the user restarted HRMS and the updated controls were verified.
