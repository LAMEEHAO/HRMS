# Part B stage 1: Part A fixes, system accounts, Employee Profile removal

No commits were made. 033/034 were **not** run. No script was run against the shared database. The only database access was read-only SELECTs for diagnosis, plus LifecycleCheck and the loopback HTTP checks, whose writes all stay in rolled-back transactions. Afterwards no `RB_*` modules or roles remained, user_roles was still 10 and linked users still 2.

## Root cause: SD/SA "cannot edit" in User Group Setup / User Access Group Setup

What I checked in the shared DB:

- `system.developer@hrms.local` (user 3) and `super.admin@hrms.local` (user 4) have **no employee_id**.
- Both hold full SYSTEM-scope rows on USER_GROUP_SETUP / USER_ACCESS_GROUP_SETUP / ACCESS_RIGHT_SETUP.
- Page-level `CanEdit` was therefore already true for both on those pages. The page checks were not the cause, and neither was an employee_id requirement on the actor.

The actual causes:

1. **The accounts cannot be targets of either page.** `UserAccessGroupService.GetUsersAsync/GetUserAsync/SetUserGroupsAsync` and `UserGroupSetupService` members/candidates/`AddMembersAsync`/`RemoveMemberAsync` only include users with `EmployeeId` linked to an employee in the session company. System accounts are filtered out by design, so nobody can view or change their group membership. Their access could never be configured through the UI.
2. **Their rights came only from `role_module_permissions`.** SYSTEM_DEVELOPER's `Navigation:BypassRoleCodes` bypass is visibility-only (`rights.TryAdd(module, new Rights())`). SD saw every page, but rows decided Create/Edit. SD rows are VIEW on business modules from 008. In OI, SD has view rows on 74 of 115 active modules and write rows on 15. SUPER_ADMIN currently has full rows, but only because seed scripts wrote them. Any new module or company needs new rows.

Fix: rights for system accounts are now derived centrally from the module table (below), not from configuration. The accounts stay hidden from both lists.

## What the Employee Profile pages were

`EMP_PROFILE` (GROUP, id 13) has the PAGEs EMPLOYMENT_INFORMATION (49), PERSONAL_INFORMATION (50), CONTACT_INFORMATION (45), EMERGENCY_CONTACTS (48), BANK_INFORMATION (44), STATUTORY_INFORMATION (51), DEPENDANTS (46) and DOCUMENTS (47). All of them rendered the generic `Pages/Dashboard/Module.cshtml` placeholder ("This page is ready for the next HRMS implementation phase"). There were no forms and no edit functionality, so nothing had to be preserved; view-only details are used.

SA's catalog item `employee-profile` was a catalog-only placeholder with no DB module. SELF_SERVICE/`my-*` (My Profile, with real forms in MyProfile.cshtml) and MY_TEAM/`team-*` are **different modules** and were not touched.

## Summary per work item

### 1. Part A review findings 1-4 (+5, +6 tests)

- **Duplicate ack tied to identity.**
  - The service raises a new `DuplicateIdentityException` (it derives from `EmployeeRuleException`, which was unsealed) carrying an opaque token. The token is `PersonalDataProtector.DuplicateAcknowledgementToken`: a time-limited (2 h) data-protection payload of the blind index, with the company id in its purpose.
  - The service accepts the acknowledgement only when `AcknowledgeDuplicate` is ticked **and** the token matches the current identity's blind index (fixed-time compare).
  - On a duplicate error the page issues a fresh token and unticks the box.
  - On any other failure the page keeps the tick and token only if `IsAcknowledgementForIdentity(token, postedIdentity)`; otherwise it clears both.
  - JS clears the tick and token and hides the warning when the identity input changes.
  - The token-rejection path now also keeps a valid acknowledgement.
- **Token cache bounded.** One cache entry per user holds at most 5 live tokens (newest win, 2 h). Consuming a token removes it under the lock, so double-submit is still rejected.
- **HttpChecks.** `AddEmployeeChecks` now uses `AddEmployeeAccessService.ResolveAsync` for "allowed".
- **Fallback catalog.** HR_MANAGER's catalog Add Employee entry was removed. It was only used when the group has no rows, and then the link always ended in 403. System accounts always get the DB menu now (`HasAnyGrant` is true), so their catalog entries are never the source of a link.
- **Late-failure assertion.** It now compares counts of employees, profiles, contacts, assignment, salary, statutory, bank, emergency, dependants, education and history.
- **Access-rule tests.** Added (see Verification).

### 2. System accounts (SYSTEM_DEVELOPER, SUPER_ADMIN)

- **Configuration.** New setting `Navigation:SystemAccountRoleCodes`, default `["SYSTEM_DEVELOPER","SUPER_ADMIN"]` via `EffectiveSystemAccountRoleCodes`, since the binder appends to arrays. It was added to appsettings.json. `BypassRoleCodes` is kept as a visibility-only guard for other roles.
- **`NavigationPermissionService`:**
  - `ResolveMembershipAsync` returns role ids plus `IsSystemAccount`.
  - A system-account snapshot grants `Rights.Full()` on every active module. `BuildAccess` still ANDs with `supports_*` and `is_sensitive`.
  - `HasAnyGrant` is true for these snapshots, and they use a separate cache key `…:system-account`.
  - SELF/TEAM modules are still removed for accounts without employee_id.
  - `ModuleAccess` gained `DataScope` and `IsSystemAccount` (both optional, defaulted).
  - New `IsSystemAccountAsync` (fails closed), `IsSystemRoleCode` and `SystemRoleCodes`.
  - Ordinary groups are unchanged: no escalation, and a test proves it.
- **`AddEmployeeAccessService`** only depends on navigation now. A system account is allowed (even if the module row is missing); otherwise it needs Create + View sensitive on a non-SELF/TEAM module. This is the same behaviour as before.
- **`SystemAccountGuard`** (new, scoped) protects the system-account groups:
  - `UserAccessGroupService.SetUserGroupsAsync` rejects non-system actors who assign or remove an SD/SA group, or who edit a person holding one. `GetUserAsync` marks those groups `IsLocked` and the person `IsProtectedAccount`.
  - `UserGroupSetupService` rejects non-system actors on Create (with an SD/SA code), Update, SetActive, Delete, AddMembers and RemoveMember for SD/SA groups. It also skips or rejects target users who hold one.
  - In the views, Edit/Members/Deactivate/Delete are hidden for locked groups, checkboxes are disabled and explanatory notes are shown.
  - This matters because HR_MANAGER has FULL rows on both setup pages in the shared DB. Before this change HR_MANAGER could add anyone, including themselves, to SUPER_ADMIN.
- **Lists unchanged.** The employee-linked, current-company filtering in both setup services is untouched. A test confirms unlinked accounts stay out of User Access Group Setup.
- **Other flows.** CompanyContextGuardMiddleware, ChooseCompany and Login are untouched; the snapshot still requires the company claim.

### 3. Employee Profile removed; full details in Employee List

- **Catalog.** HR_MANAGER's "Employee Profile" section and SA's `employee-profile` item were removed. `RetiredModuleSlugs.EmployeeProfile` lists the old slugs.
- **Old URLs.** `/Dashboard/{role}/module/<old slug>` redirects to Employee List. `DatabaseNavigationAccessMiddleware` guards those slugs with `employee-list` access, so they work even after the modules are deactivated.
- **`033_RemoveEmployeeProfileSection.sql`:**
  - Uses SET XACT_ABORT ON and a transaction.
  - Sets `is_active=0` only for EMP_PROFILE and its 8 PAGE children, matched by code and type under that group, and only where active.
  - No deletes; permission rows are kept. Throws 55300.
  - Not version-gated, because rerunning 005 re-activates seeded modules.
- **`034_VerifyRemoveEmployeeProfileSection.sql`:** throws 55301-55304 if a row is missing, the group or a page is still active, or Employee List is inactive. It reports the kept permission rows.
- **Registration.** Both scripts are registered in Tools/DatabaseSetup (033 after 031, 034 after 032) and in scripts/setup-database.sh. 007/010/018/022/032 do not check `is_active` for these modules (reviewed).
- **Details view.** `mode=details` now renders full-width cards above the list: Employment (with supervisor and salary history), Assignment history, **Login account** (Part B spot), Personal, Contact, Emergency contacts, Bank, Statutory, Dependants, Documents (metadata only), Education, Previous employment, and Still missing. There are section links and responsive CSS reusing the `my-profile-*` and `company-*` styles.
- **Gating.**
  - Profile cards need non-team scope; team scope still shows only employment and assignment history.
  - Identity, bank, statutory, dependant IC, salary, education and previous employment also need employee-list CanViewSensitive.
  - No reveal pattern exists in the codebase, so values are never decrypted. Identity and statutory show "•••• Protected record on file"; bank shows ••••last4.
  - Nothing is logged. All reads are filtered by the session company.
- **Edit flow** (side panel + POST) is unchanged.
- **Part B hook.** `EmployeeListModel.LoginAccount` / `LoadLoginAccountAsync` plus the `PART B: Login account card` marker in EmployeeList.cshtml. It currently shows email, active state and last sign-in.

## Verification

| Command | Result |
| --- | --- |
| `dotnet build HRMS.Login.csproj --no-incremental -p:UseSharedCompilation=false` | exit 0, 0 warnings, 0 errors (Razor views compiled) |
| `dotnet build Tools/LifecycleCheck/LifecycleCheck.csproj --no-incremental …` | exit 0, 0 warnings, 0 errors |
| `dotnet build Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj --no-incremental …` | exit 0, 0 warnings, 0 errors |
| `node --check wwwroot/js/add-employee.js` | exit 0 |
| `dotnet run --project Tools/LifecycleCheck/LifecycleCheck.csproj --no-build -- "c:\Users\user\Documents\work\HQHRMS-fukit"` | **exit 0. 96 PASS, 0 SKIP, ending "All integration checks passed."** (was 72) |
| HTTP checks against a local `dotnet run` on http://localhost:7248 (same shared DB, root passed as `C:\…`) | **exit 0, 247 PASS** |

New or changed LifecycleCheck lines (all PASS):

- failed add employee leaves no partial rows (employee, profile, contact, assignment, salary, statutory, bank, emergency, dependant, education, history)
- duplicate identity requires acknowledgement and issues an opaque token
- duplicate acknowledgement without its identity token rejected
- duplicate token without the ticked acknowledgement rejected
- acknowledgement for identity X rejected for identity Y (fresh warning issued)
- acknowledgement token bound to its identity and tamper-evident
- system-account groups default to System Developer and Super Admin
- normal group gains no access to a module without permission rows
- normal group with a view-only row stays view-only (no escalation)
- Super Admin role claim without a current Super Admin membership grants nothing extra
- system-account membership gets every supported right on a module with no permission rows
- system account sees an unconfigured module in the sidebar
- system account without an employee link still gets no SELF/TEAM pages
- add employee: system account by membership allowed
- removing the Super Admin membership ends system-account access immediately
- non-system account cannot assign the Super Admin group (User Access Group Setup)
- non-system account cannot add members to the Super Admin group (User Group Setup)
- non-system account cannot edit or deactivate the Super Admin group
- non-system account cannot change a system account's groups
- system groups and system accounts are shown locked to non-system accounts
- non-system account cannot remove a system account from a group
- accounts without an employee link remain hidden from User Access Group Setup
- add employee: ordinary group without rights denied
- add employee: create without view sensitive denied
- add employee: create + view sensitive allowed for an ordinary group
- retired Employee Profile slugs exclude My Profile, My Team and Employee List

New HTTP check lines cover:

- retired-slug redirects (employment-information, bank-information, documents) for SA, SD and HR in both companies;
- details rendering every profile card;
- user-group-setup with the SA group selected, and user-access-group-setup with a person selected.

Not verified: browser and visual rendering, the system-account positive path of the setup-page POSTs (the services open their own transaction, which cannot nest inside the test's outer one), and the production (non-savepoint) transaction branch. 033/034 were not executed. The bounded token cache has no automated test because the logic is private to the page; I reviewed it by reading.

## Deviations

- **Role claim counts only through the no-membership fallback.** If the user has valid memberships, only those decide system-account status. A Super Admin claim left in a cookie after the membership was removed no longer grants anything. This is safer than "claim OR membership" and is tested; AddEmployeeAccessService follows the same rule.
- **Details layout.** Details mode is now a full-width card section above the list instead of the narrow side panel. Edit mode keeps the side panel.
- **Team scope.** Team scope shows no new profile cards. Only employment and assignment history appear, as before; this is a conservative reading of "as today".
- **HttpChecks diagnostics.** The "menu lost its destination" error now includes status and location. HTTP checks need the root path with the same drive-letter case as the running app (documented).
- **System accounts with an employee link** (for example alice.tan, user 1, SA plus employee 1) now also get every SELF/TEAM module, such as My Profile and My Team.

## Open questions

1. **`EMPLOYEE_LIST.is_sensitive = 0` in the shared DB.** No one can hold View sensitive on Employee List, system accounts included, so the sensitive cards (and Part A's Still missing list) are hidden for everyone. The HTTP check confirms "sensitive cards hidden" for SA, SD and HR. Fix options: mark Employee List as sensitive in Module Setup (system accounts then see the cards at once; grant View sensitive to HR in Access Right Setup), or a follow-up script. I did not change it because 033 must not touch other modules.
2. Theme (`[Authorize(Roles="SYSTEM_DEVELOPER")]`) is not a module and remains SD-only. Should SA get it too?
3. Non-system users with Access Right Setup edit rights can still change SD/SA permission rows, which are now ignored. They can also Copy From SA into another group; that already behaved this way and is not new escalation, since such a user can grant anything anyway. Should Access Right Setup also lock system groups?
4. When `Navigation:DatabaseDriven=false`, pages use their hard-coded role checks. The system-account rule applies through NavigationPermissionService and AddEmployeeAccessService only.

## Files changed / created

Created:

- `Database/033_RemoveEmployeeProfileSection.sql`
- `Database/034_VerifyRemoveEmployeeProfileSection.sql`
- `Services/SystemAccountGuard.cs`
- `.agents/tasks/partB-stage1-report.md`

Modified:

- `appsettings.json`
- `Options/NavigationOptions.cs`
- `Program.cs`
- `Services/NavigationPermissionService.cs`
- `Services/AddEmployeeAccessService.cs`
- `Services/UserAccessGroupService.cs`
- `Services/UserGroupSetupService.cs`
- `Services/AccessRightSetupModels.cs`
- `Services/DashboardNavigation.cs`
- `Services/DatabaseNavigationAccessMiddleware.cs`
- `Services/EmployeeLifecycleService.cs` (unsealed `EmployeeRuleException` only)
- `Services/EmployeeCreationService.cs`
- `Services/EmployeeCreationInput.cs`
- `Services/PersonalDataProtector.cs`
- `Pages/Dashboard/AddEmployee.cshtml`
- `Pages/Dashboard/AddEmployee.cshtml.cs`
- `Pages/Dashboard/EmployeeList.cshtml`
- `Pages/Dashboard/EmployeeList.cshtml.cs`
- `Pages/Dashboard/Module.cshtml.cs`
- `Pages/Dashboard/UserGroupSetup.cshtml`
- `Pages/Dashboard/UserGroupSetup.cshtml.cs`
- `Pages/Dashboard/UserAccessGroupSetup.cshtml`
- `wwwroot/js/add-employee.js`
- `wwwroot/css/dashboard.css`
- `Tools/LifecycleCheck/Program.cs`
- `Tools/LifecycleCheck/HttpChecks.cs`
- `Tools/DatabaseSetup/Program.cs`
- `scripts/setup-database.sh`
- `docs/employee-lifecycle-and-recruitment.md`

Not touched: RecruitmentService/ConvertAsync, Recruitment and Onboarding pages, ForgotPassword, ResetPassword, Login, AuthenticationService, CompanyContextGuardMiddleware.
