# Part B stage 2: login account, user group, forced password change, Employee List sensitive fix

Part B is implemented and all verification passes:

- **Builds:** all three projects build with 0 errors and 0 warnings, and `node --check` passes.
- **LifecycleCheck:** 173 PASS, 0 SKIP, exit 0. That is the earlier 95 plus 78 new; the old "login account request rejected in Part A" case was removed because it no longer applies.
- **HTTP checks against a local app:** 271 PASS, exit 0. They include the forced-change checks.

No commits were made. 033/034/035/036 were **not** run, and no script touched the shared database. The only committed write was one short-lived test login in the HTTP checks, which was deleted in `finally` and verified gone (see Verification).

## Summary per requirement

1. **Login account card on Add Employee.**
   - Placed after Family & background, with a "Login account" jump link.
   - "Create login account" is ticked by default.
   - It has a login email field and a user group dropdown with no default selection.
   - JS hides and disables the email and group when the box is unticked.
   - Info note: "The employee signs in with the company default password and must change it at first sign-in."
   - There is no password field (an HTTP check asserts this).
   - The page heading text was updated.
2. **Login email.**
   - Typed manually. Nothing is generated or sent.
   - Trimmed, `EmailAddressAttribute`, at most 320 characters, stored with `ToLowerInvariant`.
   - Uniqueness is checked inside the transaction against **all** `dbo.users` rows, soft-deleted included, using `LOWER(email) = @lower`.
   - Duplicate message: "This login email is already used by another account. Nothing was saved."
   - A `DbUpdateException` on `UX_users_email` / `UX_users_employee` is mapped to an `EmployeeRuleException` ("…already used…" / "This employee already has a login account.").
3. **Default password.**
   - Read from `Onboarding:DefaultPassword` through the new `IOnboardingPasswordProvider` (singleton, reads configuration on each call).
   - Not hardcoded and not in appsettings. It is never logged, rendered or audited.
   - `Services/PasswordPolicy.cs` holds the pattern, the message and `IsStrong`.
   - If the value is missing or weak:
     - GET shows the warning.
     - A ticked box blocks the save, before any write, with the required message.
   - Hashing uses `IPasswordHasher<UserAccount>`.
   - Account fields: `EmployeeId`, lower-case `Email`, `PasswordHash`, `MustChangePassword=true`, `IsActive=true`, `FailedLoginAttempts=0`, `PasswordChangedAt=null`, `CreatedAt/UpdatedAt/CreatedBy`.
   - **StatusId** uses the seeder's rule: the status of the existing active accounts (first by id). I checked:
     - `users.status_id` points to `reference_values`;
     - the seeded users use id 5 = `EMPLOYMENT_STATUS/ACTIVE`;
     - **025 deactivated ACTIVE**, so `lifecycle.ReferenceAsync` would throw;
     - no ACCOUNT_STATUS/USER_STATUS type exists.
   - No `user_company_access` row is written.
   - `.env.example` (`Onboarding__DefaultPassword=`) and the README section were added.
4. **Forced password change.**
   - Login adds the claim `must_change_password=true` and redirects straight to `/ChangePassword?returnUrl=<Login's normal target>`.
   - New `Pages/ChangePassword.cshtml(.cs)`:
     - `[Authorize]`, auto anti-forgery, auth-page styling and the `data-password-toggle` from auth.js.
     - Fields: current, new, confirm.
     - The new password must meet `PasswordPolicy`, differ from the current password, and differ from the default.
     - The current password is verified with the hasher.
     - On success the claims are kept and the cookie is re-issued without the flag. It then redirects to the local `returnUrl` or `IRoleDashboardResolver.Resolve(role)`.
   - Service: `Services/PasswordChangeService.cs`.
     - On success it sets the new hash, `MustChangePassword=false`, `PasswordChangedAt`, `UpdatedAt/By`, resets failed attempts and writes audit `{userId}`.
   - Middleware: `Services/MustChangePasswordMiddleware.cs` (placement is explained below).
     - Allowed while flagged: `/ChangePassword`, `/Logout`, `/Error`, `/css`, `/js`, `/lib`, `/images`, `/favicon.ico`, `/_framework`.
     - Any other non-AJAX GET or HEAD gets a 302 to `/ChangePassword?returnUrl=…`.
     - Everything else gets 403, with JSON `{succeeded:false,message,redirectUrl}` when JSON is accepted.
     - The flag is read from the DB once per request (cached in `HttpContext.Items`). It falls back to the claim only if the query fails.
     - A stale claim (DB flag off) is removed by re-issuing the cookie.
5. **User group.**
   - Exactly one group: one `user_roles` row with `IsPrimary=true`, `ValidFrom=today`, `ValidUntil=null`, in the same transaction.
   - A future join date gives a non-blocking warning "The login will work before the join date (dd MMM yyyy)." It appears live on the form (JS) and in the post-save `WarningMessage`.
   - New `Services/UserGroupGrantService.cs`; the rule is below. The dropdown lists only grantable groups and the POST is re-validated.
   - `UserAccessGroupService` is unchanged.
   - The navigation cache signal is not bumped. Membership is read live (`ResolveMembershipAsync` is not cached), and a new user has no cached menu.
6. **Audit.**
   - The existing "Employee" Create entry is kept.
   - A new "UserAccount" Create entry has `{userId, employeeId, roleId, companyId, email, mustChangePassword:true}`. The email is included because the existing user audit payloads (`UserAccessGroupService.SetUserGroupsAsync`, `UserGroupSetupService.AddMembers/RemoveMember`) already include `email`.
   - No password, hash, identity or bank numbers appear (tested).
   - Password change audit: "UserAccount" Update `{"userId":N}` only (tested for exact JSON).
7. **Transaction.**
   - Everything runs inside the existing `lifecycle.TransactionAsync`.
   - Static login rules (format, group present, default password configured) fail before the transaction.
   - The group grant check and email uniqueness run first inside it, so they fail before an employee number is drawn.
   - The user and user_roles rows are written after all employee and profile writes.
   - Any failure saves nothing; count-based tests cover this.
   - `EmployeeCreationInput.LoginAccount` (`CreateLogin`, `LoginEmail`, `UserGroupId`) is reusable by ConvertAsync. ConvertAsync and the Recruitment pages were not touched.
8. **Messages and the Employee List card.**
   - The success messages are exactly as specified.
   - The "PART B: Login account card" in Employee List details shows:
     - login email and status;
     - primary user group (same rule as sign-in: valid today, active, primary first, then name);
     - must change password and password changed;
     - last sign-in.
   - It is read for an employee already resolved in the session company and shown at non-team scope (`ShowProfileCards`).

**Extra fix (Employee List sensitive cards).**

- New `Database/035_EmployeeListSensitive.sql`:
  - idempotent; `XACT_ABORT` with a transaction; THROW 55400 on missing metadata;
  - sets `is_sensitive=1` only if 0;
  - one-time (`EMPLOYEE_LIST_SENSITIVE_V1`) `can_view_sensitive=1` for HR_MANAGER EMPLOYEE_LIST rows with `can_view=1`, in all companies and the global template;
  - touches no other roles or modules and makes no deletes;
  - reports counts.
- New `Database/036_VerifyEmployeeListSensitive.sql`:
  - THROW 55401 (missing), 55402 (not sensitive), 55403 (version key missing), 55404 (right exceeds flags, the same invariant as 007/010), 55405 (sensitive without view);
  - reports the rows.
- `005_ModuleSetup.sql`: the EMPLOYEE_LIST seed `is_sensitive` changed from 0 to 1. Its upsert does overwrite `is_sensitive`, so without this a rerun would revert 035. Rerunning 006 is safe because its clamp only clears sensitive rights on non-sensitive modules.
- 007/010/018/022 still hold. 007 and 010 check rights against the supports flags, which only grow here. 018 and 022 do not involve `is_sensitive`.
- Both scripts are registered in Tools/DatabaseSetup and scripts/setup-database.sh: setup after 033, verify after 034.

## Group-grant rule as implemented

**Candidates.**

- Active, non-deleted `dbo.roles`.
- `navigation.IsSystemRoleCode` groups (SYSTEM_DEVELOPER, SUPER_ADMIN) are excluded for everyone, including system accounts.
- A posted SD/SA id is rejected with "The System Developer and Super Admin groups cannot be given to an employee login."
- An unknown id or ≤0 gets "Select a user group…".

**Actor.**

- A system account (`navigation.IsSystemAccountAsync`) may give any remaining group.
- Anyone else is compared row by row:
  - Rows considered: every `role_module_permissions` row of the candidate with `can_view=1` where the module is active and not deleted, and either `company_id = session company` on a `WorkspaceScope=="COMPANY"` module or `company_id IS NULL` on a `"SYSTEM"` module. This is exactly `NavigationPermissionService`'s grant filter.
  - What each row grants: each of create, edit, delete, approve, export and view sensitive, ANDed with the module's `supports_*` / `is_sensitive`.
  - The actor must hold View plus each of those rights in `INavigationPermissionService.GetEffectiveAccessByModuleIdAsync`.
  - That method is new. It reads the same cached snapshot as the sidebar and the route guard, built from the same `rights` union and ANDed through `BuildAccess`, but keyed by module id for every active module the actor holds a view grant on. GROUP modules and slug-less pages are therefore included.
  - A group with no applicable rows is grantable.

**Adjustment for GROUP rows.**

- If the actor holds a row on the group module, it is compared normally.
- Otherwise, a candidate GROUP row that grants only View, after the AND, is accepted when the actor can view at least one active descendant. This matches the sidebar, which shows a group as soon as one child is visible.
- Any extra right on such a group is rejected.

**Consequences, documented in the docs.**

- Because the snapshot drops SELF/TEAM modules for accounts without an employee link, such a non-system actor cannot give groups with SELF/TEAM rows.
- `BypassRoleCodes` actors hold view-only access on everything, so they can give view-only rows.

## Can employee-linked users without user_company_access sign in?

Yes. No fix was needed.

**From reading the code:**

- `CompanyContextService.GetAllowedAsync` derives the home company from `users.employee_id → employees.company_id`, and `defaultCompanyId` falls back to the home company.
- So Login picks that company and builds the company claims.
- `CompanyContextGuardMiddleware` then sees a valid claim and a single choice.
- ChooseCompany redirects single-company users straight through.

**Tested:**

- LifecycleCheck, in a rollback:
  - the new login resolves exactly one choice, its home company, with `IsDefault` and `IsHomeCompany`;
  - `AuthenticationService.AuthenticateAsync` succeeds with the default password and returns `MustChangePassword` and the group code;
  - mixed-case email sign-in also succeeds.
- HTTP: the committed test login reached `/ChangePassword` through the company guard with HTTP 200.

## Middleware placement

`MustChangePasswordMiddleware` is registered immediately after `UseAuthentication` and **before** `CompanyContextGuardMiddleware`.

- **Why there:** neither ChooseCompany (GET or the Switch POST) nor any dashboard URL or page handler is reached while the flag is set.
- **Why the change page still works:** `/ChangePassword` does not need company context. It is not under /Dashboard, and the auth layout works without it.
- **The one consequence, fixed minimally:** with a multi-company account and no valid company claim, the company guard would send `/ChangePassword` to the chooser, and the chooser would be sent back. To prevent that loop, `CompanyContextGuardMiddleware` now lets `/ChangePassword` and `/Logout` through in its "go to chooser" branch, as it already did for `/ChooseCompany`.
- **What the company guard still does:** it still runs for those paths, signs out disabled or company-less accounts, and repairs single-company claims.
- **Login with a must-change cookie:** `/Login` is blocked (redirected) while a must-change cookie is present, so the user must sign out first. Deliberate; see deviations.

## Verification

| Command | Result |
| --- | --- |
| `dotnet build HRMS.Login.csproj --no-incremental -p:UseSharedCompilation=false` | exit 0, 0 warnings, 0 errors |
| `dotnet build Tools/LifecycleCheck/LifecycleCheck.csproj --no-incremental …` | exit 0, 0 warnings, 0 errors |
| `dotnet build Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj --no-incremental …` | exit 0, 0 warnings, 0 errors |
| `node --check wwwroot/js/add-employee.js` | exit 0 |
| `dotnet run --project Tools/LifecycleCheck/LifecycleCheck.csproj --no-build -- "c:\Users\user\Documents\work\HQHRMS-fukit"` | **exit 0, 173 PASS, 0 SKIP**, "All integration checks passed." |
| App `dotnet run --no-build` (http://localhost:7248), then LifecycleCheck HTTP mode with root `C:\Users\user\Documents\work\HQHRMS-fukit` | **exit 0, 271 PASS** (was 247); app stopped afterwards |

**New LifecycleCheck cases** (`Tools/LifecycleCheck/PartBChecks.cs`, inside the existing rolled-back tx2):

- The TEST default password is random per run and injected via in-memory configuration. It is never printed.
- **(a) Full create.** These are asserted:
  - lower-case email, linked employee, and the result fields;
  - the hash verifies against the test default;
  - must change, active, 0 failures, `password_changed_at` null;
  - exactly one primary user_roles row valid from today, with no end date;
  - no user_company_access row; home company resolution; sign-in (also mixed case);
  - two audit entries (Employee + UserAccount);
  - the UserAccount payload has roleId, employeeId and mustChangePassword:true, and no audit contains the default password, hash, identity, statutory or bank numbers.
- **(b) Duplicate email and other input errors:**
  - a duplicate email in upper case is rejected and the counts of employees, profiles, contacts, users, user_roles and audit_logs are unchanged;
  - the email of a soft-deleted account is still rejected, with counts unchanged;
  - an invalid format, more than 320 characters, a missing group and an unknown group id are each rejected.
- **(c) Grant rule.** Test groups and a test module exist in the rollback only.
  - The non-system actor has view-only access on the test module.
  - The dropdown includes the view group (whose rows include an unsupported `can_delete` and a GROUP view row) and the open group.
  - It excludes the create group, the sensitive group and SD/SA.
  - Create and View-sensitive groups are rejected, and SA is rejected with the system message. Counts are unchanged.
  - The view group is accepted.
  - After the actor joins SA (system account), all non-system groups are listed. SA and SD are still rejected, and the create group is accepted.
- **(d) Cross-company:** a cross-company branch with a login requested is rejected. Counts are unchanged and no user exists with that email. The earlier cross-company cases still pass.
- **(e) Default password and the unticked box:**
  - a missing or weak default password blocks the save with the exact message, and counts are unchanged;
  - an unticked box with junk email/group and no default password creates the employee without a user;
  - the PasswordPolicy and provider detection are covered.
- **(f) Forced change (service level):**
  - rejects a weak password, a mismatch, the same-as-current password, a wrong current password (failed attempt counted), and same-as-default after the first change;
  - success clears the flag, sets `password_changed_at`, resets failures, and the new hash verifies while the default does not;
  - the audit is exactly `{"userId":N}`;
  - the lockout at the configured maximum is covered.
- **(g) Middleware (unit level):** real middleware, in-transaction DB flag, with and without the claim.
  - 302 to `/ChangePassword?returnUrl=…` for `/Dashboard/employee`, add-employee, `employee-directory?mode=details`, `/ChooseCompany`, `/Dashboard/Index` and `/Login`.
  - 403 for a dashboard POST handler, a ChooseCompany Switch POST and an AJAX GET.
  - Allowed: GET and POST `/ChangePassword`, GET and POST `/Logout`, `/css`, `/js`.
  - After the change, a real cookie with a stale claim is re-issued without it, with other claims kept, and requests pass.

**New HTTP checks** (`Tools/LifecycleCheck/HttpChecks.cs`):

- Add Employee renders the login card ticked by default, has no `type="password"` input, and the dropdown has no SD/SA option. This is checked for SA, SD and HR in both companies.
- A stale must-change claim on an existing (unflagged) account passes and the cookie is re-issued (Set-Cookie HRMS.Auth).
- **Forced change with a committed test login:**
  - The account is one `dbo.users` row with email `rb-mustchange-<guid>@example.invalid`, a random unusable password, and a link to an employee without a login. It has no group and no company grant.
  - A rolled-back transaction is impossible here because the app reads the flag on its own connection.
  - Results:
    - home company resolves;
    - 7 GET routes redirect to /ChangePassword (including user-access-group-setup, ChooseCompany and Login);
    - a dashboard POST gets 403; static CSS loads;
    - /ChangePassword renders the forced form;
    - a POST without anti-forgery gets 400, and a wrong current password is refused inline with the flag still set;
    - GET /Logout and POST /Logout both work;
    - the row is deleted in `finally` and verified gone ("PASS HTTP test login removed").
  - No audit rows were written: only GETs, a refused change and sign-out.

## Not verified

- Browser and visual rendering of the new card and the change page, and the JS show/hide and join-date warning in a real browser. Only `node --check` was run, plus HTML assertions.
- The `DbUpdateException` → message mapping for `UX_users_email` / `UX_users_employee`. It needs a real concurrent race and was reviewed by reading only; the pre-check inside the serializable transaction normally prevents it.
- A successful password change over HTTP. I did not do this so that no audit row would be written to the shared DB; it is covered at service level and through the middleware stale-claim tests.
- The production (non-savepoint) transaction branch of `TransactionAsync` with a login (tests always run inside an outer transaction).
- 035/036 were not executed against any database. They were reviewed only.
- Whether the shared environment has `Onboarding:DefaultPassword` configured. The app ran fine either way; the HTTP checks do not depend on it.

## Deviations

- **Email in the UserAccount audit payload.** Included per rule 6, because the existing user audit entries already contain `email`.
- **Failed current-password attempts count toward lockout** on the change page (`Authentication:MaximumFailedAttempts`). A locked account is signed out. This was not requested; it prevents a hijacked session from brute-forcing the current password.
- **`/Error` is also allowed** while must-change, so the production exception handler can re-execute.
- **`/Login` is blocked while a must-change cookie exists.** It redirects to ChangePassword, and the user must sign out to sign in as someone else.
- **Login redirects a flagged account directly to `/ChangePassword`,** carrying the normal target as `returnUrl`, rather than relying only on the middleware.
- **`CompanyContextGuardMiddleware` change.** It now lets `/ChangePassword` and `/Logout` through in its chooser branch (loop prevention, explained above). ChooseCompany, Login logic and AuthenticationService were otherwise untouched.
- **`EmployeeCreationResult` gained optional fields** `UserId`, `LoginEmail`, `UserGroupName` and `LoginWarning`. Existing callers are unaffected.
- **`INavigationPermissionService` gained `GetEffectiveAccessByModuleIdAsync`.** The snapshot record gained `AccessById`; existing behaviour is unchanged.

## Open questions

1. ResetPassword (which I was not allowed to change) does not clear `must_change_password`. A user who resets via the reset flow stays forced to change at next sign-in. Should ResetPassword clear the flag later?
2. Is the 2-groups vs 6-groups difference seen for HR Manager across the two companies in the HTTP run expected? It follows from their per-company rows. Should HR be allowed to give groups that contain SELF/TEAM or other rights they lack, or is the strict rule what you want?
3. Rerunning 006 after 035: 006 only clamps sensitive rights on non-sensitive modules, so this is fine. Should 008-style matrix defaults also grant HR Manager View sensitive on Employee List for new companies? 035 only touches existing rows.
4. Should system accounts' own logins ever be flagged must-change? Nothing sets it today except Add Employee.

## Files changed / created in this stage

Created:

- `Services/PasswordPolicy.cs` (PasswordPolicy, IOnboardingPasswordProvider, OnboardingPasswordProvider)
- `Services/UserGroupGrantService.cs`
- `Services/PasswordChangeService.cs`
- `Services/MustChangePasswordMiddleware.cs`
- `Pages/ChangePassword.cshtml`
- `Pages/ChangePassword.cshtml.cs`
- `Database/035_EmployeeListSensitive.sql`
- `Database/036_VerifyEmployeeListSensitive.sql`
- `Tools/LifecycleCheck/PartBChecks.cs`
- `.agents/tasks/partB-stage2-report.md`

Modified:

- `Services/EmployeeCreationService.cs` (login creation, StatusId rule, unique-index mapping, new constructor dependencies)
- `Services/EmployeeCreationInput.cs` (`NewEmployeeLoginAccount` shape, `[BindNever]` removed, result fields)
- `Services/NavigationPermissionService.cs` (`GetEffectiveAccessByModuleIdAsync`, `AccessById` in the snapshot)
- `Services/CompanyContextGuardMiddleware.cs` (/ChangePassword and /Logout skip the chooser redirect)
- `Pages/Login.cshtml.cs` (must-change claim and redirect)
- `Pages/Dashboard/AddEmployee.cshtml`, `Pages/Dashboard/AddEmployee.cshtml.cs`
- `Pages/Dashboard/EmployeeList.cshtml`, `Pages/Dashboard/EmployeeList.cshtml.cs` (login card)
- `wwwroot/js/add-employee.js`
- `Program.cs` (registrations, middleware)
- `Database/005_ModuleSetup.sql` (EMPLOYEE_LIST `is_sensitive` seed 0 → 1)
- `Tools/DatabaseSetup/Program.cs`, `scripts/setup-database.sh` (035/036)
- `Tools/LifecycleCheck/Program.cs` (test default password, new constructor arguments, Part B call; removed the obsolete Part A rejection case)
- `Tools/LifecycleCheck/HttpChecks.cs` (login card and forced-change checks)
- `README.md`, `.env.example`, `docs/employee-lifecycle-and-recruitment.md`

Not touched: ConvertAsync / RecruitmentService, Recruitment and Onboarding pages, ForgotPassword, ResetPassword, AuthenticationService, UserAccessGroupService, ChooseCompany.

## Review fixes

Fixes for `.agents/tasks/partB-review.md` findings 1, 3, 6, 8, 9 and 10. Findings 2, 4, 5 and 7 are unchanged (user decisions pending); 4 is now documented as a known limitation. No commits, no SQL scripts run. The only DB access outside LifecycleCheck was two read-only SELECTs (collation, and the seeded SD/SA membership rows).

**Verification:** all three projects build with `--no-incremental` at 0 warnings, 0 errors. LifecycleCheck (`--no-build`): **exit 0, 203 PASS, 0 SKIP** (was 173; +30 new). The app and the HTTP checks were not run, so the edited HTTP sweep/cleanup code is compiled but not executed.

### Per finding

1. **[blocking] Claim fallback revives revoked system accounts.**
   - `Services/NavigationPermissionService.cs:355-365` (`ResolveMembershipAsync`): when there are no valid `user_roles` rows, a claim that `IsSystemRoleCode` returns empty membership and `IsSystemAccount=false`. The ordinary-group lookup also excludes system codes at the SQL level. Ordinary groups still fall back to the claimed group.
   - `:264`: `BypassRoleCodes` no longer applies to a system-account code from the claim. Otherwise a revoked SYSTEM_DEVELOPER would keep view-only access to every module.
   - `:168-176` (`GetDefinitionAsync`): a system claim without a snapshot gets an empty sidebar instead of the built-in SD/SA menu.
   - Doc comments: `:74-79` (interface), `:337-345` (`ResolveMembershipAsync`), `Options/NavigationOptions.cs:32-44` (`SystemAccountRoleCodes`, now "membership only; claim never counts").
   - `AddEmployeeAccessService` and `SystemAccountGuard` (and `UserGroupGrantService`, `UserAccessGroupService`, `UserGroupSetupService`) all go through `IsSystemAccountAsync`, so they follow the same rule with no code change. Tests cover the first two.
   - Seeded accounts: system.developer@hrms.local (user 3) and super.admin@hrms.local (user 4) each have one primary, open-ended SD/SA row (read-only query). A new check confirms both are system accounts through those rows.
   - The pre-DB-driven, claim-based checks in individual pages (`Company`, `BranchSite`, … `else` branches) only run when `Navigation:DatabaseDriven=false`. They were not changed.
   - New LifecycleCheck cases (`Tools/LifecycleCheck/Program.cs:325-391`, rolled back). For SUPER_ADMIN removed, SUPER_ADMIN expired and SYSTEM_DEVELOPER removed, with the claim still naming the group, the checks assert:
     - zero valid rows;
     - `IsSystemAccountAsync` false;
     - `GetModuleAccessAsync` null on the unconfigured module, the view-only module, employee-list and user-group-setup;
     - no effective access by id;
     - empty sidebar;
     - Add Employee denied;
     - `SystemAccountGuard.ActorIsSystemAccountAsync` false.

     Separate cases cover the ordinary-group fallback still working, the memoization and the seeded accounts.
3. **Must-change gate on DB error** (`Services/MustChangePasswordMiddleware.cs:81-110`): the exception path now sets `result = true` (fail closed). The log message has no user data: "Failed to read the must-change-password flag; treating the account as must-change." The claim is still used only when the principal has no numeric user id.
6. **Email uniqueness** (`Services/EmployeeCreationService.cs:65-73`): `dbo.users.email` collation is **`SQL_Latin1_General_CP1_CI_AS`** (case-insensitive). It is covered by `UX_users_email` (unique, no filter).
   - The predicate is now `u.Email == login.Email`, with `login.Email` already lower-cased. It is still not filtered on `DeletedAt`.
   - The existing checks still pass: an upper-case duplicate is rejected and a soft-deleted account's email is rejected.
8. **HTTP test login cleanup** (`Tools/LifecycleCheck/HttpChecks.cs`):
   - `:192-203` sweeps `rb-mustchange-%@example.invalid` at the start: their `user_roles` first, then the users. It then verifies none are left.
   - `:212`, `:275-297`: the check failure is captured and rethrown. The `finally` deletes `user_roles` and then the user. If cleanup throws while a check failure is in flight, it writes `FAIL HTTP test login cleanup …` to stderr and the original exception propagates. With no prior failure, a cleanup failure still throws.
   - `:305-306` updates a stale "role claim or membership" comment.
9. **035 version key** (`Database/035_EmployeeListSensitive.sql:66-99`):
   - `@can_grant` is true only when EMPLOYEE_LIST exists (not deleted) and is sensitive (evaluated after step 1 in the same transaction), and HR_MANAGER exists (not deleted). The grant also requires `role_row.deleted_at IS NULL`.
   - Otherwise it prints that the grant is deferred and does **not** insert the key.
   - Header comment updated (`:14-23`).
   - `036_VerifyEmployeeListSensitive.sql:19-28`: 55403 is raised only when the key is missing and HR_MANAGER exists. Without HR_MANAGER it prints "pending (expected)".
   - Residual: if HR_MANAGER exists but has no EMPLOYEE_LIST rows yet, the key is still recorded, as specified (the gate is role existence, not row existence).
10. **Memoize `IsSystemAccountAsync`** (`Services/NavigationPermissionService.cs:103-108`, `:120-151`):
    - Optional `IHttpContextAccessor? httpContextAccessor = null` constructor parameter. DI supplies it (already registered); the tools can omit it.
    - The result is cached in `HttpContext.Items["hrms:system-account:{userId}"]` (`SystemAccountItemKeyPrefix`). Failures are not cached.
    - A principal without a numeric id returns false without a query.
    - Tests cover three things: the value is stored, it is reused within the "request" after the membership is removed, and a new HttpContext re-reads it.
    - Within one request a change to the actor's own membership is not re-read. The self-lockout rail bounds this.

**Docs** (`docs/employee-lifecycle-and-recruitment.md`):

- The system-accounts paragraph now says the claim never counts, describes the fallback for ordinary groups only, and mentions the per-request memo.
- The email bullet notes the collation.
- A new **Known limitation (session company only)** bullet covers finding 4 under "Who may give which group".
- The must-change bullet adds the fail-closed rule.
- The 035 bullet describes the key gate.
- The "Repeatable checks" paragraph lists the new cases.

### Files changed in this round

- `Services/NavigationPermissionService.cs`
- `Options/NavigationOptions.cs`
- `Services/MustChangePasswordMiddleware.cs`
- `Services/EmployeeCreationService.cs`
- `Database/035_EmployeeListSensitive.sql`
- `Database/036_VerifyEmployeeListSensitive.sql`
- `Tools/LifecycleCheck/Program.cs`
- `Tools/LifecycleCheck/HttpChecks.cs`
- `docs/employee-lifecycle-and-recruitment.md`
- `.agents/tasks/partB-stage2-report.md` (this section)
