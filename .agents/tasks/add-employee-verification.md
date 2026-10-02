# Add Employee Part A: verification evidence

Iteration: first. There was no `add-employee-review.json` when the work started. No commits were made. No worktree was used.

## Not run (by design)

- `Database/031_AddEmployeeModule.sql` and `Database/032_VerifyAddEmployeeModule.sql` were **not executed** against any database. The user must back up the database and run them (see docs/employee-lifecycle-and-recruitment.md → Add Employee → Database).
- The web app was not started, so HTTP checks (`Tools/LifecycleCheck ... http://localhost:...`) and browser testing were not run. The HttpChecks code was updated and compiles.
- 031/032 were reviewed by reading only against the 007 invariants (PAGE has a slug, GROUP has none, unique slug, no orphans, no right without view, rights within the supports_* flags) and the 021 CHECK constraints (workspace_scope SYSTEM/COMPANY; data_scope ORGANIZATION/COMPANY/TEAM/SELF). Both new rows use COMPANY/COMPANY. The page rows grant only view/create/view_sensitive on a module with supports_create=1 and is_sensitive=1. Ancestor rows are view-only. There are no UPDATE or DELETE statements, and no SYSTEM_DEVELOPER rows.

## Commands and results

| Command | Result |
| --- | --- |
| `dotnet build HRMS.Login.csproj --no-restore --no-incremental -p:UseSharedCompilation=false` | Build succeeded, 0 warnings, 0 errors (Razor views compiled, including AddEmployee.cshtml) |
| `dotnet build Tools/LifecycleCheck/LifecycleCheck.csproj -p:UseSharedCompilation=false` | Build succeeded, 0 warnings, 0 errors |
| `dotnet build Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -p:UseSharedCompilation=false` | Build succeeded, 0 warnings, 0 errors |
| `node --check wwwroot/js/add-employee.js` | exit 0 |
| `dotnet run --project Tools/LifecycleCheck/LifecycleCheck.csproj --no-build -- "c:\Users\user\Documents\work\HQHRMS-fukit"` | exit 0. It connected to the configured HRMS database. 72 PASS, 0 SKIP, ending with "All integration checks passed." |

The baseline main build before any change was also green (0 warnings, 0 errors).

## LifecycleCheck output (final run, verbatim)

```
PASS model mapping JobVacancy
PASS model mapping JobApplication
PASS model mapping JobOffer
PASS model mapping OnboardingCase
PASS model mapping ApplicantPersonalDetail
PASS model mapping ApplicantStatutoryInfo
PASS model mapping ApplicantDeclaration
PASS model mapping ApplicantEducation
PASS model mapping ApplicantEmploymentHistory
PASS model mapping ApplicantReference
PASS model mapping ApplicationInterview
PASS model mapping EmployeeEducation
PASS model mapping EmployeeEmploymentHistory
PASS model mapping EmployeeSalaryHistory
PASS model mapping EmployeeExit
PASS model mapping EmployeeChangeHistory
PASS model mapping EmployeePersonalProfile
PASS model mapping EmployeeContactDetail
PASS model mapping EmployeeStatutoryProfile
PASS model mapping EmployeeBankAccount
PASS model mapping EmployeeEmergencyContact
PASS model mapping EmployeeDependent
PASS failed multi-record application rejected
PASS partial application writes rolled back
PASS conversion creates one employee
PASS initial assignment created
PASS offer salary copied
PASS education copied
PASS employment history copied
PASS onboarding linked
PASS identity ciphertext copied unchanged
PASS duplicate conversion blocked
PASS incomplete onboarding blocked
PASS onboarding bank saved encrypted
PASS onboarding completed with required records
PASS stale row version blocked
PASS self supervisor blocked
PASS cross-company employee blocked
PASS cross-company supervisor blocked
PASS team downline includes hire
PASS reporting cycle blocked
PASS assignment change closes prior history and opens one row
PASS deactivating occupied position blocked
PASS exit derives inactive state
PASS final exit disables linked login
PASS disabled login cannot retain company access
PASS exit closes assignment
PASS reactivation opens exactly one assignment
PASS rehire does not silently re-enable login
PASS add employee creates one employee with a generated number
PASS add employee opens exactly one assignment
PASS add employee salary history saved
PASS identity stored as ciphertext with blind index
PASS contact details saved
PASS statutory numbers encrypted
PASS bank account saved encrypted with last 4
PASS one primary emergency contact
PASS dependant saved with encrypted IC
PASS education and previous employment saved
PASS audit metadata excludes identity, statutory and bank numbers
PASS invalid education reference rejected
PASS invalid bank reference rejected
PASS failed add employee leaves no partial rows
PASS cross-company branch rejected
PASS cross-company position rejected
PASS cross-company superior rejected
PASS cross-company reference value rejected
PASS duplicate identity requires acknowledgement
PASS acknowledged duplicate identity saved
PASS login account request rejected in Part A
PASS partial bank details rejected
PASS test records rolled back
All integration checks passed. Test transactions were rolled back; SQL sequences may contain normal gaps.
```

How the new cases map to the task's item 6:

- (a) Full create: the "add employee …" lines through "audit metadata excludes …". The personal profile stores ciphertext, not the plaintext bytes, and has a 32-byte blind index. The bank row keeps last4 = 7890. The audit JSON contains none of the identity, EPF, SOCSO, bank or dependant IC values.
- (b) Late failure: the invalid education and invalid bank references are rejected after the employee insert. The employee, personal-profile and contact-detail counts are unchanged.
- (c) Cross-company: branch, position, superior and a company-specific RELATIONSHIP reference value from another company are rejected. The reference value was created inside the rolled-back transaction.
- (d) Duplicate identity: without acknowledgement it throws exactly `EmployeeCreationService.DuplicateIdentityMessage`. With acknowledgement it saves, and two profiles share the blind index.
- (e) A login-account (Part B) request is rejected. A partial bank entry is rejected.

All Add Employee test data was created inside a separate Serializable transaction (`tx2`) that is always rolled back. 031 was not run; the cases do not need the module rows.

## Forbidden-file check

`git status --short` shows no changes to ForgotPassword/ResetPassword, Recruitment*, Onboarding*, `Services/RecruitmentService.cs`, `Services/UserAccessGroupService.cs`, `Services/NavigationPermissionService.cs` or `Services/DatabaseNavigationAccessMiddleware.cs`. "No login account was created" no longer appears under `Pages/`.
