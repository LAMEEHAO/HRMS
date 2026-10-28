# System Setup company authorization — implementation and deployment notes

Status: implemented on Main_New_UI against baseline `7828c66`; final verification results are recorded below. The design and separate membership stores were approved, followed by separate approval to publish the code to GitHub. `CompanyAuthorization:Enabled` remains `false`. No migration, account edit, permission change or feature activation has been applied to the real HRMS database. Code publication does not authorize database migration or activation.

## Approved direction

- Module and role definitions remain global.
- Company membership controls only company-scoped functions.
- Separate explicit platform memberships control global functions. No administrative role-code bypass or automatic all-company access.
- Company administrators cannot modify platform permission rows or global role definitions through company membership operations.
- HRMS migrations and GitHub pushes require separate approval.

## Actual database findings (read-only)

- 13 existing user-role assignments were found.
- 9 assignments have linked employees/home companies.
- 4 assignments belong to inactive, soft-deleted accounts without employee/home-company links: user IDs 3, 4, 5 and 6. These accounts must not be reactivated, assigned invented employee records, or guessed into a home company.
- Additional company grants exist for active accounts and for archived accounts. Grant dates and target-company timezones must be respected when preparing candidate assignments.
- For active staff, candidate home-company mappings are: user 1 to HQ; user 2 to OI; users 41, 42, 226, 312, 313 and 314 to HQ. User 226 has two existing role assignments, explaining the nine assignment rows.
- Additional-company candidates for active staff are user 1 to OI and TST, user 2 to HQ, and user 226 to TSS. These are migration candidates, not new approved grants; compare effective permissions and retain original validity limits before applying anything.
- Global setup modules contain both valid company_id=NULL permission rows and dormant company-specific rows. The latter currently do not apply to SYSTEM modules. Converting scopes must not silently activate these legacy rows.

## Proposed responsibility matrix

| Function | Control scope |
| --- | --- |
| Module catalogue and global role definitions | Explicit platform membership plus global saved permission |
| Platform memberships/global permission administration | Separately guarded platform administration |
| Company Access Right Setup | Active-company membership plus active-company permission |
| Company user-group assignments | Active-company membership plus active-company permission |
| Company Access Setup | Current-company home employees; target grant/revoke requires current authorization to target company and appropriate capability |
| Global system parameters and Email Templates | Explicit platform membership plus their own global saved permission |
| Company parameter overrides | Active-company permission; inherit global defaults unless explicitly overridden |

No scope grants access merely because a role is named System Developer or Super Admin. Existing company choices continue to require home-company eligibility or a valid explicit grant.

## Approved schema decision

The original prompt requested user_roles.company_id NOT NULL after backfill, but four existing memberships have no safe home-company mapping. The user approved this alternative to preserve those historical records:

1. Preserve existing user_roles intact as the legacy source during rollout.
2. Add company-scoped membership storage with mandatory company_id and unique (user_id, role_id, company_id).
3. Add separate explicit platform-membership storage.
4. Preview and backfill eligible rows into the appropriate new scope only; archived unresolved memberships remain preserved and confer no new access.
5. Activate the new readers/writers only after approved migration and validation. All post-cutover membership writes use the scoped stores; legacy data is not a fallback authorization path.

This deliberately avoids altering user_roles in place. The new tables are `user_company_roles` and `user_platform_roles`; both retain legacy-assignment provenance, and home-company membership IDs are preserved. After migration, a database trigger makes the legacy `user_roles` store read-only. Re-running the migration checks its durable V1 ledger and does not reseed revoked assignments.

## Migration and bootstrap safety requirements

- Record exact before/after effective access per user, company and module; include named actions.
- Preserve assignment IDs/provenance, validity periods and primary-role meaning. Do not extend expired access or resurrect dormant grants.
- Retain valid global grants under platform scope. Company administrators cannot create platform assignments.
- New-company Start empty receives only explicitly defined creator setup permissions, not unrestricted business or platform permissions.
- Copy requires explicit authority over the source permission configuration, not merely company entry. Never copy global grants, other employees, other users' company access or unrelated memberships.
- Parameter split preserves inheritance and does not promote company-only grants to global password-setting authority.
- Last-administrator checks cover usable eligible individuals, company-entry rights and concurrent changes, not just group counts.
- Migrations are manually gated and transactional, with verification scripts and a pre-deployment backup requirement; no startup migration.

## Implemented behavior and file map

| Area | Main files and behavior |
| --- | --- |
| Membership storage | `Data/CompanyAuthorizationMapping.cs`, `Models/PlatformUserRole.cs`, `Models/UserRole.cs`: feature-specific EF mapping/model cache; company filters apply to existing membership readers, including recruitment/approvals; cross-company membership writes rejected. Disabled mode retains the original schema. |
| Authorization | `NavigationPermissionService`, `CompanyBrowseAccess`, `CompanyRoleClaims`, authentication/login/company-switch/context guard: explicit platform/company roles, validity and eligibility checks; no role-name bypass; refreshed selected-company display role. Caching is disabled in the new mode to avoid cross-worker revocation lag. |
| Permission editors | `AccessRightSetupService` and its Razor page: separate platform and company modes; isolated permission and named-action rows; no global route alias authorizing a company page. |
| Membership editors | `UserAccessGroupService`, `UserGroupSetupService`, `CompanyMembershipQueries`: home and valid additional-company users shown distinctly; company writes do not assign platform groups. Global group-definition changes remain explicitly global. |
| Platform memberships | `PlatformMembershipService`, `Pages/Dashboard/PlatformMemberships.*`: existing-account assignments only, constrained to global rights/actions held by the actor; no company entry granted. |
| Lockout safety | `ScopedAdministrationSafety`, `AdminLockoutGuard`, `ModuleSetupLifecycle`: shared transaction-owned SQL application lock, usable-administrator checks, protected recovery routes and role/account/company-deactivation checks. |
| Company access | `CompanyAccessSetup.cshtml.cs`: home-company accounts only, target-company grant/revoke authority checked server-side, date/default rules preserved. |
| New companies | `CompanyAccessInitialization`, `Company.*`: required empty/copy choice; transactionally create company, creator entry, and minimal company-setup group. Copy requires source configuration authority, copies company rights/actions and creator memberships only; never other users, employee records or platform grants. |
| Parameters | `SystemParameterSetup.*`: distinct global/company permissions; global credential setting additionally requires named action `parameters.default-password`. Company overrides retain live inheritance from global values. |
| Login-account administration | `AccountAdministrationService`: explicit Employee List named action `accounts.manage` replaces the retired system-account shortcut. Migration registers the action but grants it to nobody automatically; deployment must approve appropriate company grants separately. Existing group-assignment subset checks still apply. |
| Deployment | `Options/CompanyAuthorizationOptions.cs`, `CompanyAuthorizationReadiness`, `Program.cs`, `appsettings.json`: disabled by default; read-only startup prerequisite checks when enabled; no automatic migration; legacy demo-account seeding blocked after cutover. |
| Database | `Database/135_CompanyScopedAuthorization.sql`, `136_VerifyCompanyScopedAuthorization.sql`: manually gated transactional migration, legacy snapshot/ledger/write protection, verification. |
| Tests | `CompanyScopedAuthorizationTests.cs`, `CompanyScopedAuthorizationHttpTests.cs`, `tests/ui/company-authorization.logic.cjs`. |

Existing audit writers/tables and UI conventions are reused. No duplicate login accounts, employees, salary records, audit stores or emergency-access system were introduced. Email Templates remain global and the recipient-company rendering path is unchanged. Leave/Payroll business code and KPI implementation are untouched.

## Migration semantics to review before approval

- Active nondeleted accounts with safe employee/home-company mappings receive home-company memberships. Additional-company memberships are copied only where an existing explicit company-entry grant intersects the legacy membership dates; expiry is never extended. Inactive/archived unresolved assignments remain legacy-only.
- Existing effective NULL-scoped SYSTEM permissions are retained for explicit platform assignments. Company administration receives new module IDs; dormant company rows on old SYSTEM modules remain inert instead of becoming new grants.
- Existing global Access Right Setup and User Access Group module identities become Platform Access Rights and Platform Memberships. New company versions use separate identities and routes. Old combined parameters/company-access entries are retired, not deleted.
- `parameters.default-password` preserves the historical credential-management capability only from existing global parameter View/Edit grants for the historical administrator groups. Runtime authorization checks the explicit action, not the group name.
- `accounts.manage` is a new explicit capability and is **not automatically assigned**. Ordinary Employee List Edit does not grant account control. An authorized company permission administrator must explicitly grant it as part of an approved rollout.
- Start empty creates only the creator's setup capability. It does not give employee, asset, recruitment or payroll access. Copy does not copy every administrator in a source company.
- New companies inherit global parameter defaults rather than receiving frozen copies, preserving later global updates until an explicit company override exists.

## Deployment — separate approval still required

1. Review a fresh HRMS backup and confirm it can be restored. Repeat the read-only mapping preview against the current database; the findings above are a point-in-time snapshot, not authority to guess new mappings.
2. Rehearse against an isolated restored database. Export and compare effective module and named-action permissions for each active user/company before and after, accepting only the reviewed setup-scope changes. Verify unresolved accounts remain unchanged and select at least two usable administrators per scope where possible.
3. Deploy the code with `CompanyAuthorization:Enabled=false`, then enter a maintenance window and stop all app/background instances. **Do not serve old or disabled-mode code after applying 135:** module routes change and the legacy membership store becomes read-only.
4. Only after explicit HRMS migration approval, connect to the verified target database, set the connection's session context `ApproveCompanyScopedAuthorization=1`, and execute 135 followed by 136. Scripts are not part of startup or `setup-database.sh`. Keep verification output and the deployment permission snapshot under restricted access.
5. Validate administrator/company entry and reviewed permission comparisons, including named actions. Separately approve required `accounts.manage` grants; do not infer them from a job title or group name.
6. After explicit activation approval, set `CompanyAuthorization:Enabled=true` in the deployed environment and restart all instances. The startup readiness check rejects missing scoped tables or an incomplete migration marker. Sign out/in and test company switching, both permission editors, memberships, parameter modes, login-account administration and an existing approval workflow.
7. Monitor denied operations, login failures, authorization latency and audit entries. Retain the backup and legacy ledger. GitHub push remains a separate user-approved action.

**Rollback is not simply turning the flag off.** Legacy membership data becomes stale after scoped writes and module metadata changes during migration. Stop all instances and restore the matching pre-cutover database/code backup, or obtain approval for a reviewed reverse/reconciliation migration. Do not drop scoped tables or rewrite historical audit entries as a shortcut.

## Security and operational limits

- This is not a full HRMS security certification or a production deployment. Production-sized data, load, multi-instance behavior and real HRMS before/after effective-access comparisons still need staging verification.
- Administrator checks preserve currently usable access and serialize supported administration writes. They do not bypass password lockout, prevent all administrators naturally expiring later, or stop a SQL server owner/direct writer from bypassing application services. Monitor expiry and maintain multiple independent administrators.
- New-mode permission reads are uncached for revocation consistency; assess query latency with realistic data before enabling. Additional-company eligibility uses the company's local date; background readers without a validated company context fail closed.
- The platform membership list displays at most 100 searchable matches; full pagination is not implemented.
- Existing audit functionality is retained, not replaced with a tamper-proof external ledger. SQL operator permissions, backup protection and audit retention remain deployment responsibilities.
- The existing global default-new-user password provider initializes/migrates its setting on page read. A denied credential POST must leave that initialized setting unchanged; the HTTP regression checks the entire persisted row. Credentials remain masked and are not included in the new audit metadata.
- Existing dependency/build warnings, including PKCS package advisories, are outside this authorization change and must be addressed separately before claiming the whole system is secure.

## Verification results

Completed 27 October 2026:

| Check | Result |
| --- | --- |
| Application and test project build | Passed, 0 errors; 45 existing dependency/compiler warnings in the final build. No package versions were changed. |
| New SQL/service/real-Razor authorization suite | **20 passed, 0 failed**. Includes migration gating/idempotency/legacy write protection, company isolation, platform membership authorization/escalation/audit, last company/platform administrator protection, concurrent removals, new-company empty/copy/rollback/date boundaries, guest/home visibility, target-company grant/revoke denial, split parameter and credential action checks, login-account named capability, disabled/locked stale identities, direct-page scope checks and CSRF. |
| Selected existing workflow regressions | **171 passed, 1 failed, 172 total**. Login/session, account/employee links, employee-login creation, company browsing, module lifecycle, sensitive/menu access, recruitment approvals, leave/payroll merge and asset clearance regressions were included. |
| Baseline reproduction | The failing `JobOfferApprovalWorkflowTests.PreHireValidation_EnforcesMandatoryFieldsAndFormats` also fails at the same assertion on untouched baseline `7828c66`, built in a separate temporary source snapshot. Its source/validation behavior was not changed as part of this work. |
| New authorization UI checks | **7 passed, 0 failed**. |
| Full available UI logic checks | **170 passed, 4 failed, 174 total**. Untouched baseline has **163 passed, the same 4 failed, 167 total**. Existing failures: company-browse selector assertion, dashboard back-to-top markup assertion, header-panels markup assertion, module-audit navigation expectation. |
| Visual checks | Actual compiled Razor pages opened using a fictional loopback test identity. Platform Memberships inspected at desktop and 390px width; form spacing corrected using existing company-card styles, mobile form fits without page-level horizontal overflow (table scroll remains internal). Company parameter scope, platform permission editor, and new-company empty/copy controls inspected. Company creation controls also verified at 390px. No permissions were saved through the browser. |
| Repository checks | `git diff --check` passed. Verification was performed against local changes on baseline `7828c66`, before the separately approved code publication. |

All SQL test migrations targeted disposable `HRMS_Tests_<GUID>` databases, never the real HRMS database. HTTP/browser verification used fictional identities and loopback-only fixture endpoints defined only in the test project. An isolated .NET configuration-watcher loop interrupted an intermediate run; final test runs disabled configuration reload (`DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE=false`). The new HTTP fixture also supplies the no-reload host argument explicitly. No application configuration-watching behavior was disabled.

Six abandoned, explicitly identified disposable fixture databases from the interrupted runs were removed after confirming they had no active connections. Their synthetic test data was intentionally discarded, not backed up. Successful fixtures drop their own databases. Real HRMS data was not modified or deleted.

These are targeted regression results, not a claim that every HRMS feature or security property is verified. Production migration/activation and realistic staging permission comparisons remain pending separate approval.
