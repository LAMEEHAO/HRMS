# Implementation Plan — Add Employee module, Part A (full employee record, no login account)

> [!IMPORTANT]
> **RETIRED ARCHITECTURE NOTICE:** The "System Account" bypass (where SYSTEM_DEVELOPER or SUPER_ADMIN bypassed the permission matrix) described in this document has been **fully retired**.
> Per enterprise audit policy, all accounts in HRMS are now real individual accounts, and all permissions are 100% driven by `dbo.role_module_permissions` in Access Right Setup. All users are tracked in audit logs with their real user ID.

Workspace root: `c:\Users\user\Documents\work\HQHRMS-fukit`. Project: `HRMS.Login.csproj` (.NET 10 Razor Pages, EF Core SQL Server). Shell is PowerShell. Work directly in the workspace. Do not use a worktree. Do not create git commits.

## Ground rules (from the task and the repo docs)

- Build: `dotnet build c:\Users\user\Documents\work\HQHRMS-fukit\HRMS.Login.csproj --no-restore -p:UseSharedCompilation=false`. This was green before the work started.
- Integration tests: `dotnet run --project c:\Users\user\Documents\work\HQHRMS-fukit\Tools\LifecycleCheck\LifecycleCheck.csproj -- "c:\Users\user\Documents\work\HQHRMS-fukit"`. The tool uses the configured HRMS user secret (present on this machine) and wraps all writes in a Serializable transaction that is rolled back. Running it is allowed. If it cannot connect, report that clearly. Do not treat a connection failure as a pass.
- JS syntax check: `node --check <file>` (node v24 is installed).
- NEVER run `Database/031_*.sql`, `032_*.sql` or any other schema or data script against the configured database. Do not start the web app (`dotnet run` on the main project). Startup schema services would touch the shared DB. HTTP checks are therefore not run in this task. Only update their code.
- Do NOT touch: `Pages/ForgotPassword*`, `Pages/ResetPassword*`, `RecruitmentService.ConvertAsync` (or any of `Services/RecruitmentService.cs`), `Pages/Dashboard/Recruitment*`, `Pages/Dashboard/Onboarding*`, `Services/UserAccessGroupService.cs`, `Services/NavigationPermissionService.cs` (no global bypass change), `Services/DatabaseNavigationAccessMiddleware.cs`.
- Use only existing tables and columns. No schema change.
- Never log, audit, put in TempData or put in exception messages any identity, statutory, bank or dependant IC number.
- If a running app locks `bin/` and the build fails because of a file lock, say so. Do not kill processes you did not start.

## Design decisions (made during exploration)

1. **Sidebar link → page.** Sidebar links always go to `/Dashboard/{role}/module/{slug}`, and `Pages/Dashboard/Module.cshtml.cs` redirects implemented slugs. Add an `add-employee` redirect to `/Dashboard/AddEmployee`, placed before Module's own `Access is null` check. The target page does its own authorization. The page route is `/Dashboard/{roleDashboard}/add-employee`. It does not collide with `employee-directory/{scope?}` or `module/{moduleSlug}`.
2. **Do NOT add the page to `DatabaseNavigationAccessMiddleware.PageModules`.** That middleware Forbids when `GetModuleAccessAsync` returns null. That would block SUPER_ADMIN whenever no rights are configured, which breaks the system-account rule. EmployeeList and Recruitment are not mapped there either. The page checks access server-side on GET and POST.
3. **System-account rule lives in a new `AddEmployeeAccessService`.** It is used only by AddEmployee and by EmployeeList for link visibility. A user is a system account when the role claim, or any currently valid `user_roles` membership (ValidFrom<=today, ValidUntil null or >=today, role active and not deleted), is `SYSTEM_DEVELOPER` or `SUPER_ADMIN`. System accounts are allowed with full create and sensitive access. Everyone else needs `add-employee` ModuleAccess with `CanCreate && CanViewSensitive`, and the module's `data_scope` must not be SELF or TEAM (same guard as `RecruitmentModel.AuthorizeAsync`).
4. **Module rows.** Create GROUP `EMPLOYEE_NEW_HIRE` ("New Employee", parent `EMPLOYEE`, no slug) and PAGE `ADD_EMPLOYEE` ("Add Employee", slug `add-employee`, supports_create=1, other supports_*=0, is_sensitive=1). Both get `workspace_scope='COMPANY'` and `data_scope='COMPANY'`. Those are the values employee-list has after 017→021, and the only values allowed by the 021 CHECK constraints. The group's `sort_order` = count of existing non-deleted children of EMPLOYEE + 1. This follows Module Setup's "append as last sibling" convention (`ModuleSetupService`, `SortOrder = siblingCount + 1`) and avoids UPDATEs to existing rows. Admins can move it with Module Setup. ADD_EMPLOYEE sort_order = 1.
5. **Permission seeding is version-gated.** Use `hrms_setup_versions` key `ADD_EMPLOYEE_PERMISSIONS_V1` in addition to NOT EXISTS. Access Right Setup deletes rows when every box is cleared, and the setup scripts are rerun on every setup. NOT EXISTS alone would quietly re-grant a right an admin had revoked. The module inserts are not gated; they are plain NOT EXISTS.
6. **Input model** lives in `Services/EmployeeCreationInput.cs`, following the `Services/RecruitmentInput.cs` and `OnboardingInput.cs` pattern. Nested class names use the prefix `NewEmployee*` to avoid clashing with the existing `EducationInput` and `EmploymentInput` in `HrmsLogin.Services`. Part B and conversion hooks are kept off the bound model:
   - `[BindNever] NewEmployeeLoginAccount? LoginAccount`. The service rejects it when it is non-null in Part A.
   - A separate `EmployeeCreationOptions` parameter carries pre-encrypted identity (ciphertext + blind index), assignment remarks and an audit source, so these can never be posted from the form.
7. **Validation order.** The service runs static (non-DB) validation and normalisation first, outside the transaction. Inside `lifecycle.TransactionAsync` it validates each section's posted ids and references, then writes that section, in the RecruitmentService order. A late reference failure therefore really exercises rollback. TransactionAsync gives Serializable isolation, or a savepoint when an outer transaction exists (as in LifecycleCheck).
8. **Duplicate identity UI.** `EmployeeRuleException` is sealed. The service exposes `public const string DuplicateIdentityMessage` (the exact ConvertAsync text). The page compares `ex.Message` to that constant to decide whether to show the acknowledgement checkbox.
9. **Double submit.**
   - Client: dashboard.js already disables the submitter and guards re-entry for `data-smooth-submit` forms. `add-employee.js` only adds a guard for the non-fetch path.
   - Server: a one-time `SubmissionToken` stored in the already-registered `IMemoryCache`. The key is `add-employee-submit:{userId}:{token}`, with a 2-hour absolute expiry. A static lock does the test-and-remove. The token is consumed on every POST and a new one is issued on every re-render.
   - There is no session middleware in the app, so a TempData or session approach is not used.
   - Caveat for the docs: the cache is per process.
10. **Anti-forgery.** Razor Pages ignore filter attributes on handler methods. A class-level `[ValidateAntiForgeryToken]` would also validate GET and return 400. Use class-level `[AutoValidateAntiforgeryToken]`, which validates POST only, satisfying the "anti-forgery on POST" requirement. HttpChecks verifies that a POST without a token returns 400.
11. **Sensitive inputs** (identity, statutory, bank account, dependant IC) use `type="text"`, `autocomplete="off"`, `spellcheck="false"`. The values are then kept in the form on a validation re-render. Password inputs are not used because the tag helper drops their value. These values are never logged.
12. **Post-save redirect.** Redirect to `/Dashboard/EmployeeList` with `mode=details` (scope `company`) when the user has `employee-list` access. Otherwise redirect back to AddEmployee with the same TempData messages, so an add-only user does not land on a 403.
13. **EmployeeList "Add employee" link** shows when `!IsTeamScope && AddEmployeeAccessService.Allowed`. Allowed means create plus sensitive, or system account. The link never leads to a 403. The Employee List module's own Create right stays, because Recruitment's accepted-offer conversion still checks it.

---

- [ ] 1. Add SQL scripts 031/032 and register them in both setup entry points.
      **031_AddEmployeeModule.sql**, following the 025 style (`SET NOCOUNT ON; SET XACT_ABORT ON;` guards, then `BEGIN TRANSACTION … COMMIT; GO; PRINT`):
      - Guards (before BEGIN TRANSACTION):
        - THROW 55100 if `dbo.modules` or `dbo.role_module_permissions` is missing, or if `COL_LENGTH` of `modules.workspace_scope`, `modules.data_scope` or `role_module_permissions.company_id` is NULL ("Run 005/013/021 first").
        - THROW 55101 if there is no non-deleted `EMPLOYEE` GROUP.
        - THROW 55102 if a non-deleted module other than `ADD_EMPLOYEE` already uses route_slug `add-employee`.
      - Create `dbo.hrms_setup_versions` if missing. Copy the exact DDL from 008/013.
      - Insert `EMPLOYEE_NEW_HIRE` with `INSERT dbo.modules (module_code, module_name, parent_module_id, description, sort_order, is_active, created_at, module_type, route_slug, icon_key, supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive, is_system, workspace_scope, data_scope) SELECT … WHERE NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code='EMPLOYEE_NEW_HIRE')`. Values:
        - parent = EMPLOYEE id
        - sort_order = `(SELECT COUNT(*) FROM dbo.modules c WHERE c.parent_module_id=@employee AND c.deleted_at IS NULL)+1`
        - `'GROUP'`, NULL slug, NULL icon, all supports 0, is_sensitive 0, is_system 1, `'COMPANY','COMPANY'`
      - Insert `ADD_EMPLOYEE` the same way: parent = EMPLOYEE_NEW_HIRE id, sort 1, `'PAGE'`, `'add-employee'`, supports_create 1, others 0, is_sensitive 1, is_system 1, `'COMPANY','COMPANY'`. Description: "Create a complete employee record in one transaction. No login account is created." Only insert it when the group id resolved.
      - Permission seeding runs only `IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='ADD_EMPLOYEE_PERMISSIONS_V1')`:
        - Roles: `@roles` = ids of `HR_MANAGER` and `SUPER_ADMIN` (deleted_at IS NULL). No SYSTEM_DEVELOPER.
        - Scopes: `targets` = every active, non-deleted company id, UNION ALL one NULL (global template).
        - Page rows: insert `(company_id, role_id, @page, can_view=1, can_create=1, can_edit=0, can_delete=0, can_approve=0, can_export=0, can_view_sensitive=1)` where NOT EXISTS a row for that (scope, role, module). Compare with `(t.company_id IS NULL AND p.company_id IS NULL) OR p.company_id = t.company_id`.
        - Ancestor rows: a recursive CTE walks ADD_EMPLOYEE's ancestors (EMPLOYEE_NEW_HIRE, EMPLOYEE), the same way 008's `ancestor_walk` does. For every (scope, role) that now has a `can_view=1` row on ADD_EMPLOYEE, insert view-only rows (can_view=1, all others 0) on each non-deleted ancestor where NOT EXISTS any row for that (scope, role, ancestor).
        - Never UPDATE or DELETE.
        - Finally, `INSERT dbo.hrms_setup_versions(version_key) VALUES('ADD_EMPLOYEE_PERMISSIONS_V1')`.
      - End with `COMMIT; GO` and `PRINT 'Add Employee module and default permissions are ready.'`.

      **032_VerifyAddEmployeeModule.sql**, following the 026 style (no transaction):
      - Structural THROWs:
        - 55110: ADD_EMPLOYEE is missing, not PAGE, slug is not `add-employee`, or its parent is not EMPLOYEE_NEW_HIRE.
        - 55111: EMPLOYEE_NEW_HIRE is missing, not GROUP, has a non-null slug, or its parent is not EMPLOYEE.
        - 55112: ADD_EMPLOYEE capability flags are not exactly create=1, edit/delete/approve/export=0, is_sensitive=1.
        - 55113: either row has workspace_scope or data_scope other than `COMPANY`.
        - 55114: duplicate non-deleted `add-employee` slug.
        - 55115: an ADD_EMPLOYEE permission row has edit/delete/approve/export=1, or any right with can_view=0.
      - Report SELECTs (not THROWs, because admins may legitimately revoke):
        - The two module rows.
        - ADD_EMPLOYEE permission rows joined to roles and companies.
        - (scope, role) pairs with page view but no ancestor-group view row.
      - End with `PRINT 'Add Employee module verified.'; GO`.

      **Registration:**
      - In `Tools/DatabaseSetup/Program.cs`, add `"Database/031_AddEmployeeModule.sql"` after `029_CompleteDemoCleanup.sql` in `setupScripts`. Add `"Database/032_VerifyAddEmployeeModule.sql"` after `030_VerifyDemoCleanup.sql` in `verificationScripts`.
      - In `scripts/setup-database.sh`, add `run_sql_file Database/031_AddEmployeeModule.sql` after the 029 line and `run_sql_file Database/032_VerifyAddEmployeeModule.sql` after the 030 line.
      - Do not reconcile the other differences between the two lists.

      Files: `c:\Users\user\Documents\work\HQHRMS-fukit\Database\031_AddEmployeeModule.sql`, `c:\Users\user\Documents\work\HQHRMS-fukit\Database\032_VerifyAddEmployeeModule.sql`, `c:\Users\user\Documents\work\HQHRMS-fukit\Tools\DatabaseSetup\Program.cs`, `c:\Users\user\Documents\work\HQHRMS-fukit\scripts\setup-database.sh`
      Verify:
      - `dotnet build c:\Users\user\Documents\work\HQHRMS-fukit\Tools\DatabaseSetup\Hrms.DatabaseSetup.csproj -p:UseSharedCompilation=false` succeeds.
      - Review 031 against the 007 invariants: PAGE has a slug, GROUP has none, unique slug, no orphans, no right without view, no right beyond the supports flags. Review it against the 021 CHECK constraints (`SYSTEM`/`COMPANY` and `ORGANIZATION`/`COMPANY`/`TEAM`/`SELF`). Do NOT execute either script.

- [ ] 2. Create the input model and `EmployeeCreationService`.
      **`Services/EmployeeCreationInput.cs`** (namespace `HrmsLogin.Services`, DataAnnotations like RecruitmentInput):
      - `EmployeeCreationInput` holds:
        - `Employment` (`NewEmployeeEmployment`), `Personal` (`NewEmployeePersonal`), `Contact` (`NewEmployeeContact`), `Statutory` (`NewEmployeeStatutory`), `Bank` (`NewEmployeeBank`)
        - `List<NewEmployeeEmergencyContact> EmergencyContacts`
        - `int PrimaryEmergencyContact` (index of the primary row from the radio group)
        - `List<NewEmployeeDependant> Dependants`, `List<NewEmployeeEducation> Education`, `List<NewEmployeePreviousEmployment> EmploymentHistory`
        - `bool AcknowledgeDuplicate`
        - `[BindNever] NewEmployeeLoginAccount? LoginAccount` (Part B placeholder with `WorkEmail` and `List<long> RoleIds`; XML comment: "Part B — must be null in Part A").
      - Section fields:
        - Employment: FullName [Required, StringLength(200)]; PreferredName [StringLength(200)]; BranchId and PositionId (long, [Range(1,long.MaxValue)] with "Select a branch / site." / "Select a position."); SuperiorId long?; DateOfJoining DateOnly?; EmploymentTypeId long?; StatusId long?; ProbationEndDate DateOnly?; ConfirmationDate DateOnly?; BasicSalary decimal?.
        - Personal: IdentityNumber [StringLength(30)]; PassportExpiryDate; WorkPassType [StringLength(100)]; WorkPassExpiryDate; DateOfBirth; GenderId, RaceId, ReligionId, NationalityId, MaritalStatusId (long?).
        - Contact: PersonalEmail [EmailAddress, StringLength(320)]; MobileNumber [StringLength(50)]; HomePhone [StringLength(50)]; CurrentAddress and PermanentAddress [StringLength(500)]; bool PermanentSameAsCurrent.
        - Statutory: EpfNumber, SocsoNumber, EisNumber, IncomeTaxNumber [StringLength(50)]; TaxResidencyId.
        - Bank: BankId; AccountHolder [StringLength(200)]; AccountNumber [StringLength(60)].
        - Emergency row: ContactName(200), RelationshipId, ContactNumber(50), Email [EmailAddress](320).
        - Dependant row: FullName(200), RelationshipId, DateOfBirth, IcOrPassport(30).
        - Education row: Institution(300), EducationLevelId long?, FieldOfStudy(300), GradeOrCgpa(50), StartYear and EndYear int?.
        - Previous employment row: CompanyName(300), Position(200), StartDate, EndDate, LastSalary decimal?, ReasonForLeaving(500).
      - Also in the same file:
        - `public sealed record PreparedIdentity(byte[] Ciphertext, byte[] BlindIndex);`
        - `public sealed record EmployeeCreationOptions(string AssignmentRemarks = "Initial employment assignment", string Source = "ADD_EMPLOYEE_PAGE", PreparedIdentity? Identity = null);`
        - `public sealed record EmployeeCreationResult(long EmployeeId, string EmployeeNo, string FullName, string? Warning);`

      **`Services/EmployeeCreationService.cs`**: `public sealed class EmployeeCreationService(HrmsDbContext db, EmployeeLifecycleService lifecycle, IHrmsAuditWriter audit, PersonalDataProtector protector, ISystemParameterService parameters)`.
      - `public const string DuplicateIdentityMessage = "This identity matches an existing employee, possibly a rehire. Confirm the duplicate-identity warning to continue.";` and `public const int MaxRows = 30;`
      - `public async Task<EmployeeCreationResult> CreateAsync(EmployeeCreationInput input, CancellationToken ct, EmployeeCreationOptions? options = null)`.
      - Step 1, outside the transaction: `if (input.LoginAccount != null) throw new EmployeeRuleException("Login account creation is not available yet.");`. Then a private `Normalize`/`ValidateStatic(input, options)` that trims strings (blank becomes null) and throws `EmployeeRuleException` with value-free messages. Rules:
        - Each list has at most 30 entries ("Use at most 30 entries in each section.").
        - FullName required. DateOfJoining required and ≥ 1900-01-01.
        - BasicSalary required, > 0, ≤ 999999999999.99, at most 2 decimals.
        - Identity required unless `options.Identity` is supplied; matches `^[A-Za-z0-9-]{5,30}$`; stored upper-case.
        - DateOfBirth required, ≥ 1900-01-01 and < Today.
        - Mobile required. Mobile and home phone match `^[0-9+()\- ]{6,50}$` with at least 6 digits. Email format checked with `EmailAddressAttribute.IsValid`.
        - Statutory numbers optional, each matching `^[A-Za-z0-9 /-]{1,50}$`.
        - Bank: if any of BankId, AccountHolder or AccountNumber is set, all three are required ("Bank, account holder and account number are required."). The digits-only number (spaces and hyphens stripped; the original may contain only digits, spaces and hyphens) must be 4–40 long ("Enter a valid bank account number.").
        - Emergency: a row counts if ContactName is present; ContactNumber is then required (same phone pattern). If any rows count, the primary index must point at a counted row, otherwise default to the first counted row.
        - Dependant: counts if FullName is present; DOB must not be in the future; IC is optional and uses the identity pattern.
        - Education: counts if Institution is present; EducationLevelId required (HasValue); years use the RecruitmentService rule (`StartYear < 1900 || EndYear < StartYear || EndYear > Today.Year + 10` is rejected).
        - Previous employment: counts if CompanyName is present; Position required; EndDate ≥ StartDate; LastSalary ≥ 0.
        - If PermanentSameAsCurrent is true, copy CurrentAddress into PermanentAddress.
      - Step 2: `return await lifecycle.TransactionAsync(async () => { … }, ct);`. Create every entity inside the lambda; the execution strategy may retry it.
        1. Validate status and type:
           - `status = await lifecycle.ValidateReferenceAsync(StatusId, "EMPLOYMENT_STATUS")`; the code must be PROBATION or CONFIRMED ("Choose Probation or Confirmed for a new employee.").
           - `await lifecycle.ValidateReferenceAsync(EmploymentTypeId, "EMPLOYMENT_TYPE")` (required).
        2. Validate dates against status (EmployeeList rules and messages):
           - PROBATION requires ProbationEndDate ≥ DateOfJoining, and ConfirmationDate is stored as null.
           - CONFIRMED requires a ConfirmationDate between DateOfJoining and Today, and ProbationEndDate is stored as null.
        3. `var position = await lifecycle.ValidateAssignmentAsync(null, new(BranchId, PositionId, SuperiorId), true, ct);`. This enforces company, branch, active state and the required-superior rule.
        4. Optional personal references: call ValidateReferenceAsync only when HasValue, for GENDER, RACE, RELIGION, NATIONALITY and MARITAL_STATUS.
        5. Identity:
           - `ciphertext = options?.Identity?.Ciphertext ?? protector.Encrypt(identity)`; `blind = options?.Identity?.BlindIndex ?? protector.BlindIndex(identity)`.
           - `duplicate = await db.EmployeePersonalProfiles.AnyAsync(p => p.NricOrPassportBlindIndex == blind && p.DeletedAt == null, ct)`.
           - If `duplicate && !AcknowledgeDuplicate`, throw `DuplicateIdentityMessage`.
        6. Load runtime and salary type: `runtime = await parameters.GetRuntimeValuesAsync(ct)`; `salaryType = await lifecycle.ReferenceAsync("SALARY_TYPE","MONTHLY",ct)`.
        7. `warning = await lifecycle.HeadcountWarningAsync(position.Id, null, ct)`.
        8. Create the Employee:
           - `new Employee { CompanyId = lifecycle.CompanyId, EmployeeNo = await lifecycle.EmployeeNumberAsync(ct), FullName, PreferredName, BranchId, DepartmentId = position.DepartmentId, PositionId = position.Id, JobGradeId = position.JobGradeId, SuperiorId, EmploymentTypeId, StatusId = status.Id, IsActive = EmployeeLifecycleService.ActiveStatus(status.ValueCode), DateOfJoining, ProbationEndDate, ConfirmationDate, CreatedAt = now, CreatedBy = lifecycle.Actor }`.
           - Company always comes from `lifecycle.CompanyId`, never from input.
           - `db.Add(e); await db.SaveChangesAsync(ct);`
        9. `lifecycle.OpenAssignment(e, e.DateOfJoining, null, options?.AssignmentRemarks ?? "Initial employment assignment");`
        10. `EmployeeSalaryHistory { EffectiveFrom = DateOfJoining, BasicSalary, SalaryTypeId = salaryType, CurrencyCode = runtime.DefaultCurrency, CreatedAt, CreatedBy }`.
        11. `EmployeePersonalProfile`: ciphertext, blind index, passport and work-pass fields, DOB, reference ids, `DependentsCount` = counted dependants, CreatedAt and CreatedBy.
        12. `EmployeeContactDetail`: email, mobile, home phone, current and permanent address.
        13. Statutory: optional TAX_RESIDENCY check via ValidateReferenceAsync when HasValue. Add `EmployeeStatutoryProfile` only if any of the four numbers or TaxResidencyId is present; numbers go through `protector.Encrypt`.
        14. Bank (when given): `ValidateReferenceAsync(BankId, "BANK")`, then `EmployeeBankAccount { BankNameId, AccountHolderName, EncryptedAccountNumber = protector.Encrypt(digits), AccountNumberLast4 = digits[^4..], IsPrimary = true, ValidFrom = DateOfJoining }`.
        15. Emergency (counted rows): `ValidateReferenceAsync(RelationshipId, "RELATIONSHIP")` per row. Add `EmployeeEmergencyContact { ContactName, RelationshipId, ContactNumber, Email, IsPrimary = (index == primary), CreatedAt }`. There is a unique filtered index on the primary flag, so exactly one row is primary.
        16. Dependants: RELATIONSHIP is required for each row. Add `EmployeeDependent { FullName, RelationshipId, DateOfBirth, EncryptedIcOrPassport = protector.Encrypt(ic) }`.
        17. Education: `ValidateReferenceAsync(EducationLevelId, "EDUCATION_LEVEL")`, then add `EmployeeEducation`.
        18. Previous employment: add `EmployeeEmploymentHistory`.
        19. Audit: `audit.Record("Employee", AuditAction.Create, e.Id, "Employee created from Add Employee.", new { employeeId = e.Id, e.EmployeeNo, companyId = lifecycle.CompanyId, source = options?.Source ?? "ADD_EMPLOYEE_PAGE", emergencyContacts = n, dependants = n, education = n, employmentHistory = n, hasStatutory, hasBank, duplicateIdentityAcknowledged = duplicate })`. Ids, counts and flags only; never numbers.
        20. `return new EmployeeCreationResult(e.Id, e.EmployeeNo!, e.FullName!, warning);`. TransactionAsync performs the final SaveChanges and commit.
      - Use a private `DateTimeOffset Now => DateTimeOffset.UtcNow;` like RecruitmentService. Do not catch exceptions inside the service.

      Files: `c:\Users\user\Documents\work\HQHRMS-fukit\Services\EmployeeCreationInput.cs`, `c:\Users\user\Documents\work\HQHRMS-fukit\Services\EmployeeCreationService.cs`
      Verify: `dotnet build c:\Users\user\Documents\work\HQHRMS-fukit\HRMS.Login.csproj --no-restore -p:UseSharedCompilation=false` succeeds with 0 errors.

- [ ] 3. Add `AddEmployeeAccessService` and register both new services in DI.
      `Services/AddEmployeeAccessService.cs`:
      - `public sealed record AddEmployeeAccess(bool IsSystemAccount, bool CanCreate, bool CanViewSensitive) { public bool Allowed => IsSystemAccount || (CanCreate && CanViewSensitive); public static readonly AddEmployeeAccess None = new(false, false, false); }`
      - `public sealed class AddEmployeeAccessService(HrmsDbContext db, INavigationPermissionService navigation)` with `public const string ModuleSlug = "add-employee";` and `private static readonly string[] SystemAccountRoles = ["SYSTEM_DEVELOPER", "SUPER_ADMIN"];`.
      - `Task<AddEmployeeAccess> ResolveAsync(ClaimsPrincipal user, CancellationToken ct)`:
        - Return None when `user.GetCompanyId()` is null.
        - System account means the role claim (`ClaimTypes.Role`, case-insensitive) is in the list, OR the `ClaimTypes.NameIdentifier` user has a valid `db.UserRoles` row with `ValidFrom <= today && (ValidUntil == null || ValidUntil >= today) && Role.IsActive && Role.DeletedAt == null && SystemAccountRoles.Contains(Role.RoleCode)`. Use `today = DateOnly.FromDateTime(DateTime.UtcNow)`, as NavigationPermissionService does. A system account returns `new(true, true, true)`.
        - Otherwise call `navigation.GetModuleAccessAsync(user, ModuleSlug, ct)`. Null means None. Read the module's `DataScope` by `access.ModuleId`; SELF or TEAM means None. Else return `new(false, access.CanCreate, access.CanViewSensitive)`.
        - Add an XML comment explaining that the bypass is scoped to Add Employee only.
      - `Program.cs`: next to `builder.Services.AddScoped<RecruitmentService>();`, add `builder.Services.AddScoped<EmployeeCreationService>();` and `builder.Services.AddScoped<AddEmployeeAccessService>();`.
      Files: `c:\Users\user\Documents\work\HQHRMS-fukit\Services\AddEmployeeAccessService.cs`, `c:\Users\user\Documents\work\HQHRMS-fukit\Program.cs`
      Verify: main project build succeeds.

- [ ] 4. Add EmployeeCreationService integration cases to LifecycleCheck. Depends on item 2.
      In `Tools/LifecycleCheck/Program.cs`:
      - Construct `var creation = new EmployeeCreationService(db, lifecycle, new HrmsAuditWriter(db, http), protection, parameters);` next to `recruitment`.
      - Extend the existing model-mapping `foreach(var type in new[]{…})` list with `typeof(EmployeePersonalProfile)`, `typeof(EmployeeContactDetail)`, `typeof(EmployeeStatutoryProfile)`, `typeof(EmployeeBankAccount)`, `typeof(EmployeeEmergencyContact)` and `typeof(EmployeeDependent)`, so a column-mapping mismatch fails fast with a clear message.
      - Add a NEW, separate rolled-back block after the existing `await using (var tx …)` block and before the final `Assert(... == before, "test records rolled back")`: `await using (var tx2 = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)) { try { … } finally { await tx2.RollbackAsync(); db.ChangeTracker.Clear(); } }`.
      - Use the same position, branch and superior lookup as the existing block. The superior is an existing employee, referenced read-only, as the existing conversion test does. Look up reference ids with `lifecycle.ReferenceAsync` or the `db.ReferenceValues…FirstAsync` pattern already used: PROBATION, FULL_TIME, RELATIONSHIP, BANK, EDUCATION_LEVEL.
      - Local helper `EmployeeCreationInput NewInput(string identity)` builds a complete valid input:
        - full name "Rollback Add Employee", DOB 1990-01-01, mobile "0123456789", join date Today−5, probation end Today+80, salary 3500
        - statutory EPF "EPF-RB-1" and SOCSO
        - bank: holder "Rollback Test", number "1234-5678-90"
        - one emergency contact, one dependant with IC "RB-DEP-01", one education row, one employment-history row
        - identity `"RB-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant()`
      - Cases:
        - (a) Full create. Assert:
          - employees count +1
          - exactly 1 open assignment
          - salary 3500 with SalaryTypeId set
          - personal profile exists, `EncryptedNricOrPassport` non-null and not equal to the UTF-8 bytes of the identity, `NricOrPassportBlindIndex` length 32
          - contact mobile saved
          - statutory row with encrypted EPF
          - bank `AccountNumberLast4 == "7890"` and encrypted
          - one emergency contact with `IsPrimary`
          - one dependant with encrypted IC and `DependentsCount == 1`
          - education and employment-history rows
          - an `AuditLogs` row with `EntityType == "Employee"`, the new `EntityId` and `ActionTypeId` for create, whose `MetadataJson` does NOT contain the identity, "EPF-RB-1" or "1234567890"
        - (b) Late failure. Record counts of `Employees` and `EmployeePersonalProfiles`. `Reject(...)` a create whose input has `Education = [new(){Institution="Rollback", EducationLevelId=-1}]` (passes static checks, fails in the transaction after the employee insert). Assert both counts are unchanged.
        - (c) Cross-company rejection:
          - A branch, a position and a superior from another active company, in three separate `Reject` calls.
          - A company-specific reference: create `new ReferenceValue { ReferenceTypeId = <RELATIONSHIP type id>, CompanyId = <other company id>, ValueCode = "RB_" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), ValueName = "Rollback test", IsActive = true, CreatedAt = DateTimeOffset.UtcNow }` inside tx2, SaveChanges, then use it as the emergency contact relationship → Reject.
          - If no other company exists, print `SKIP …` instead of failing.
        - (d) Duplicate identity. Create one employee with identity X. A second create with the same X and `AcknowledgeDuplicate = false` must throw `EmployeeRuleException` with `ex.Message == EmployeeCreationService.DuplicateIdentityMessage`. Use a try/catch that asserts the message. With `AcknowledgeDuplicate = true` it succeeds, and two profiles share the blind index.
        - (e) Part B guard: `LoginAccount = new()` is rejected.
      - All data is created inside tx2 only.
      Files: `c:\Users\user\Documents\work\HQHRMS-fukit\Tools\LifecycleCheck\Program.cs`
      Verify:
      - `dotnet build c:\Users\user\Documents\work\HQHRMS-fukit\Tools\LifecycleCheck\LifecycleCheck.csproj -p:UseSharedCompilation=false` succeeds.
      - `dotnet run --project c:\Users\user\Documents\work\HQHRMS-fukit\Tools\LifecycleCheck\LifecycleCheck.csproj -- "c:\Users\user\Documents\work\HQHRMS-fukit"` prints PASS for every old and new case, then "All integration checks passed." Fix service bugs until it does. If the DB is unreachable, report it explicitly.

- [ ] 5. Add the navigation entries for the new page.
      - `Services/DashboardNavigation.cs` (RoleDashboardCatalog): append `Section("New Employee"), Item("Add Employee", "add-employee", "Create")` at the end of the "Employee Management" group for SYSTEM_DEVELOPER (after "Technical Support / View"), SUPER_ADMIN (after "Employee Exit") and HR_MANAGER (after "Clearance").
      - `Pages/Dashboard/Module.cshtml.cs`: immediately after the `Definition.Slug` mismatch redirect and BEFORE the `if (navigation.IsDatabaseDriven) { Access … Forbid }` block, add `if (moduleSlug.Equals("add-employee", StringComparison.OrdinalIgnoreCase)) return RedirectToPage("/Dashboard/AddEmployee", new { roleDashboard });`. Comment: the target page performs its own access check, including the system-account rule.
      - Item 6 creates the target page. Until then, `RedirectToPage` with an unknown page only fails at runtime, so the build stays green. Item 6 follows immediately.
      Files: `c:\Users\user\Documents\work\HQHRMS-fukit\Services\DashboardNavigation.cs`, `c:\Users\user\Documents\work\HQHRMS-fukit\Pages\Dashboard\Module.cshtml.cs`
      Verify: main project build succeeds.

- [ ] 6. Create the AddEmployee page model.
      `Pages/Dashboard/AddEmployee.cshtml.cs`:
      - Declaration: `[Authorize] [AutoValidateAntiforgeryToken] public sealed class AddEmployeeModel(HrmsDbContext db, INavigationPermissionService navigation, AddEmployeeAccessService accessService, EmployeeCreationService creation, ISystemParameterService systemParameters, IMemoryCache cache) : PageModel`.
      - Properties:
        - `Definition`, `Access`
        - `[BindProperty] EmployeeCreationInput Input`, `[BindProperty] string? SubmissionToken`
        - `[TempData] SuccessMessage` and `WarningMessage`, for the fallback redirect
        - Choice lists: Branches (active, company); Positions (active, company, Include Department and JobGrade, Department active; expose `Id, Title, DepartmentName, GradeLabel, BranchId = Department.BranchId`); Superiors (active employees of the company, "EmployeeNo · FullName"); `References` (all active global and company `ReferenceValues` with ReferenceType, ordered by SortOrder, same query as `RecruitmentModel.LoadAsync`) plus a `Ref(type)` helper
        - `StatusChoices` (EMPLOYMENT_STATUS restricted to PROBATION and CONFIRMED)
        - `CurrencyCode` (runtime.DefaultCurrency)
        - `HasTopLevelEmployee` (any active, non-deleted employee in the company with SuperiorId null)
        - `bool ShowDuplicateAcknowledgement`
      - Private `AuthorizeAsync(roleDashboard, ct)` returns `IActionResult?`:
        - `Definition = await navigation.GetDefinitionAsync(User, ct)`; null → Forbid.
        - `User.GetCompanyId()` null → Forbid.
        - If `!Definition.Slug.Equals(roleDashboard, OrdinalIgnoreCase)`, return `RedirectToPage(new { roleDashboard = Definition.Slug })` (the Recruitment pattern).
        - `Access = await accessService.ResolveAsync(User, ct)`; `!Access.Allowed` → Forbid.
      - Call it first in BOTH handlers.
      - `OnGetAsync(string roleDashboard, CancellationToken ct)`: authorize, `await LoadChoicesAsync(ct)`, build defaults:
        - Employment: DateOfJoining = Today, StatusId = PROBATION id, ProbationEndDate = Today+3 months, EmploymentTypeId = first EMPLOYMENT_TYPE.
        - `EmergencyContacts = [new()]`, `PrimaryEmergencyContact = 0`.
        - `IssueToken()`, then `Page()`.
      - `OnPostAsync(string roleDashboard, CancellationToken ct)`:
        1. Authorize.
        2. `Input.LoginAccount = null`.
        3. If `!TryConsumeToken()`, add a ModelState error: "This form was already submitted or has expired. Check the Employee List before adding this employee again." Then re-render.
        4. `if (!ModelState.IsValid) throw new EmployeeRuleException("Review the highlighted fields.")` inside the try.
        5. `var result = await creation.CreateAsync(Input, ct);`
        6. Set `TempData["SuccessMessage"] = $"{result.FullName} was added as {result.EmployeeNo}."` and `TempData["WarningMessage"] = result.Warning`.
        7. If `await navigation.GetModuleAccessAsync(User, "employee-list", ct) != null`, return `RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard = Definition.Slug, scope = "company", mode = "details", id = result.EmployeeId })`. Else `RedirectToPage(new { roleDashboard = Definition.Slug })`.
        8. `catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)`:
           - `db.ChangeTracker.Clear()`.
           - `ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : "The employee could not be saved because the data changed or conflicts with existing records. Nothing was saved; review and try again.")`.
           - `ShowDuplicateAcknowledgement = ex.Message == EmployeeCreationService.DuplicateIdentityMessage || Input.AcknowledgeDuplicate`.
           - Re-render.
      - Re-render path: `await LoadChoicesAsync(ct); IssueToken(); return Page();`. Input is kept as posted, including sensitive numbers, but is never logged.
      - Token helpers: `private static readonly object TokenGate = new();`
        - `IssueToken()`: `SubmissionToken = Guid.NewGuid().ToString("N")`; `cache.Set(Key(SubmissionToken), true, TimeSpan.FromHours(2))`.
        - `TryConsumeToken()`: return false if the token is blank or not 32 hex characters; otherwise, inside `lock (TokenGate)`, do `TryGetValue` + `Remove`.
        - `Key = $"add-employee-submit:{User.FindFirstValue(ClaimTypes.NameIdentifier)}:{token}"`.
      - Do not inject or use ILogger.
      Files: `c:\Users\user\Documents\work\HQHRMS-fukit\Pages\Dashboard\AddEmployee.cshtml.cs`
      Verify: main project build succeeds. The page model alone compiles; item 7 adds the view.

- [ ] 7. Create the AddEmployee view, its JS and its CSS.
      **`Pages/Dashboard/AddEmployee.cshtml`**: `@page "/Dashboard/{roleDashboard}/add-employee"`, `@model HrmsLogin.Pages.Dashboard.AddEmployeeModel`, `Layout = "_DashboardLayout"`, `ViewData["Title"] = "Add Employee"`, `ViewData["DashboardDefinition"] = Model.Definition`, `ViewData["CurrentModule"] = "add-employee"`.
      - Root: `div.dashboard-enter.company-page.setup-page.add-employee-page`.
      - Breadcrumb: Dashboard › Employee Management › New Employee › **Add Employee**.
      - `header.page-heading.company-page-heading` with `span.page-kicker` "New Employee". h1 "Add employee". p: "Create the complete employee record in one step. No login account is created." Right side: a `company-cancel-button` link "Employee list" to `/Dashboard/EmployeeList` (scope company).
      - TempData `SuccessMessage` renders as `company-alert success` (role="status"). `WarningMessage` renders as `company-support-note`.
      - Jump nav: `nav.add-employee-jump[aria-label="Form sections"]` with anchors `#employment`, `#personal`, `#contact`, `#statutory`, `#bank`, `#emergency`, `#family`. Same-page hash links are left to the browser by dashboard.js.
      - One `<form method="post" class="company-form add-employee-form" data-smooth-submit data-add-employee-form>` contains:
        - `<input type="hidden" asp-for="SubmissionToken">` and `<div asp-validation-summary="All" class="company-validation-summary" role="alert">`.
        - Seven `section.content-card.add-employee-card` with `id`s in the order above. Each has `header.company-card-header` (span kicker + h2) and a `div.company-form-grid` of `<label><span>Text <b>*</b></span><input asp-for=…/><span asp-validation-for=… class="field-validation-message"></span></label>`. Use `span-two` for addresses and notes.
      - Employment card:
        - Employee no.: readonly `<input value="Generated on save" readonly aria-readonly="true">` with NO name attribute.
        - Full name*; preferred name.
        - Branch* select with `data-branch-select`.
        - Position* select with `data-position-select`; options carry `data-branch-id`, `data-department`, `data-grade`.
        - Department and Job grade: readonly inputs with no name, `data-derived-department` and `data-derived-grade`, plus small text "From the selected position".
        - Superior select: first option "Company leader (no supervisor)" only when `!Model.HasTopLevelEmployee`, otherwise "Select supervisor" and the label shows *.
        - Date of joining*.
        - Employment type* select.
        - Status* select (`data-status-select`); options carry `data-status-code`.
        - Probation end date* (`data-status-field="PROBATION"`) and Confirmation date* (`data-status-field="CONFIRMED"`).
        - Basic salary* (`type="number" min="0.01" step="0.01"`), with the label "Basic salary (monthly, @Model.CurrencyCode)".
      - Personal card:
        - NRIC / passport no.* (text, autocomplete off, spellcheck false, maxlength 30, `pattern="[A-Za-z0-9-]{5,30}"`).
        - `@if (Model.ShowDuplicateAcknowledgement)` a `company-support-note` warning plus `label.recruitment-check` with `asp-for="Input.AcknowledgeDuplicate"`: "I reviewed the possible rehire / duplicate-identity warning."
        - Passport expiry, work pass type, work pass expiry, date of birth*.
        - Gender, race, religion, nationality and marital status selects (`<option value="">Not provided</option>` + `Model.Ref(...)`).
      - Contact card: personal email (type=email), mobile* (tel), home phone (tel), current address (textarea, span-two), a "Permanent address is the same as current address" checkbox (`Input.Contact.PermanentSameAsCurrent`, `data-same-address`), permanent address (textarea, `data-permanent-address`).
      - Statutory card: note "Optional. Saved encrypted." EPF, SOCSO, EIS and income tax (text, autocomplete off), tax residency select.
      - Bank card: note "Optional. If any field is filled, all three are required. Saved encrypted." Bank select (BANK), account holder, account number.
      - Emergency card: a repeatable list `div[data-repeat-list="EmergencyContacts"][data-repeat-max="30"]`.
        - It contains `div[data-repeat-rows]` with server-rendered `@for` rows and `<template data-repeat-template>`.
        - The template markup is identical to a row but uses raw `name="Input.EmergencyContacts[__index__].ContactName"` and `id="Input_EmergencyContacts___index____ContactName"`, with option lists rendered from `Model.Ref(...)`.
        - Each row is an `article.add-employee-row[data-repeat-row]` with a header ("Contact <span data-row-number>n</span>", remove button `button[type=button][data-repeat-remove]` with an aria-label) and a 3-column grid: name, relationship (RELATIONSHIP), phone, email, and a primary radio `<input type="radio" name="Input.PrimaryEmergencyContact" value="n">` labelled "Primary contact".
        - Below the rows: `button[type=button].dashboard-button.company-cancel-button[data-repeat-add]` "+ Add contact", and `span.visually-hidden[aria-live="polite"][data-repeat-status]`.
      - Family & background card: three repeatable lists built the same way.
        - Dependants: name, relationship, DOB, IC / passport (text, autocomplete off).
        - Education: institution, level (EDUCATION_LEVEL; first option `value=""` "Select…"), field of study, grade/CGPA, start year, end year.
        - EmploymentHistory: company, position, start, end, last salary, reason for leaving.
        - The h3 sub-headings are Dependants, Education and Previous employment. Rows are rendered from `Input.<List>` on re-render; there are no default rows.
      - Footer: `footer.add-employee-footer` with a Cancel link (Employee list) and `button.dashboard-button.company-primary-button[type=submit][data-add-employee-submit]` "Add employee".
      - Scripts: `@section Scripts { <script src="~/js/add-employee.js" asp-append-version="true"></script> }`.
      - Use `required` only on the always-required fields. The server is the authority.

      **`wwwroot/js/add-employee.js`**: plain ES5-style IIFE in the module-setup.js style, `"use strict"`.
      - Init guard: `var form = document.querySelector("[data-add-employee-form]:not([data-add-employee-ready])"); if (!form) return; form.dataset.addEmployeeReady = "true";`. dashboard.js re-runs page scripts after every smooth navigation, so the guard keeps it idempotent.
      - Features:
        1. Position change: fill the derived department and grade from the selected option's data attributes. On branch change, hide and disable positions whose `data-branch-id` is set and differs, and reset an invalid selection. Run once on init.
        2. Status change: show the `[data-status-field]` wrapper label matching the selected option's `data-status-code` and hide the others with the `hidden` attribute. Set `required` only on the visible date input. Do not disable inputs; the server ignores the date that does not apply to the chosen status.
        3. Same-address: when checked, copy current → permanent and make permanent `readOnly`; keep them in sync on current-address `input` events.
        4. Repeat lists:
           - Add: clone `template.content`, replace `__index__` in name, id and for attributes, append, renumber, focus the first field.
           - Remove: remove the row, then `reindex(list)`. For each row i, rewrite `name` with `/Input\.(\w+)\[(\d+|__index__)\]/ → "Input.$1[" + i + "]"`, `id`/`for` with `/Input_(\w+?)_(\d+|__index__)__/ → "Input_$1_" + i + "__"`, set `[data-row-number]` to i+1, and set the emergency radio `value` to i.
           - Disable the add button at `data-repeat-max` (30) rows.
           - Announce "Row added" / "Row removed" in `[data-repeat-status]`.
        5. Emergency primary: after add, remove or init, if no radio is checked and rows exist, check the first.
        6. Submit guard: a `submit` listener on the form. If `form.dataset.smoothSubmitting === "true" || form.dataset.addEmployeeSubmitting === "true"`, call `event.preventDefault()`. Else, when `!window.fetch` (native submit path), set `addEmployeeSubmitting` and disable the submit button in `setTimeout(…, 0)`. dashboard.js handles the fetch path by disabling the submitter and re-enabling it on failure.

      **`wwwroot/css/dashboard.css`**: append a block `/* Add Employee */` using only the existing tokens (`--dash-blue`, `--dash-ink`, `--dash-muted`, `--dash-border`, `--dash-surface`, `--dash-canvas`, `--dash-blue-soft`, `--dash-accent-border`, `--dash-amber`).
      - `.add-employee-jump`: flex, wrap, gap, pill links, sticky `top` with surface background and border.
      - `.add-employee-card`: margin-bottom 24px, `scroll-margin-top`.
      - `.add-employee-form .company-form-grid > *`: `min-width: 0`.
      - Derived readonly inputs use the `--dash-canvas` background.
      - `.add-employee-row`: border `1px solid var(--dash-border)`, radius 16px, padding 18px, margin 14px 0; header flex space-between.
      - `.add-employee-row .company-form-grid`: `repeat(3, minmax(0, 1fr))`.
      - `.add-employee-footer`: sticky bottom, flex end, gap 12px, surface background, top border.
      - Media queries: `@media (max-width: 1080px)` makes the row grid 2 columns. `@media (max-width: 760px)` makes `.add-employee-page .company-form-grid` and the row grid `1fr`, makes the jump nav horizontally scrollable (`overflow-x: auto; flex-wrap: nowrap`), turns the footer into stacked full-width buttons, and sets `.span-two` to `grid-column: auto`.
      - Respect `prefers-reduced-motion` (no new animations).

      Files: `c:\Users\user\Documents\work\HQHRMS-fukit\Pages\Dashboard\AddEmployee.cshtml`, `c:\Users\user\Documents\work\HQHRMS-fukit\wwwroot\js\add-employee.js`, `c:\Users\user\Documents\work\HQHRMS-fukit\wwwroot\css\dashboard.css`
      Verify:
      - Main project build succeeds (Razor compiles the view).
      - `node --check c:\Users\user\Documents\work\HQHRMS-fukit\wwwroot\js\add-employee.js` exits 0.
      - Reading the view, check that every posted name matches the input model's property paths (`Input.Employment.*`, `Input.Personal.*`, `Input.Contact.*`, `Input.Statutory.*`, `Input.Bank.*`, `Input.EmergencyContacts[i].*`, `Input.PrimaryEmergencyContact`, `Input.Dependants[i].*`, `Input.Education[i].*`, `Input.EmploymentHistory[i].*`, `Input.AcknowledgeDuplicate`, `SubmissionToken`).

- [ ] 8. Remove the add flow from Employee List and add the link and the "Still missing" list.
      **`Pages/Dashboard/EmployeeList.cshtml.cs`:**
      - Inject `AddEmployeeAccessService addEmployeeAccess` into the primary constructor. Add `public bool CanAddEmployee { get; private set; }` and `public IReadOnlyList<string> MissingRecords { get; private set; } = [];`.
      - In `ValidateAccessAsync`, after the company and team setup: `CanAddEmployee = !IsTeamScope && (await addEmployeeAccess.ResolveAsync(User, cancellationToken)).Allowed;`.
      - `OnGetAsync`: as the FIRST statement, `if (string.Equals(mode?.Trim(), "add", StringComparison.OrdinalIgnoreCase)) return RedirectToPage("/Dashboard/AddEmployee", new { roleDashboard });`. The new page resolves the slug and access itself. Delete the `SelectedMode == "add"` branch.
      - In the details branch, inside `if (CanViewSensitive && !IsTeamScope)` and only when `SelectedMode == "details"`, build MissingRecords:
        - "Bank account" if not `db.EmployeeBankAccounts.AnyAsync(b => b.EmployeeId == id && b.DeletedAt == null)`
        - "Statutory numbers" if not `db.EmployeeStatutoryProfiles.AnyAsync(s => s.EmployeeId == id && s.DeletedAt == null)`
        - "Emergency contact" if not `db.EmployeeEmergencyContacts.AnyAsync(c => c.EmployeeId == id)`
      - Delete `BuildNewInput()`.
      - `OnPostSaveAsync`: right after access validation, `if (!Input.Id.HasValue) return BadRequest();`, then `if (IsTeamScope || !CanEdit) return Forbid();`.
        - Remove `isNew` and the whole `if (isNew) { … }` creation branch. Keep the edit branch body as the only path.
        - Remove `if (isNew) lifecycle.OpenAssignment(...)`.
        - Make the audit `AuditAction.Update` / "Employee information updated." unconditional.
        - `SuccessMessage = $"{employee.FullName} was updated.";`.
        - In the catch, `SelectedMode = "edit"` and always reload `SelectedEmployee`.
        - Keep the existing ModelState removals for the edit fields.
        - Remove the now-unused `IsDuplicateEmployeeNumber` only if the compiler and IDE show it unused. It is already unused; leave it if unsure.
      - Leave `CanCreate` in place (AccessLabel uses it).

      **`Pages/Dashboard/EmployeeList.cshtml`:**
      - Replace the `@if (Model.CanCreate)` "+ Add employee" link with `@if (Model.CanAddEmployee) { <a class="dashboard-button company-primary-button" asp-page="/Dashboard/AddEmployee" asp-route-roleDashboard="@roleDashboard">+ Add employee</a> }`.
      - `editorOpen` becomes `Model.SelectedMode is "edit" or "details"`.
      - The editor condition becomes `@if (Model.SelectedMode == "edit")`. Drop the `editing` ternaries and use the edit texts.
      - Delete the `else { … branch/department/position/grade/supervisor/join-date selects … }` add-only block. Keep the hidden fields and the read-only note.
      - Change the Employee ID helper text to "Assigned when the employee was added."
      - Delete the whole `@section Scripts { … }` block. It only drove the removed add-only selects.
      - In the details aside, after the Previous employment panel: `@if (Model.MissingRecords.Count > 0) { <section class="employee-history-panel"><h3>Still missing</h3><ul>@foreach (var item in Model.MissingRecords) { <li>@item</li> }</ul></section> }`.
      - Editing is otherwise unchanged.
      Files: `c:\Users\user\Documents\work\HQHRMS-fukit\Pages\Dashboard\EmployeeList.cshtml.cs`, `c:\Users\user\Documents\work\HQHRMS-fukit\Pages\Dashboard\EmployeeList.cshtml`
      Verify:
      - Main project build succeeds.
      - The LifecycleCheck run from item 4 still passes. Its HttpChecks are compile-checked in item 9.
      - Confirm the text "No login account was created" no longer exists in `Pages/` (review step; the build plus tests are the real verification).

- [ ] 9. Update HttpChecks for the moved create route.
      In `Tools/LifecycleCheck/HttpChecks.cs`:
      - Remove `"/Dashboard/super-admin/employee-directory/company?mode=add"` from `paths`. Add a dedicated check: GET `/Dashboard/{slug}/employee-directory/company?mode=add` must return `302` with Location `/Dashboard/{slug}/add-employee`. Throw otherwise; print PASS.
      - Add a GET of `/Dashboard/{slug}/add-employee`. Expected allowed = `role is "SYSTEM_DEVELOPER" or "SUPER_ADMIN"` or (`navigation.GetModuleAccessAsync(principal, "add-employee")` has CanCreate && CanViewSensitive). If not allowed, expect 302/403 ("PASS add-employee denied"). If allowed:
        - Expect 200 with `dashboard-shell`.
        - Extract `__RequestVerificationToken` and `SubmissionToken`.
        - POST them with an empty `Input.Employment.FullName` → expect 200 containing `validation-summary-errors`. No record is saved.
        - POST without the anti-forgery token → expect 400.
        - Print PASS lines without page contents.
      - Do not run these checks (the app is not started in this task).
      Files: `c:\Users\user\Documents\work\HQHRMS-fukit\Tools\LifecycleCheck\HttpChecks.cs`
      Verify: `dotnet build c:\Users\user\Documents\work\HQHRMS-fukit\Tools\LifecycleCheck\LifecycleCheck.csproj -p:UseSharedCompilation=false` succeeds.

- [ ] 10. Update the documentation.
      In `docs/employee-lifecycle-and-recruitment.md`:
      - Add a section "## Add Employee (Part A)" covering:
        - Route, sidebar location (Employee Management → New Employee → Add Employee) and card order.
        - Required fields: the Employment block, identity number, date of birth, mobile.
        - Encryption of identity, statutory, bank and dependant IC values. The audit contains ids and counts only.
        - Duplicate-identity acknowledgement; headcount warning is non-blocking.
        - One transaction: if anything fails, nothing is saved.
        - No login account is created.
        - Double-submit protection, including the per-process token cache caveat.
      - Add "### Access": Access Right Setup + user groups (`role_module_permissions`, CanCreate AND CanViewSensitive on `add-employee`, checked on GET and POST). SYSTEM_DEVELOPER and SUPER_ADMIN are system accounts and always allowed on this page without user-group rights. The global SYSTEM_DEVELOPER navigation bypass is unchanged (visibility only). SUPER_ADMIN's sidebar link comes from the seeded rows.
      - Add "### Database": 031/032 contents. Defaults are HR_MANAGER and SUPER_ADMIN per active company plus the global template, plus ancestor view rows. The defaults are applied once via `ADD_EMPLOYEE_PERMISSIONS_V1`; existing or admin-changed rows are never overwritten. **The scripts were NOT run against the shared database**: back up, then run `./scripts/setup-database.sh`, or run `dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --project-dir "$PWD" --script Database/031_AddEmployeeModule.sql` followed by the same command for 032. Sign out and back in afterwards.
      - Add a short note that the add form was removed from Employee List: the "+ Add employee" button links to the new page, `?mode=add` redirects there, a POST without an Id is rejected, and the details view now shows "Still missing". The Employee List Create right still governs accepted-offer conversion.
      - Add "### Planned Part B (not implemented)": login account + user group + forced password change. Group-grant rule: compare per right; a granter may only assign a group whose every right they hold; SYSTEM_DEVELOPER can assign any group; only SYSTEM_DEVELOPER can assign the SYSTEM_DEVELOPER group. The shared default password concern is deferred to Part B.
      - Update the menu-pages table: Employee List no longer says "add". Add a row "New Employee | Add Employee". Replace manual checklist item 2 with an Add Employee test list:
        - SA, SD and HR access; a view-only group is denied on GET and POST.
        - Employee no. is generated.
        - Position derives department and grade.
        - Superior is required when a leader exists.
        - Probation and Confirmed date rules.
        - Salary > 0.
        - Identity format; duplicate warning and acknowledgement.
        - Bank all-or-nothing.
        - Emergency phone and single primary.
        - Add and remove rows up to 30; re-indexing survives a validation error.
        - "Same as current" address.
        - Double click and refresh-resubmit do not create two employees.
        - Success redirect, message and headcount warning.
        - "Still missing" list.
        - Small-screen layout.
        - Cross-company ids posted via devtools are rejected.
      - Mention the new LifecycleCheck cases in "Repeatable checks".
      - `README.md`: no change is required. It does not describe the Employee List add flow; it only links the guide. Leave it untouched unless item 10's review finds a reference.
      Files: `c:\Users\user\Documents\work\HQHRMS-fukit\docs\employee-lifecycle-and-recruitment.md`
      Verify: proofread for accuracy against the implemented code: route, slugs, messages, script names, version key.

- [ ] 11. Final verification sweep.
      - Run `dotnet build c:\Users\user\Documents\work\HQHRMS-fukit\HRMS.Login.csproj --no-restore -p:UseSharedCompilation=false`, then `dotnet build` of `Tools\LifecycleCheck\LifecycleCheck.csproj` and `Tools\DatabaseSetup\Hrms.DatabaseSetup.csproj`. All must show 0 errors and no new warnings.
      - `dotnet run --project c:\Users\user\Documents\work\HQHRMS-fukit\Tools\LifecycleCheck\LifecycleCheck.csproj -- "c:\Users\user\Documents\work\HQHRMS-fukit"` → all PASS, including the new Add Employee cases. Report the result verbatim (pass count or connection error).
      - `node --check c:\Users\user\Documents\work\HQHRMS-fukit\wwwroot\js\add-employee.js`.
      - `git -C c:\Users\user\Documents\work\HQHRMS-fukit status --short`. Confirm that only these files changed or were added: the planned files plus `.agents/`. Confirm nothing under the forbidden list changed: Recruitment*, Onboarding*, ForgotPassword/ResetPassword, RecruitmentService, UserAccessGroupService, NavigationPermissionService, DatabaseNavigationAccessMiddleware. Confirm no commits were made.
      - Clean up any temp files created during verification. LifecycleCheck's temp key directory is created by the tool itself under the system temp folder; leave it as the tool does.
      - In the final report, state explicitly: 031/032 were not executed and must be run by the user after a backup; HTTP checks and browser testing were not run because the app was not started; whether LifecycleCheck passed.
