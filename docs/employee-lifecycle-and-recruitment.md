# Employee lifecycle and recruitment update

Branch: `Main_New_UI`. Database: the existing `HRMS` connection configured in user secrets or the environment. No second employee, user, company or recruitment master was created.

## Implemented scope

- Continues the earlier custom-role and system-account cleanup work (Phase 0).
- Employee numbers come from `dbo.sp_next_hrms_business_number`. Position determines department and grade. Employment status controls the active flag.
- Assignment changes validate company relationships and reporting lines, close the previous assignment, open the replacement and audit the change in one transaction. Ordinary employee edits record non-assignment changes separately.
- My Team includes the complete downline. Occupied HR setup records cannot be deactivated or have their organisation relationships changed. Headcount excess produces a warning, not a hard block.
- Notice, final exit, successor handling and reactivation use dedicated actions. Final exit disables linked logins. Reactivation deliberately leaves login re-enablement to account administration.
- Probation end dates and the confirmation-due directory filter are available.
- Company-scoped vacancy, applicant, interview, offer and onboarding pages reuse the existing permissions and layout.
- Accepted offers can be converted once through the shared Add Employee workflow. Conversion creates the employee, login, initial assignment and salary history, copies personal/statutory/background data, and creates onboarding tasks and an encrypted welcome-email outbox entry in one transaction. The welcome message contains a password-setup link, never the default password.
- Applications include structured Malaysian personal/address/statutory fields, education, employment history, referees and consent. Bank details, emergency contacts and dependants are collected at onboarding.
- New writes use transactions, concurrency checks and the existing audit writer. Applicant child changes use their versioned parent as the aggregate concurrency boundary; onboarding also checks the employee version.

The review's optional Phase 5 (approval for My Profile bank/identity changes) is not included. Leave, payroll, appraisal and a login-flow redesign are not part of this update (Part B adds only the forced first-sign-in password change).

## Add Employee (Part A)

For the October 2026 recruitment expansion, current setup instructions and acceptance checks, see [Recruitment deployment and acceptance](recruitment-deployment-and-acceptance.md). That document supersedes historical recruitment limitations below. Initial applications collect contact/background/CV only; identity and statutory details are collected after offer acceptance.

Route: `/Dashboard/{role}/add-employee` (module slug `add-employee`). Sidebar: **Employee Management → New Employee → Add Employee**. The sidebar link `/Dashboard/{role}/module/add-employee` redirects to the page, which performs its own access check.

One scrolling page with jump links. Cards in order: Employment, Personal, Contact, Statutory, Bank, Emergency contacts, Family & background (Dependants, Education, Previous employment).

- **Required to save:** the Employment block (full name, branch, position, superior when the company already has a leader, date of joining, employment type, status with its date, monthly basic salary), NRIC / passport number, date of birth and mobile number.
- **Server-derived values:** the employee number is generated on save and never posted. Department and job grade come from the position and are re-derived on the server. The company is always the signed-in company; every posted id (branch, position, superior, reference values) is validated against it.
- **Status:** Probation (probation end date on or after joining) or Confirmed (confirmation date between joining and today). Salary must be greater than zero, at most two decimals, in the company's default currency.
- **Encryption:** identity, statutory, bank account and dependant IC/passport numbers are encrypted. The identity also gets a blind index; the bank keeps only the last 4 digits in clear. The audit entry holds ids, the employee number, counts and flags only.
- **Duplicate identity:** if the identity matches an existing employee (possible rehire), the page shows a warning and an acknowledgement checkbox. Saving continues only once it is ticked.
- **Headcount:** going above a position's limit shows a warning after saving. It never blocks.
- **Optional sections:** a statutory row is saved only when a value is entered. Bank details are all three fields or none. An emergency contact with a name needs a phone number; exactly one contact is primary (the first by default). Dependants, education and previous employment allow up to 30 rows each.
- **One transaction:** employee, assignment, salary, personal, contact, statutory, bank, emergency contacts, dependants, education, previous employment and audit are written together. If anything fails, nothing is saved.
- **Login account:** optional, ticked by default. See "Add Employee (Part B)" below.
- **Double submit:** the submit button is disabled while saving, and the server accepts each form's one-time submission token once (in-memory cache, 2-hour expiry). The cache is per process: with several app instances behind a load balancer without sticky sessions, the token check only protects requests that reach the same instance.

After saving, the page opens the new employee's details in Employee List with "*name* was added as *number*." When the user has no Employee List access, the message is shown on Add Employee instead.

### Access

Access is decided by Access Right Setup and user groups (`role_module_permissions`). A user needs **Create** and **View sensitive** on `add-employee`; this is checked on the server on both GET and POST. The module's data scope must be company-wide.

System accounts (see **System accounts** below) can always use Add Employee, even when the module row is missing or inactive.

A duplicate identity must be acknowledged for that exact identity. The warning comes with an opaque, two-hour token tied to the identity's blind index and the company. The server accepts the tick only when the token matches the identity being saved. Changing the NRIC/passport number clears the tick (in the browser, and on the server after any other validation error), so a different matching identity always gets its own warning. The one-time submission token is kept in a single bounded cache entry per user (at most 5 live tokens), so reloading the page cannot grow memory and double-submit is still rejected.

## System accounts

A signed-in user is a **system account** when they have a currently valid membership in one of `Navigation:SystemAccountRoleCodes` (default `SYSTEM_DEVELOPER`, `SUPER_ADMIN`; `appsettings.json`). The role claim in the sign-in cookie never counts. When a user has no valid membership rows at all, the menu still falls back to the claimed group so a data gap does not lock them out, but only for ordinary groups: a claimed System Developer or Super Admin group resolves to nothing (no system-account status, no group id, no `BypassRoleCodes` visibility, and an empty sidebar). Removing or expiring someone's last Super Admin or System Developer membership therefore takes effect on their next request, even though their cookie still says SUPER_ADMIN. The result is computed once per request (`HttpContext.Items`).

A system account sees every active module, in every company workspace they can enter, and gets every right each module supports (Create/Edit/Delete/Approve/Export from `supports_*`, View sensitive from `is_sensitive`). Saved `role_module_permissions` rows are not needed and are not read for them. This is implemented once in `NavigationPermissionService`, so the sidebar, the route guard and every page's Create/Edit checks agree. System-account menus use their own cache key. Accounts without an employee link still get no SELF/TEAM pages. Ordinary user groups are unchanged: they get exactly the rights in their permission rows. `Navigation:BypassRoleCodes` remains a visibility-only guard for any other role listed there.

**Why SD/SA could not "edit" before:** both are platform accounts with no employee link. User Group Setup and User Access Group Setup list only employee-linked users of the current company, so these accounts never appear there, by design. That meant nobody could configure their access. SYSTEM_DEVELOPER's global bypass was visibility-only, so it saw every page but most business pages were view-only (in OI it had view rows on 74 of 115 modules and write rows on 15). Their rights now come from the system-account rule instead of configuration. The accounts still do not appear in either list.

**Protection:** the System Developer and Super Admin groups now grant everything, so only a system account may edit, deactivate or delete those groups, assign or remove them, or change the groups of a person who already holds one. Everyone else sees them read-only in both setup pages, and the services reject such requests on the server.

### Employee List changes

The add form was removed from Employee List. The "+ Add employee" button now links to the new page and shows only to users who may use it. `?mode=add` redirects to Add Employee, and a save POST without an employee Id is rejected. Editing is unchanged. The Employee List Create right still governs accepted-offer conversion in Recruitment.

**View details** now shows the complete employee as full-width cards above the list: Employment (current assignment, status, dates, supervisor, salary history), Assignment history, Login account (Part B fills this card), Personal, Contact, Emergency contacts, Bank, Statutory, Dependants, Documents (metadata only), Education, Previous employment and the **Still missing** list. Team scope (My Team) still shows only employment and assignment history. Identity, bank, statutory, dependant IC, salary, education and previous employment also need **View sensitive on Employee List**. Sensitive numbers are never decrypted on this page: identity and statutory numbers show as "•••• Protected record on file" and bank accounts as •••• plus the stored last four digits.

> The shared database had `EMPLOYEE_LIST.is_sensitive = 0`, so no one (system accounts included) could hold View sensitive on Employee List and the sensitive cards stayed hidden. `Database/035_EmployeeListSensitive.sql` fixes this (see "Employee List sensitive cards" below). Until it runs, the cards stay hidden.

## Employee Profile section removed

The former **Employee Management → Employee Profile** pages (Employment Information, Personal Information, Contact Information, Emergency Contacts, Bank Information, Statutory Information, Dependants, Documents) were placeholders on the generic module page, with no forms. Their content is now in Employee List → View details. My Profile (SELF_SERVICE / `my-*`) and My Team (`team-*`) are separate modules and are unchanged.

- The built-in fallback menu no longer lists the section. Super Admin's `employee-profile` placeholder and HR Manager's fallback Add Employee link were also removed; that link always ended in 403 when the fallback menu was in use.
- Old links (`/Dashboard/{role}/module/employment-information`, …) redirect to Employee List. The route guard checks Employee List access for them.
- `Database/033_RemoveEmployeeProfileSection.sql` first deactivates `EMP_PROFILE` and its eight PAGE children. The final catalogue cleanup in `Database/045_RemoveRetiredModuleAccess.sql` preserves the strongest profile grant on Employee List, removes obsolete permission rows, and soft-deletes the retired module rows so they cannot remain in Access Right Setup.
- `Database/034_VerifyRemoveEmployeeProfileSection.sql` checks the historical rows are inactive (including after soft deletion) and that Employee List remains active.
- 007/010/018/022/032 do not depend on these modules being active.

**033/034 were NOT run against the shared database.** Back up first, then:

```bash
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --project-dir "$PWD" --script Database/033_RemoveEmployeeProfileSection.sql
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --project-dir "$PWD" --script Database/034_VerifyRemoveEmployeeProfileSection.sql
```

Until 033 runs, the old pages still show in database menus (they open Employee List).

### Database

- `Database/031_AddEmployeeModule.sql` adds the GROUP `EMPLOYEE_NEW_HIRE` ("New Employee", under `EMPLOYEE`, appended as its last child) and the PAGE `ADD_EMPLOYEE` (slug `add-employee`, Create + sensitive only). Both are `COMPANY` workspace and data scope.
- Default rights: HR_MANAGER and SUPER_ADMIN get View + Create + View sensitive for every active company and the global template, plus view rows on the two parent groups. They are applied once (version key `ADD_EMPLOYEE_PERMISSIONS_V1`) with insert-if-missing only, so existing or administrator-changed rows are never overwritten and revoked rights are not re-granted. No rows are written for SYSTEM_DEVELOPER.
- `Database/032_VerifyAddEmployeeModule.sql` checks the module rows and permission limits, then reports the seeded rights.

On another installation, back up the database first, then run `./scripts/setup-database.sh`, or run only these scripts:

```bash
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --project-dir "$PWD" --script Database/031_AddEmployeeModule.sql
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --project-dir "$PWD" --script Database/032_VerifyAddEmployeeModule.sql
```

031/032 have since been applied to the shared database. Sign out and back in after running them on another installation.

## Add Employee (Part B): login account, user group, forced password change

### Login account card

Add Employee has a **Login account** card after Family & background (jump link "Login account"):

- A login account is mandatory on the Add Employee page. The server forces the create flag even if a request is modified manually.
- **Login email** is typed by HR. Nothing is generated and no email is sent. It is trimmed, validated (`EmailAddressAttribute`, at most 320 characters) and stored lower-case. It must be unused by **every** `dbo.users` row, soft-deleted ones included, because `UX_users_email` is not filtered. The check is case-insensitive (the column uses the `_CI_` collation `SQL_Latin1_General_CP1_CI_AS`, so a plain equality seeks on `UX_users_email`) and runs inside the save transaction. A duplicate fails the whole save ("This login email is already used by another account."). A unique-index race on `UX_users_email` or `UX_users_employee` is mapped to the same kind of message.
- **User group:** exactly one, picked by HR (no default). It is saved as one `user_roles` row: primary, `valid_from` = today, no end date. If the join date is in the future, a non-blocking warning says "The login will work before the join date (dd MMM yyyy)." It shows on the form and after saving.
- **Password:** the Global default new-user password, never shown. The note on the card says the employee signs in with it and must change it at first sign-in.

The account is created in the same `EmployeeCreationService` transaction, after the employee and profile rows:

- `employee_id` = new employee, lower-case email, hash of the default (`IPasswordHasher<UserAccount>`);
- `must_change_password = 1`, `is_active = 1`, `failed_login_attempts = 0`, `password_changed_at = NULL`;
- `status_id` = the status used by the existing active accounts (same rule as `RoleDemoAccountSeeder`). There is no ACCOUNT_STATUS/USER_STATUS type, and the legacy `EMPLOYMENT_STATUS/ACTIVE` value was deactivated by 025.

**No `user_company_access` row** is written. `CompanyContextService` gives an employee-linked login its home company, so Login, `CompanyContextGuardMiddleware` and ChooseCompany work unchanged. A rollback test signs in such a user and resolves exactly its home company.

Any failure saves nothing: a duplicate email, a group the user may not give, or a missing or weak default password.

**Audit:** the existing "Employee" Create entry, plus a "UserAccount" Create entry with `{userId, employeeId, roleId, companyId, email, mustChangePassword: true}`. The email is included because the existing user-group audit entries already include it. The password and its hash never appear.

**Success message** (Employee List details): "*name* was added as *no*. A login was created for *email* in group *group*; they must change the password at first sign-in."

**Login account card in Employee List details** (non-team scope, read-only): login email, status, must change password, password changed, last sign-in, and the primary user group (same rule as sign-in).

The input shape (`EmployeeCreationInput.LoginAccount`: `CreateLogin`, `LoginEmail`, `UserGroupId`) can be reused by accepted-offer conversion later. `ConvertAsync` is unchanged.

### Default password configuration

Set or replace **Default New User Password** from **System Parameter Setup → Global defaults**. Only System Developer and Super Admin may manage it.

- It must meet the password rule (`Services/PasswordPolicy.cs`: at least 12 characters with uppercase, lowercase, number and symbol).
- It is stored as a one-way ASP.NET Identity password hash in the existing sensitive `dbo.system_settings` row. The hash is shared by every HRMS instance connected to the same database, while the readable password is never stored, returned to the browser, logged or included in audit payloads.
- It is Global-only and is used for new users in every company. Company overrides are not created.
- While it is missing or weak, Add Employee shows a warning and blocks the whole save: "Login accounts cannot be created: the onboarding default password is not configured or does not meet the password rule. Ask an administrator."
- Existing `Onboarding:DefaultPassword` configuration and decryptable legacy laptop-specific values are migrated into the shared hashed Global setting once for backward compatibility. An older value encrypted on another laptop must be replaced once because its original readable value cannot be recovered safely.

### Who may give which group (`Services/UserGroupGrantService.cs`)

- **Candidates:** active, non-deleted `dbo.roles`. The system-account groups (`Navigation:SystemAccountRoleCodes`, by default SYSTEM_DEVELOPER and SUPER_ADMIN) are excluded for everyone, system accounts included. An employee login must not become a system account. A posted SD/SA id is rejected on the server.
- **System account actor:** may give any remaining group.
- **Anyone else:** the rule compares the candidate group's rows one at a time.
  - Rows considered: every `role_module_permissions` row of the candidate with `can_view = 1` that applies in the session workspace. That means `company_id` = session company for COMPANY-scope modules, `company_id IS NULL` for SYSTEM-scope modules, active modules only.
  - For each row, the rule first works out what the row really grants. Each of Create, Edit, Delete, Approve, Export and View sensitive is ANDed with the module's `supports_*` / `is_sensitive` flags.
  - The actor must hold View plus each of those rights in their own effective access for that module.
  - A group with no applicable rows grants nothing and is grantable.
- **How this maps to `NavigationPermissionService`:** the actor's effective access comes from the new `GetEffectiveAccessByModuleIdAsync`. It is the same cached snapshot as the sidebar and the route guard, keyed by module id instead of slug, so it also covers GROUP modules and pages without a slug. That snapshot already:
  - unions all of the actor's valid memberships, applying the same row filter;
  - ANDs rights with the module flags;
  - removes SELF/TEAM modules for an actor without an employee link;
  - gives view-only visibility to `BypassRoleCodes`.

  The candidate side applies the same filter and AND, so both sides of the comparison are computed the same way.
- **Adjustment for GROUP modules:** GROUP modules have no slug.
  - If the actor holds a row on the group module, it is compared like any other module.
  - If not, a candidate row that grants only View on the group is accepted when the actor can view at least one active module below it. The sidebar shows a group as soon as one child is visible.
  - Any other right on such a group is rejected.
- **Consequences:**
  - An actor without an employee link (who is not a system account) cannot give groups that have SELF/TEAM rows, because their own snapshot has none.
  - Bypass-role actors can give view-only rows on any module.
- **Known limitation (session company only):** the comparison reads only the candidate group's rows for the session company (plus SYSTEM-scope template rows). `dbo.roles` is global, so the same group's rows in other companies are not compared. Today a new login reaches only its home company, so nothing escalates yet. If that employee is later given access to another company, they get the group's rights there, which the HR creator may never have held.
- **Not changed:** `UserAccessGroupService` behaviour. The navigation cache signal is not bumped: membership is read live per request, and a brand-new user has no cached menu.
- **Dropdown:** the Add Employee dropdown lists only grantable groups. The POST is re-checked with the same rule.

### Forced password change

- **Sign-in:** Login adds the claim `must_change_password=true` when the flag is set, and sends the browser straight to `/ChangePassword?returnUrl=<normal target>`. ForgotPassword and ResetPassword are unchanged.
- **`/ChangePassword`** (`Pages/ChangePassword.cshtml`, `[Authorize]`, not under /Dashboard, auth-page styling):
  - Fields are current, new and confirm, with anti-forgery.
  - The current password is verified with the hasher. Wrong attempts count toward `Authentication:MaximumFailedAttempts` and lock the account like sign-in does.
  - The new password must meet `PasswordPolicy` and differ from the current password and from the configured default.
  - On success: new hash, `must_change_password = 0`, `password_changed_at` = now, `updated_at/by`, and an audit entry `{userId}`.
  - The cookie is then re-issued without the flag. Every other claim (company, role, employee) and the lifetime are kept.
  - Finally it redirects to the requested local page or the role dashboard (the Login target).
- **`Services/MustChangePasswordMiddleware.cs`** is registered right after `UseAuthentication`, before `CompanyContextGuardMiddleware`, so company selection cannot bypass it.
  - While the database flag is set, every request except `/ChangePassword`, `/Logout` (GET/POST), `/Error` and static paths (`/css`, `/js`, `/lib`, `/images`, `/favicon.ico`, `/_framework`) is stopped.
  - A normal GET is redirected to `/ChangePassword`. A POST, AJAX or JSON request gets 403.
  - The flag is read from the database once per request, so a flag set by an administrator is honoured without the claim. A stale claim (after a change in another session) is removed from the cookie.
  - If the flag cannot be read, the gate fails closed and treats the account as must-change for that request.
  - `CompanyContextGuardMiddleware` lets `/ChangePassword` and `/Logout` through without forcing the company chooser, which would otherwise loop. It still signs out disabled accounts.

### Employee List sensitive cards (`035` / `036`)

- **`Database/035_EmployeeListSensitive.sql`** (idempotent):
  - Sets `modules.is_sensitive = 1` for EMPLOYEE_LIST when it is 0.
  - Once, gated by `hrms_setup_versions` key `EMPLOYEE_LIST_SENSITIVE_V1`, it sets `can_view_sensitive = 1` on existing EMPLOYEE_LIST rows of HR_MANAGER that have `can_view = 1`, in all companies and the global template.
  - The key is recorded only when the EMPLOYEE_LIST module exists and is sensitive and the HR_MANAGER group exists. Otherwise nothing is recorded, so a later run still grants. 036 then reports the grant as pending instead of failing with 55403.
  - It touches no other group or module and deletes nothing.
  - `005_ModuleSetup.sql` now seeds EMPLOYEE_LIST with `is_sensitive = 1`, so a rerun of 005 does not revert it.
- **`Database/036_VerifyEmployeeListSensitive.sql`:** read-only.
  - THROW 55401 if the module is missing, 55402 if it is not sensitive, 55403 if the version key is missing, 55404 if a right exceeds the module flags (the same invariant as 007/010), and 55405 for View sensitive without View.
  - It reports the EMPLOYEE_LIST rows.
- Both are registered in `Tools/DatabaseSetup` and `scripts/setup-database.sh`: setup after 033, verify after 034.
- The 007/010 invariants keep holding, because the rights only grow where the module now supports them.
- Neither script has been run against the shared database.

### Part B manual test checklist

1. In System Parameter Setup → Global defaults, set Default New User Password. Open Add Employee. The Login account card requires an email and group. Without the Global password, the whole save is refused and nothing is added.
2. Enter an email in mixed case plus a group and save. The Employee List details card shows the lower-case email, Active, "Must change password: Yes", "Password changed: Never", and the group.
3. Repeat with the same email in different case. You get "This login email is already used…" and no employee is added.
4. Set a future join date. The join-date warning appears on the form and after saving.
5. As HR (not a system account), the group dropdown hides System Developer, Super Admin and any group holding a right HR lacks. Posting such a group id (dev tools) is refused.
6. Sign in as the new employee with the Global default password. You land on Change password. Typing a dashboard URL, using the company chooser or posting a dashboard form all lead back to it (or 403). Sign out works.
7. On Change password, a weak password, a mismatch, the current password, the Global default password or a wrong current password are each refused inline.
8. A valid change lands on the dashboard. The flag clears, "Password changed" shows a time, and the next sign-in uses the new password.
9. After 035: system accounts see the sensitive cards in Employee List details, and so does HR Manager when they hold View sensitive.

## Database upgrade

The connected HRMS database has already had scripts 025, 027 and 029 applied and rerun successfully. Their matching verification scripts are 026, 028 and 030. Both setup entry points include these files.

For another installation, back up its database first, verify its connection points to the intended HRMS database, then run:

```bash
./scripts/setup-database.sh
dotnet build
dotnet run
```

Only two previously absent business tables were added: `employee_education` and `employee_employment_history`. All other changes extend existing tables or add indexes/reporting objects. Existing historical grade codes and positions are not silently renamed.

### Existing data that still needs an HR decision

The September 30 verification found:

- Company 1 has multiple active top-level employees (internal IDs 1, 3, 5); company 2 also has multiple roots (6, 7).
- Several existing employees still reference legacy ACTIVE employment status. HR must choose Probation or Confirmed with accurate dates; no status was guessed.
- Company 1's HR Manager position has two active employees against a configured limit of one.

The directory shows scoped integrity warnings. Choose the real company leader, then use **Change Assignment** to place the other roots under the correct supervisor. Once reporting lines are reconciled, rerun `025_EmployeeLifecycle.sql` followed by `026_VerifyEmployeeLifecycle.sql` to install/verify the filtered unique root index. Until then, serialized service validation prevents new duplicate roots through the new workflows. The open-assignment and head-office indexes are installed only where their existing data allows it.

Neither the supplied access-matrix PDF nor the current seed confirms the legal registration numbers or the correct company leaders. `Database/ProductionCompanySeed.sql.template` is therefore deliberately not run automatically. It refuses blank or conflicting legal identifiers and reuses `companies`; it must not be filled with guessed values.

### Demo cleanup

Exact demo account identities were detached from placeholder employees while retaining their company grants. Unused placeholders HQ9 and HQ11 were soft-deleted, not physically deleted; HQ10 was retained because operational reporting/head/site relationships still reference it. Earlier Phase 0 handled HQ7/HQ8. Real employees and login accounts were not deleted. Soft-deleted records remain recoverable through an administrator-reviewed restoration.

Sign out and sign back in after upgrading so stale employee claims are refreshed. A system/demo account without a real employee link will not have a self-service employee profile; link it to its real employee through existing account administration if appropriate.

## Manual acceptance checklist

### Menu pages affected by this update

| Area | Menu pages | Purpose |
| --- | --- | --- |
| Employee Directory | Employee List | Company employee search, edit, full-profile details (replaces Employee Profile), "Still missing" list, confirmation due, PDF export and lifecycle actions |
| IT Setup | User Group Setup; User Access Group Setup | System-account groups and their members are read-only for non-system accounts |
| New Employee | Add Employee | Create the complete employee record in one transaction (no login account) |
| Employment Management | Assignment / Transfer; Promotion; Department / Position Change | Shared Change Assignment workflow; moving position determines department/grade |
| Employment Management | Assignment History | Effective-dated assignment records |
| Employee Exit | Resignation / Termination; Exit Details | Notice, exit, reactivation and read-only exit records |
| My Team | Employee List; Assignment History | Reporting downline restricted to a linked employee |
| Recruitment | Recruitment Management (Vacancies, Applicants, Interviews, Offers, and Onboarding tabs) | Hiring through accepted-offer conversion and onboarding |
| HR Setup | Branch / Site; Department; Position; Job Grade | Prevent changes that invalidate occupied employee assignments |

Promotion and Department / Position Change deliberately share the assignment editor. They do not create separate employee records. Other sidebar modules such as Clearance are not newly completed workflows in this change. The Employee Profile section was retired (see above).

### Navigation and appearance fixes

Accounts without an employee link no longer receive SELF or TEAM menu links. Direct requests to unavailable pages show an access explanation with HTTP 403 instead of redirecting through Login back to Dashboard. Company Employee List remains available according to saved company permissions. Old role URLs retain the requested module when redirected to the current role.

Directory filters use a compact confirmation checkbox with aligned actions. Lifecycle selectors use the standard cards, spacing and an initial empty state. Recruitment and onboarding reuse the setup typography, padded cards, responsive controls and smooth form submission. Sidebar selection and the company-switch return destination follow the displayed page.

Restart the running app after updating: adding the access page and changing cookie routing cannot be applied by .NET Hot Reload alone. Then refresh the browser to load the new JavaScript and styles.

Use an HR/admin account with the needed saved company/module permissions. Do not test exits or reassignments on real staff; use approved test data or a database copy.

1. **Company isolation:** sign in, select each assigned company, open Employee List and all five recruitment stages. Search and totals must belong only to that company. Paste an employee ID from the other company into a details URL: access must be rejected.
2. **Add Employee** (031/032 applied):
   - SUPER_ADMIN and SYSTEM_DEVELOPER can open it even with no user-group rights. HR_MANAGER can open it with the seeded rights. A view-only group (or one without View sensitive) is denied on GET and on a POST sent directly.
   - Trigger the duplicate warning, tick it, then change the NRIC/passport to another existing employee's number: the tick clears and a new warning appears; saving needs a fresh tick.
   - The employee number shows "Generated on save" and is generated when saving.
   - Selecting a position fills its department and grade; positions belonging to another branch are hidden.
   - Superior is required when the company already has a leader.
   - Probation needs an end date on or after joining; Confirmed needs a confirmation date between joining and today. Salary must be above zero.
   - Identity number format is enforced. A duplicate identity shows the warning and saves only after acknowledgement.
   - Bank details are all three fields or none.
   - An emergency contact name needs a phone number, and exactly one contact is primary.
   - Add and remove rows up to 30 per list. After a validation error, the rows and their order are still there and save correctly.
   - "Same as current" copies the current address into the permanent address.
   - Double-clicking Add employee, or refreshing and resubmitting, does not create two employees.
   - After saving, Employee List opens the details with the success message, plus the headcount warning when the position is over its limit. "Still missing" lists the skipped sections.
   - Check the layout on a small screen.
   - Change a branch, position, superior or reference id to another company's id with browser devtools: saving must fail and nothing is saved.
   - No user account is created.
3. **Probation:** save Probation with an end date; an end date due today/past appears under Confirmation due. Confirm the employee using a valid confirmation date. The active flag follows status.
4. **Concurrency:** open the same employee in two tabs; save one, then try saving the stale second tab. It must show a refresh warning rather than overwrite the first save.
5. **Assignment:** open Change Assignment, select branch/position/supervisor, reason and a past/today effective date after the current assignment start. Acknowledge any headcount/subordinate warning. Verify the old row ends the day before and exactly one new row remains open. Future dates and reporting cycles must fail.
6. **Setup protection:** try deactivating an occupied branch, department, position or company grade assignment. Expect the active employee count and a refusal. A second active head office must be refused.
7. **Exit:** record notice on a test employee, then finalize on/after their last day. Existing reporting/head/site responsibilities must be reassigned first; the leader requires a named successor. Final exit closes assignment and disables a linked test login. Reactivation opens one new assignment but does not silently re-enable login access.
8. **Hiring:** create an open vacancy → applicant with consent/background → interview → offer. Accepting an offer requires Approve permission. Accepted offers are locked against editing. Convert by supplying only the missing branch/supervisor/employment type/probation fields. A second conversion must fail.
9. **Copied data:** open the converted employee's details and verify employment, education and employment history. The source application links to the employee. Sensitive numbers remain encrypted and are not returned to the recruitment edit form.
10. **Onboarding:** record a bank account, emergency contact and any dependants, then confirm dependants were reviewed. Completion must fail if required information is missing. Repeating a stale submission must not create duplicates.
11. **Permissions:** use a view-only role and verify mutation requests are denied server-side. Repeat with a custom role using its saved company permission matrix. Existing explicit permissions are preserved, not replaced by assumptions based on a role's name.
12. **Navigation/UI:** test sidebar routes, detail/edit/back links, page search, and small-screen wrapping. Existing My Profile, company selection and dashboard navigation should remain available according to access rights.
13. **System accounts:** sign in as system.developer and super.admin (no employee link) in each company. Every active module shows, and Create/Edit/Delete buttons appear wherever the module supports them, with no permission rows. Neither account appears in User Group Setup members or User Access Group Setup. My Profile and My Team stay hidden for them. Company selection still works.
14. **System-group protection:** as an HR Manager with User Group / User Access Group Setup rights, the System Developer and Super Admin groups show read-only (no Edit, Members, Deactivate or Delete). Their checkboxes in User Access Group Setup are disabled, and a person holding one is read-only. A forged POST is rejected with the system-account message. An ordinary HR Manager gains no new rights.
15. **Employee details:** open View details for an employee. Check every card (Employment with salary history, Assignment history, Login account, Personal, Contact, Emergency contacts, Bank, Statutory, Dependants, Documents, Education, Previous employment, Still missing), the section links and the small-screen layout. Sensitive cards need View sensitive on Employee List (see the note above). No full identity, statutory or bank number is ever shown. Editing still opens the unchanged side form.
16. **Retired Employee Profile:** after 033, the section is gone from the sidebar. Old bookmarks (for example `/Dashboard/hr-manager/module/bank-information`) open Employee List.

## Repeatable checks

From the repository root:

```bash
dotnet build --no-restore -p:UseSharedCompilation=false
dotnet run --project Tools/LifecycleCheck/LifecycleCheck.csproj -- "$PWD"
```

The integration check uses the configured HRMS database and wraps test business writes in a transaction that is rolled back, including its temporary account link. It verifies conversion, rollback of failed multi-record writes, encryption copying, onboarding, company boundaries, reporting cycles, stale versions, assignment history, protected setup records, final exit and reactivation. Add Employee cases run in a separate rolled-back transaction: a full create writes every row and an audit entry without sensitive numbers, a late failure leaves no employee, profile, contact, assignment, salary, statutory, bank, emergency, dependant, education or history row, other-company ids are rejected, a duplicate identity needs an acknowledgement token for that exact identity (a token for X is rejected for Y), and a login-account request is rejected. A third rolled-back transaction creates test modules, a test group and memberships to check the access rules. A system-account membership gets every supported right on a module with no permission rows. An ordinary group gets no new rights. A Super Admin claim without the membership grants nothing extra. When a user's last Super Admin or System Developer membership is removed (or expires) while the cookie claim still names it, they are not a system account, hold no rights on any module (no bypass), get an empty sidebar, are denied Add Employee and are not a system actor for the guard. The ordinary-group claim fallback still works, the system-account result is memoized per request, and the seeded system.developer / super.admin accounts are system accounts through their membership rows. SELF/TEAM pages stay hidden without an employee link. The Add Employee rule (Create + View sensitive) holds. Non-system accounts cannot change system-account groups or members, and unlinked accounts stay out of User Access Group Setup. The production (non-savepoint) transaction branch is still not exercised by these checks. Number sequences may have normal gaps after testing. Prefer a staging database for repeated testing.

With the local app running, HTTP checks can also be run:

```bash
dotnet run --project Tools/LifecycleCheck/LifecycleCheck.csproj -- "$PWD" http://localhost:7248
```

HTTP checks are loopback-only. They create short-lived, in-memory test principals using existing role/company grants and never print or persist cookies. They check GET/detail/create routes and rejected cross-company URLs, and submit intentionally invalid vacancy and Add Employee forms. They verify that `?mode=add` redirects to Add Employee, that retired Employee Profile URLs redirect to Employee List, that details render every profile card (sensitive cards only with View sensitive), that both group setup pages render, and that anti-forgery tokens are enforced. The Add Employee expectation comes from `AddEmployeeAccessService` itself. Pass the root path with the same drive-letter case as the running app (for example `C:\…`), because the cookie key ring is bound to it. They do not test passwords or change permissions. Database service tests prove successful writes; the manual checklist covers normal browser submission and visual acceptance.

Read-only schema/data checks can be run individually, replacing the filename with 028 or 030 as needed:

```bash
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --project-dir "$PWD" --script Database/026_VerifyEmployeeLifecycle.sql
```

## Deployment data protection

Keep `.data-protection` private and out of Git. Back up its key ring and `identity-index.key` together with the database; keep the same protection configuration across instances that process the same personal data. Do not regenerate keys to resolve a decryption error. New identity/statutory/bank values are protected using the existing ASP.NET Data Protection infrastructure; accepted-offer conversion copies stored ciphertext unchanged. Legacy blind indexes created with another algorithm/key cannot be assumed comparable and require an explicit migration before claiming comprehensive duplicate-identity detection.

The rollback test uses a separate temporary protection directory. A retained `identity-index.key.rollback-test-backup`, if present locally, is an earlier test-only recovery artifact, not a production key to restore.
