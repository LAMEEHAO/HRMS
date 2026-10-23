# System accounts, employee login creation and forced first-sign-in password change

> [!IMPORTANT]
> **RETIRED ARCHITECTURE NOTICE:** The "System Account" bypass (where SYSTEM_DEVELOPER or SUPER_ADMIN bypassed the permission matrix) described in this document has been **fully retired**.
> Per enterprise audit policy, all accounts in HRMS are now real individual accounts, and all permissions are 100% driven by `dbo.role_module_permissions` in Access Right Setup. All users are tracked in audit logs with their real user ID.

Part B stage 1 makes SYSTEM_DEVELOPER and SUPER_ADMIN membership a "system account" tier that gets every supported right on every active module, computed from the module table rather than permission rows. It also adds a guard so non-system users cannot assign, remove or edit those groups or the people who hold them. Stage 2 adds a login card to Add Employee: the account gets a configured company default password, `must_change_password = true` and exactly one grantable user group, all in the existing employee transaction. A new middleware then forces the password change on the first sign-in. Employee List details replace the retired Employee Profile placeholder pages, and 035 marks Employee List sensitive so the sensitive cards can be shown at all. The build passes (`dotnet build HRMS.Login.csproj`: 0 warnings, 0 errors). No SQL was run.

Watch for: the role-claim fallback still turns a revoked Super Admin or System Developer into a system account once they have no valid membership left (confirmed). A password change does not end other sessions, which matters more now that every new login starts with a shared default password (likely).

**Verdict**: CHANGES_REQUESTED

## High-level view

System-account status comes from current `user_roles` membership, and the role claim is used only when no valid row exists. That fallback is the one blocking gap: revoking someone's last group leaves exactly that state, so a SUPER_ADMIN cookie keeps full rights and the guard's powers until the session goes idle. Ordinary groups gain nothing. The system-account snapshot has its own cache key, and snapshot or membership failures fail closed.

`SystemAccountGuard` covers every write path in User Group Setup and User Access Group Setup, and no route to *become* a system account was found. Codes are immutable, system codes cannot be created, and expired SD/SA rows still protect a person. Access Right Setup still lets its editors give any ordinary group any right. That is unchanged and is the real ceiling on what the guard protects.

The forced change is gated by the DB flag on every authenticated request, before the company guard. No path-prefix, PathBase, HEAD, handler or AJAX bypass was found. The cookie re-issue keeps Login's claim types and lifetime, and `returnUrl` is local-only. Two gaps remain: changing the password leaves other sessions alive, and a DB read failure falls back to the claim.

Login creation is all-or-nothing, with email uniqueness that ignores case and counts soft-deleted accounts, and the grant rule is enforced on the server with SD/SA always excluded. Three weaker points: the grant rule only compares the session company's rows, the serializable email scan blocks `users` updates, and the `status_id` copy depends on whichever active account has the lowest id.

Employee List details stay company-scoped and never decrypt anything, and the sensitive cards are gated. Personal, contact, emergency-contact, dependant and document metadata are now visible to every company-scope Employee List viewer, a broadening of exposure that should be confirmed.

<details>
<summary>Issues (10)</summary>

1. **[blocking] Claim fallback revives revoked system accounts** (`Services/NavigationPermissionService.cs:314-323`, used via `IsSystemAccountAsync` at `:115-127`). This is confirmed. Never derive `IsSystemAccount` from the role claim, and do not let the fallback resolve to a system-account group id. Add a test where the last SA membership is removed while the cookie claim is still SUPER_ADMIN.
2. **[non-blocking] Password change keeps other sessions alive** (`Services/PasswordChangeService.cs:62-70`, `Program.cs:64-75`). Likely. Add a security stamp or `password_changed_at` check in cookie `OnValidatePrincipal`, so sessions opened with the default password end when the employee changes it.
3. **[non-blocking] Must-change gate falls back to the claim on DB error** (`Services/MustChangePasswordMiddleware.cs:89-107`). Confirmed. An administrator-set flag without a claim is not enforced while the DB read fails. Consider failing closed (treat as must-change) on exception.
4. **[non-blocking] Grant rule scoped to the session company only** (`Services/UserGroupGrantService.cs:93-96`). Likely. The group's rows in other companies are not compared, so if the employee later gets access to another company, they get rights there that the creator never held. Document this, or compare across every company the group has rows in.
5. **[non-blocking] `status_id` copied from the lowest-id active account** (`Services/EmployeeCreationService.cs:282-285`). Confirmed. The value is an arbitrary row's status (today the deactivated EMPLOYMENT_STATUS/ACTIVE) and is null if none exists, whereas the seeder throws. Resolve it by type and code instead.
6. **[non-blocking] Serializable `LOWER(email)` scan locks dbo.users** (`Services/EmployeeCreationService.cs:67`). Likely. Sign-ins that update `users` block until the Add Employee transaction commits, and deadlocks are possible. If the column collation is case-insensitive, compare `Email == login.Email` so the check can seek on `UX_users_email`.
7. **[non-blocking] Non-sensitive profile cards widen PII exposure** (`Pages/Dashboard/EmployeeList.cshtml.cs:63`, `Pages/Dashboard/EmployeeList.cshtml:156-282`). Confirmed. Date of birth, addresses, phones, emergency contacts, dependant names and dates of birth, and document metadata are shown to every company-scope Employee List viewer. Confirm the intent, or move some of these behind View sensitive.
8. **[non-blocking] HTTP test login cleanup not crash-safe** (`Tools/LifecycleCheck/HttpChecks.cs:199-266`). Confirmed. A kill between the commit and `finally` leaves a committed `rb-mustchange-*` user linked to a real employee, and a throwing delete masks the original failure. Sweep `rb-mustchange-%@example.invalid` at start and keep the original exception.
9. **[non-blocking] 035 records its version key even when nothing was granted** (`Database/035_EmployeeListSensitive.sql:62-80`). Confirmed. If HR_MANAGER rows or the Employee List row do not exist yet, later runs never grant View sensitive. Insert the key only when the module is sensitive and the HR_MANAGER role exists.
10. **[non-blocking] System-account check not memoized per request** (`Services/NavigationPermissionService.cs:115-127`). Likely. `IsSystemAccountAsync` re-queries membership on every call, two or three times per request on the setup pages and Add Employee. Cache the result in `HttpContext.Items`, as the must-change flag already is.

</details>

<details>
<summary>Details</summary>

### Role-claim fallback and revocation of system accounts

`ResolveMembershipAsync` uses valid `user_roles` rows when there are any. Only when there are none does it look up the role claim, and then it marks the user a system account if the claimed code is SD/SA and that group is active:

```csharp
// NavigationPermissionService.cs:314-323
if (string.IsNullOrWhiteSpace(roleCode)) return new Membership([], false);
var claimed = await db.Roles ... .Where(x => x.RoleCode == roleCode && x.IsActive && x.DeletedAt == null)
return new Membership(claimed, claimed.Count > 0 && IsSystemRoleCode(roleCode));
```

"No valid membership rows" is the state a revocation leaves behind. `SetUserGroupsAsync` deletes the removed rows, and its self-lockout rail only protects the actor. So a system actor clearing user X's only SUPER_ADMIN membership, or that membership's `ValidUntil` passing, leaves X with zero rows. X's cookie still carries `role = SUPER_ADMIN`, and nothing re-reads the role claim. The cookie uses sliding expiration with `AllowRefresh`, so X keeps every supported right and passes `ActorIsSystemAccountAsync` for as long as the session stays active. That includes editing SD/SA groups and assigning SUPER_ADMIN to others. This is confirmed.

The stage-1 tests don't catch it. "Super Admin role claim without a current Super Admin membership grants nothing extra" (`Tools/LifecycleCheck/Program.cs:304`) runs while the user still holds the plain group. "Removing the Super Admin membership ends system-account access immediately" (`:323`) uses a principal whose claim is the plain group. The `NavigationOptions.SystemAccountRoleCodes` doc comment ("role claim or any currently valid user_roles membership") also overstates the claim's role. The seeded SD/SA accounts have membership rows, so they do not need this fallback. Keep it for ordinary groups, but never let it confer system-account status or a system-group id.

### Limits of the system-account guard

Bypass routes checked and found closed:

- `UpdateAsync` never changes `role_code` (`UserGroupSetupService.cs:263-266`).
- `CreateAsync` rejects SD/SA codes after normalization.
- Every membership mutation checks for any SD/SA row on the target.
- SD/SA rows edited or copied in Access Right Setup have no effect, because system snapshots ignore permission rows.

What remains is that any non-system user with Access Right Setup edit can give an ordinary group, including their own, every row. That is unchanged from the base branch and is already listed as open question 3 in the stage-1 report. The guard protects the system-account label and its cross-company reach, not the rights themselves.

### Forced password change gaps

Nothing invalidates other cookies when `PasswordChangeService.ChangeAsync` updates the hash: there is no `OnValidatePrincipal`, security stamp or `password_changed_at` comparison (`Program.cs:64-75`). Every new login starts with the same company-wide default, so anyone who knows it and can guess the typed login email can sign in before the employee does. That session survives the employee's later change. This is likely.

If the flag query throws, `RequiresChangeAsync` uses the claim instead (`MustChangePasswordMiddleware.cs:89-107`). An administrator-set flag on an account whose cookie lacks the claim then fails open for that request. The impact is small, because the rest of the request also needs the DB. This is confirmed.

The `ResetPassword` flow leaves `must_change_password` set, so a user who resets is forced to change again at the next sign-in. That is friction rather than a security problem, and it is already stage-2 open question 1.

### Login creation locking, grant scope and status

Under `IsolationLevel.Serializable`, the non-sargable `LOWER(email)` predicate takes range locks on the whole index it scans. Sign-ins that update `users` (failed attempts, `last_login_at`) wait until the Add Employee commit, and the two can deadlock. This is likely.

The grant rule only considers rows for the session company and the SYSTEM template (`UserGroupGrantService.cs:93-96`). `dbo.roles` is global, so the same group's rows in another company are never compared. Today the new login reaches only its home company, so nothing escalates yet. Once someone grants that employee access to a second company, they get rights there that the HR creator never held. This is likely.

`AccountStatusAsync` copies `status_id` from the lowest-id active account. In the shared DB that is reference value 5, EMPLOYMENT_STATUS/ACTIVE, which 025 deactivated. Nothing in sign-in reads `users.status_id`. Still, the value depends on whichever account sorts first, and it silently becomes null when no account qualifies, whereas `RoleDemoAccountSeeder` throws. This is confirmed.

### Employee List details exposure

`ShowProfileCards` is just `!IsTeamScope` (`EmployeeList.cshtml.cs:63`). Anyone with company-scope View on Employee List now sees date of birth, gender, race, religion, nationality, current and permanent address, phones, personal email, emergency contacts, dependant names and dates of birth, and document metadata. Before, details showed only employment data, and the Employee Profile pages were empty placeholders. The broadening is confirmed; whether it is intended still needs confirmation. The login card (email, active state, must-change state, last sign-in) is shown at the same level.

### 035 version key

The version key is inserted whether or not anything was granted (`035_EmployeeListSensitive.sql:62-80`). On a database where the HR_MANAGER rows or the Employee List module do not exist yet, the key is still recorded. Later runs then print "granted by an earlier run" without ever granting, and 036 passes because it only checks that the key exists.

### Test login on the shared database

The delete in `finally` works, and nothing else written during the check references the user. Two gaps remain (`HttpChecks.cs:199-266`). Killing the process between the commit at `:199` and the `finally` leaves a committed account linked to a real employee, and nothing sweeps `rb-mustchange-%` on the next run. And if the delete throws, that exception replaces the original test failure.

</details>

<details>
<summary>File map</summary>

- `Services/NavigationPermissionService.cs`: system-account membership and snapshot, `IsSystemAccountAsync`, `GetEffectiveAccessByModuleIdAsync`, separate cache key
- `Options/NavigationOptions.cs`, `appsettings.json`: `SystemAccountRoleCodes` with defaults
- `Services/SystemAccountGuard.cs` (new): system group and protected-user lookups
- `Services/UserAccessGroupService.cs`, `Services/UserGroupSetupService.cs`, `Pages/Dashboard/UserGroupSetup*.cshtml(.cs)`, `Pages/Dashboard/UserAccessGroupSetup.cshtml`, `Services/AccessRightSetupModels.cs`: guard checks and locked UI
- `Services/AddEmployeeAccessService.cs` (new): system account or Create + View sensitive
- `Services/EmployeeCreationService.cs`, `Services/EmployeeCreationInput.cs` (new): login account creation in the employee transaction
- `Services/UserGroupGrantService.cs` (new): grantable-group rule
- `Services/PasswordPolicy.cs`, `Services/PasswordChangeService.cs`, `Services/MustChangePasswordMiddleware.cs` (new): default-password provider, change service, gate
- `Pages/ChangePassword.cshtml(.cs)` (new), `Pages/Login.cshtml.cs`, `Services/CompanyContextGuardMiddleware.cs`, `Program.cs`: forced change flow and registration
- `Pages/Dashboard/EmployeeList.cshtml(.cs)`, `wwwroot/css/dashboard.css`: full details cards, login card
- `Pages/Dashboard/AddEmployee.cshtml(.cs)`, `wwwroot/js/add-employee.js`: login card
- `Pages/Dashboard/Module.cshtml.cs`, `Services/DatabaseNavigationAccessMiddleware.cs`, `Services/DashboardNavigation.cs`: retired Employee Profile slugs redirected and guarded
- `Database/033`–`036`, `Database/005_ModuleSetup.sql`, `Tools/DatabaseSetup/Program.cs`, `scripts/setup-database.sh`: retirement, Employee List sensitive, registration
- `Tools/LifecycleCheck/*`: access-rule, guard, Part B and HTTP checks
- `README.md`, `.env.example`, `docs/employee-lifecycle-and-recruitment.md`: docs

Full diff: `git diff` plus untracked files in the working tree.

</details>
