# Add Employee page (Part A): full employee record in one transaction, no login

This change adds a dedicated Add Employee page under Employee Management → New Employee. It creates the employee, assignment, salary, personal, contact, statutory, bank, emergency contacts, dependants, education and previous employment in a single `lifecycle.TransactionAsync`. The create path is removed from Employee List, which now links to the new page and shows a "Still missing" list in details. Access needs Create and View sensitive on `add-employee`. SYSTEM_DEVELOPER and SUPER_ADMIN are treated as system accounts on this page only. Scripts 031/032 add the module rows and seed default rights once, behind a version key. Builds, `node --check`, and LifecycleCheck (72 PASS) are recorded as green. 031/032 and the HTTP checks were not run, by design.

Watch for: the duplicate-identity acknowledgement carries over when the identity is edited after a failed save (likely). The one-time token cache grows with every GET (likely, low impact). HttpChecks' "allowed" expectation doesn't match the real access rule (confirmed). Nothing automated exercises the production rollback branch or the access rule (confirmed gaps). None of these block.

**Verdict**: APPROVED

## High-level view

Authorization lives in the page. `AuthorizeAsync` runs first in both `OnGetAsync` and `OnPostAsync` and calls `AddEmployeeAccessService`. That service treats a SYSTEM_DEVELOPER/SUPER_ADMIN role claim or a valid membership as full access. Everyone else needs `CanCreate && CanViewSensitive` on a module whose data scope isn't SELF or TEAM. `NavigationPermissionService` and the middleware are untouched.

Every requested gate was checked against the diff:

- Company isolation: the company comes only from `lifecycle.CompanyId`. Every posted id goes through `ValidateAssignmentAsync` or `ValidateReferenceAsync`.
- Write order: the planned order, with late reference checks after the employee insert.
- Audit payload: ids, counts and flags only. No ILogger is used.
- Anti-forgery: class-level `[AutoValidateAntiforgeryToken]` covers POST.
- Double submit: the client guard plus a server-side one-time token consumed under a lock.
- 031: inserts only, all NOT EXISTS guarded, seeding version-gated. No UPDATE or DELETE, and no SYSTEM_DEVELOPER rows. Both runners stop on error.
- 032: follows the 026 pattern.
- Employee List: the edit body is lifted out unchanged, and "Still missing" is gated on sensitive access, non-team scope and details mode.
- Forbidden files: none modified.

The duplicate-identity acknowledgement is the one behavioural gap in the page. Once ticked, it keeps rendering ticked across later failures and isn't tied to the identity it acknowledged.

The remaining items are hygiene: unbounded token entries, an HTTP check that encodes a different access rule than the page, a fallback-menu link that 403s for HR_MANAGER before 031, and missing tests for the production transaction branch and the access service.

<details>
<summary>Issues (6)</summary>

1. **Duplicate acknowledgement survives identity edits**: after a ticked acknowledgement and a later validation failure, the checkbox re-renders ticked, so a changed identity that also matches someone saves without a fresh warning. Keep the acknowledgement only when the re-render is the duplicate error itself, or tie it to the blind index that triggered it.
2. **Token cache grows per GET**: every GET and re-render writes a 2-hour `IMemoryCache` entry with no size limit, so an authorized user can inflate memory by reloading. Keep one live token per user (overwrite the key) or shorten the expiry.
3. **HttpChecks access expectation diverges**: `AddEmployeeChecks` computes `allowed` from the role claim and raw ModuleAccess. It ignores membership-based system accounts and the SELF/TEAM data-scope guard, so it can report false failures. Call `AddEmployeeAccessService.ResolveAsync` instead.
4. **Fallback menu shows a link that 403s**: the built-in catalog now lists Add Employee for HR_MANAGER. When navigation falls back (no grants, or before 031), the link leads to Forbid. Accept and document it, or drop the HR_MANAGER catalog entry.
5. **Production rollback branch untested**: LifecycleCheck runs inside an outer transaction, so only the savepoint branch of `TransactionAsync` is exercised. The late-failure assertion also counts only employees, profiles and contacts. Add salary, assignment, statutory and bank counts to the assertion, and note the gap in the verification doc.
6. **No automated test for the access rule**: system account by membership, the SELF/TEAM rejection, and "create without sensitive is denied" have no automated coverage, because the HTTP checks weren't run. Add a LifecycleCheck case against `AddEmployeeAccessService`, or run the HTTP checks after 031.

</details>

<details>
<summary>Details</summary>

## System-account rule scoped to Add Employee

```
sidebar /module/add-employee ──► ModuleModel ──redirect──► /Dashboard/{role}/add-employee
EmployeeList ?mode=add ─────────────redirect─────────────►        │
                                                                  ▼
                                    AddEmployeeModel.AuthorizeAsync (GET and POST)
                                      ├─ definition / company claim / slug
                                      └─ AddEmployeeAccessService.ResolveAsync
                                           ├─ SD/SA role claim or valid user_roles row ─► full
                                           └─ ModuleAccess(add-employee): Create && Sensitive,
                                              data_scope not SELF/TEAM
```

The membership check (`Services/AddEmployeeAccessService.cs:39-51`) makes a user with SUPER_ADMIN membership a system account here even while signed in under a different primary role. That is consistent with the user's rule and the plan, but it is broader than what `HttpChecks.AddEmployeeChecks` (`Tools/LifecycleCheck/HttpChecks.cs:121-125`) expects. That check re-derives `allowed` as `role is SD/SA || (CanCreate && CanViewSensitive)`. It therefore disagrees with the real rule for a membership-only system account and for a SELF/TEAM-scoped grant. Either case makes the check throw while the page behaves correctly. Confidence: confirmed.

The built-in catalog (`Services/DashboardNavigation.cs`) now lists Add Employee for HR_MANAGER. `GetDefinitionAsync` returns that catalog whenever the role has no permission rows at all. Page access always comes from the DB snapshot, so in that state HR_MANAGER sees a link that ends in Forbid. This fails closed and is mostly a pre-031 condition. Confidence: likely.

## Duplicate-identity acknowledgement

The flag is set by `ShowDuplicateAcknowledgement = ex.Message == DuplicateIdentityMessage || Input.AcknowledgeDuplicate` (`Pages/Dashboard/AddEmployee.cshtml.cs:96`). Once ticked, the checkbox keeps rendering ticked, with its value taken from ModelState, on any later rule failure. The service only checks `duplicate && !input.AcknowledgeDuplicate` and has no record of which identity was acknowledged.

Consider this sequence. Identity X triggers the warning and the user ticks the box. The save then fails on another field, and the user corrects the identity to Y. If Y matches a different existing employee, it saves without the warning ever being shown for Y. The audit still records `duplicateIdentityAcknowledged = true`. Confidence: likely.

The token-rejection path (`RenderAsync` without the catch) does the opposite: it drops a ticked checkbox, which costs one extra resubmit.

## One-time submission token

The token is consumed before ModelState and before `CreateAsync` (`AddEmployee.cshtml.cs:72-77`). If an unexpected exception outside `EmployeeRuleException`/`DbUpdateException` surfaces as a 500, the token is already gone. A back-and-resubmit is then blocked rather than duplicated (fail-closed).

`IssueToken` runs on every GET and every re-render (`AddEmployee.cshtml.cs:112-116`). Each call adds a 2-hour cache entry keyed by user and token, and no size limit is configured. Repeated reloads accumulate entries until they expire. Exposure is limited to users who already pass the access check. Confidence: likely.

## Rollback evidence covers only the savepoint branch

`EmployeeCreationService.CreateAsync` (`Services/EmployeeCreationService.cs:36-176`) validates TAX_RESIDENCY, BANK, RELATIONSHIP and EDUCATION_LEVEL after the `SaveChangesAsync` that assigns the employee id. The rollback really matters in that window. LifecycleCheck runs its cases inside `tx2`, so `TransactionAsync` takes the savepoint branch (`Services/EmployeeLifecycleService.cs:41-46`). The production branch (execution strategy plus a Serializable transaction disposed without commit) is shared with ConvertAsync and the lifecycle actions, but no test covers it for this service.

The late-failure assertion (`Tools/LifecycleCheck/Program.cs`, case b) compares only the Employees, EmployeePersonalProfiles and EmployeeContactDetails counts. It doesn't check assignment, salary, statutory or bank rows. Confidence: confirmed gap.

</details>

<details>
<summary>Files changed</summary>

- `Services/EmployeeCreationService.cs` (new): static validation, then the transactional create of every section and the audit.
- `Services/EmployeeCreationInput.cs` (new): the bound input model, the `[BindNever]` Part B placeholder, server-only options and the result record.
- `Services/AddEmployeeAccessService.cs` (new): the page-scoped system-account rule and the Create + Sensitive + scope check.
- `Pages/Dashboard/AddEmployee.cshtml(.cs)` (new): the page, authorization on GET/POST, the one-time token and choice lists.
- `wwwroot/js/add-employee.js` (new): derived department/grade, status dates, same address, repeat rows, submit guard.
- `wwwroot/css/dashboard.css`: Add Employee layout block.
- `Pages/Dashboard/EmployeeList.cshtml(.cs)`: add flow removed, `?mode=add` redirect, `CanAddEmployee` link, "Still missing".
- `Pages/Dashboard/Module.cshtml.cs`: `add-employee` slug redirect.
- `Services/DashboardNavigation.cs`: catalog entries for SD, SA and HR_MANAGER.
- `Program.cs`: DI registrations.
- `Database/031_AddEmployeeModule.sql`, `Database/032_VerifyAddEmployeeModule.sql` (new): module rows, one-time seeded rights, verification.
- `Tools/DatabaseSetup/Program.cs`, `scripts/setup-database.sh`: register 031/032.
- `Tools/LifecycleCheck/Program.cs`, `HttpChecks.cs`: new service cases and HTTP checks.
- `docs/employee-lifecycle-and-recruitment.md`: Add Employee section, access, database, Part B plan, checklist.

Full diff: `git diff` plus the untracked files listed by `git status --short`.

</details>
