# Module Audit Trail viewers

Initial implementation: 19 October 2026, published on Main_New_UI as 7c34b8d. Navigation migration 119 was subsequently applied to the configured HRMS database on 19 October with separate user approval; all seven registrations and preserved role grants were verified. The 20 October routing fix below requires no further database migration or access-right changes.

## 20 October 2026 — audit menu routing fix

The e-Leave and Payroll sidebar entries appended legacy business-page query values (`scope=full` and `scope=Own`). With no `Filter.*` query present, Razor's complex-property binding fell back to unprefixed query keys and bound those values into `Filter.Scope`. The audit reader correctly rejected them because it accepts only `company` or explicitly authorized `global` scope. Prior HTTP tests opened clean direct URLs and missed the menu redirect.

- Removed the legacy scope arguments from those two menu redirects; existing URLs and menu identities are retained.
- Explicitly named the audit model-binding prefix `Filter`, so old bookmarks with unprefixed `scope` cannot override audit filters. `Filter.Scope=global` still requires platform-admin authorization; no permission check was relaxed.
- Extended real Razor HTTP checks to follow every module's actual sidebar redirect, open old bookmarks, load two pages of events, search a record and render permitted changes for a platform admin while ordinary readers remain summary-only. No audit data was manufactured in HRMS; populated HTTP fixtures use disposable databases.
- Read-only verification against the configured HRMS database confirms all seven registrations are active and the existing account's menu/read/sensitive-detail checks pass. Payslip & Claims has no recorded events at this inspection and correctly remains an empty state.
- Restart the local application after updating the source/build. No additional SQL migration, employee/account change, role grant or audit-history rewrite is required for this fix.

Verification for the routing fix: the new menu-following HTTP test first reproduced the e-Leave 403 on the original code. After the fix, 27 audit/Leave/Payroll regression tests and 69 UI logic checks passed; the application compiled successfully. Live HRMS checks were SELECT/read-service only. Real browser visual/click testing was not performed, and this update has not been committed or pushed as part of the routing-fix request.

## Scope

Seven independently permissioned, read-only destinations:

| Module | Registration / slug | Implementation |
|---|---|---|
| System Setup | SYSTEM_AUDIT_TRAIL / system-audit-trail | New; company view plus verified-platform-admin global setup scope |
| Employee Management | EMPLOYEE_AUDIT_TRAIL / employee-audit-trail | New; employee events and explicitly recorded staff-account events |
| Recruitment | RECRUITMENT_AUDIT_TRAIL / recruitment-audit-trail | New; typed event mapping, validated generic recruitment/offer approvals |
| Asset Management | ASSET_AUDIT_TRAIL / asset-audit-trail | New; existing Asset and AssetCategory events |
| e-Leave | LEAVE_SETUP_AUDIT / leave-setup-audit | Reuses existing ID, grants and /Leave/LeaveSetupAudit URL |
| Payslip & Claims | PAYSLIP_CLAIMS_AUDIT_TRAIL / payslip-claims-audit-trail | New; recorded EmployeeBonus events only initially |
| Payroll | PAYROLL_AUDIT / payroll-audit | Reuses existing ID, grants and /Payroll/PayrollAudit URL |

KPI/Appraisal and LMS are deferred. Existing record-specific asset/recruitment histories remain unchanged. No new audit capture, audit table/column, backfill, emergency mechanism or approval/business-rule change is introduced.

## Access and data handling

- Normal active, unlocked authenticated accounts need their own audit-page CanView grant, plus fresh current-company membership. Parent/business-page access alone is insufficient. Disabled/deleted accounts fail closed. Existing valid SYSTEM_DEVELOPER/SUPER_ADMIN full-access behavior is preserved; role claims alone are insufficient.
- IsSensitive=true allows separate CanViewSensitive assignment. Existing false sensitive flags remain false. In particular ordinary existing Leave/Payroll readers now receive summaries unless sensitive viewing is explicitly granted. Existing setup-audit grants do not expose private leave transactions.
- The System Setup global scope requires audit-page access and a current platform membership. It only includes allowlisted global entity types without recorded tenant attribution; null company is not an all-company wildcard.
- Mapping, tenant predicates, visible-field search, count, stable timestamp/ID ordering and 25-event paging run in SQL. Only the final page is materialized. Request inputs are validated and parameterized; raw SQL fragments come from the closed catalog.
- Recorded company evidence must be consistent. Duplicate/invalid/conflicting company metadata excludes a row. Explicit metadata can attribute public events with null top-level company. Missing historical ownership is never guessed from today's employee company. Related generic/specific recruitment events keep their individual IDs; no history rows are copied into audits.
- Actor IDs remain recorded IDs; current staff names are scoped display lookups, not historical snapshots. Deleted/missing accounts fall back to the recorded ID; null actor/outcome stays Not recorded unless a recognised payload supplies evidence. Candidate identity is never invented for arbitrary null actors.
- Sensitive details are server-side allowlisted by entity. No raw ActionDescription/JSON, arbitrary reasons, protectedReason decryption, account/password/token contents, document URLs, bank details or private interview notes are exposed. Search covers only visible entity types and numeric record/event IDs, never hidden payloads.
- Inline native details disclosures use the same scoped result (no weaker detail endpoint). Request groups are opaque hashes, not raw request IDs. Output is Razor encoded; rendered details are bounded. Responses use no-store. There are no export/edit/delete controls; valid POST requests return 405.
- CompanyTimeService supplies display/filter time zones. Dates use inclusive local start and exclusive next-day boundary, including midnight clock transitions. Stored timestamps are unchanged.

## Honest coverage limits

This is a viewer project, not complete audit capture. Per-module notices disclose existing missing writers. Leave remains setup-only; Payslip & Claims currently has bonus events, not complete claims/overtime/payslip tracking.

Legacy PayrollAuditLogs are retained but excluded from this company viewer: neither they nor PayrollRun records provide trustworthy historical CompanyId, authenticated UserId or a recorded timezone. Joining to an employee's present company after transfer does not establish historical ownership. No multi-store union or historical payroll attribution repair is claimed. Existing Payroll Records functionality is untouched. Resolving this gap requires a separately approved capture/attribution change, not backfilling guessed history.

Conflicting or unprovable old events are excluded without revealing foreign-company counts. Some safe fields may be absent because old payload schemas did not record them. Arbitrary reasons remain withheld even from sensitive viewers. Large installations should review query plans/indexes against their real volume before rollout; no production performance benchmark or new index is claimed.

## Files

- Services/AuditTrailCatalog.cs: explicit seven-module source registry and coverage notices.
- Services/AuditTrailReadService.cs: authorization, scoped SQL, filters, dates and paging.
- Services/AuditTrailDisplay.cs: safe event/detail projection.
- Pages/Shared/AuditTrailPageModel.cs and _ModuleAuditTrail.cshtml: shared read-only handlers/UI.
- Pages/Dashboard/AuditTrail.cshtml(.cs): allowlisted destination for the five new menus.
- Pages/Leave/LeaveSetupAudit.cshtml(.cs), Pages/Payroll/PayrollAudit.cshtml(.cs): retained URL wrappers.
- Pages/Dashboard/Module.cshtml.cs, Services/DatabaseNavigationAccessMiddleware.cs, Program.cs: redirects, direct route guards and dependency registration.
- wwwroot/css/module-audit-trail.css: existing theme tokens, responsive filters/table, focus styles and compact disclosures.
- Database/119_ModuleAuditTrailNavigation.sql and 120_VerifyModuleAuditTrailNavigation.sql: guarded configuration migration and SELECT-only verification.
- tests/HRMS.Tests/ModuleAuditTrailTests.cs, ModuleAuditTrailHttpTests.cs, ModuleAuditNavigationMigrationTests.cs; updated LeavePayrollMergeTests.cs; tests/ui/module-audit-trail.logic.cjs.

## Deployment — separate approval required

1. Review/approve the code, target database and named ordinary-user/sensitive grants separately. Back up the database and snapshot the two existing module rows and permission rows. Existing platform admins retain their established exception.
2. Build/deploy the application first in a development environment. The five new menu links will not appear merely from changing source code: navigation is database-driven. Do not start a local app against live data as a substitute for an approved deployment.
3. Only after explicit database approval, connect to the intended HRMS development database. In the **same SQL connection** set `ApproveModuleAuditTrailNavigation` session context to 1 as shown at the top of 119, then run 119. This is not an application startup migration. The script checks the database name, parent codes, existing route ownership and archived collisions, and uses a transaction. It inserts five menus and relabels/aligns two reused viewing capabilities; it never writes role grants, business data or audit history. Do not bypass a failed collision check by deleting existing rows.
4. Run 120. Expect seven PASS rows and no duplicate-route result rows. Compare pre/post permission snapshots and retained Leave/Payroll IDs. 119 is idempotent. Close/reset the deployment connection afterwards.
5. Restart application instances to clear navigation caches. Use existing Access Right Setup to approve only intended groups/companies for the new audit pages. Grant sensitive viewing separately where needed; do not copy all parent permissions or mass-enable sensitive grants.
6. Sign in as permitted and denied ordinary users; check seven destinations, old Leave/Payroll bookmarks, company switching, details, date filters, counts and search. Verify a current platform admin can use global System Setup while ordinary users cannot. Validate desktop/mobile appearance with a browser before production rollout.
7. If rollback is needed, first deploy the previous application version. With separate approval restore reused menu metadata from the pre-deployment snapshot and deactivate the five new registrations, preserving IDs/history and any reviewed grant records. Do not drop audit stores or delete history. No automatic destructive down migration is supplied.

## Verification

Verified results (19 October 2026):

- Application build: passed, 0 errors (existing warnings remain).
- Full regression: **399 passed, 0 failed, 0 skipped**, 11m16s. This run preceded the final read-side edge-case hardening.
- Final focused rerun after that hardening: **20 passed, 0 failed, 0 skipped**, 31s. Covers every module's explicit grants/revocation, fresh account/company/membership checks, ordinary versus platform/global access, tenant attribution, generic offer-process mapping, summary/detail redaction and hidden-value search, timezone boundaries, stable SQL paging, legacy payroll exclusion, the two reused routes and all seven real Razor HTTP pages, no-store, CSRF/read-only requests, unsupported-handler rejection, malformed filters, and no audit writes. Also executes 119 twice and 120, checks seven PASS rows, preserved IDs/grants, no new ordinary grants, approval gating and collision rollback.
- UI logic/source checks: **68 passed, 0 failed**, including five new viewer checks.
- `git diff --check`: passed.

SQL tests use disposable HRMS_Tests_* databases and clean up their own databases. They do not run the normal application workers, contact real SMTP or migrate HRMS. No total of 419 distinct backend tests is claimed: the final focused run overlaps the full regression and adds the last target-ownership case.

Test artifacts from this session: `/private/tmp/hrms-emergency-deploy/results/module-audit-regression.trx` and `/private/tmp/hrms-emergency-deploy/results/module-audit-final-focused.trx`. For later runs, configure `HRMS_TEST_SQL_SERVER` for a development/test SQL Server account allowed to create/drop disposable databases, then run `dotnet test tests/HRMS.Tests/HRMS.Tests.csproj --no-restore` and `node --test tests/ui/*.logic.cjs`. Do not point a general migration runner at live HRMS to run these tests.

Browser pixel/interaction inspection has not been performed in this session (browser automation is disabled in the available environment). Responsive/theme/focus/disclosure structure is covered by UI logic/source checks; this is not a claim of visual sign-off. Existing compiler warnings and NU1902/NU1903 warnings for System.Security.Cryptography.Pkcs 10.0.0 predate this work and remain outside scope.
