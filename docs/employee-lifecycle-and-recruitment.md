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
- Accepted offers can be converted once. Conversion creates one employee, initial assignment and salary history, copies personal/statutory/background data, and links onboarding without creating a user account.
- Applications include structured Malaysian personal/address/statutory fields, education, employment history, referees and consent. Bank details, emergency contacts and dependants are collected at onboarding.
- New writes use transactions, concurrency checks and the existing audit writer. Applicant child changes use their versioned parent as the aggregate concurrency boundary; onboarding also checks the employee version.

The review's optional Phase 5 (approval for My Profile bank/identity changes) is not included. Leave, payroll, appraisal, password and login-flow redesign are not part of this update.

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
| Employee Directory | Employee List | Company employee search, add/edit/details, confirmation due, PDF export and lifecycle actions |
| Employment Management | Assignment / Transfer; Promotion; Department / Position Change | Shared Change Assignment workflow; moving position determines department/grade |
| Employment Management | Assignment History | Effective-dated assignment records |
| Employee Exit | Resignation / Termination; Exit Details | Notice, exit, reactivation and read-only exit records |
| My Team | Employee List; Assignment History | Reporting downline restricted to a linked employee |
| Recruitment | Job Vacancies; Candidates / Applicants; Interviews; Job Offers; Recruitment Records / Onboarding | Hiring through accepted-offer conversion and onboarding |
| HR Setup | Branch / Site; Department; Position; Job Grade | Prevent changes that invalidate occupied employee assignments |

Promotion and Department / Position Change deliberately share the assignment editor. They do not create separate employee records. Other sidebar modules such as Clearance and the standalone Employee Profile section pages are not newly completed workflows in this change.

### Navigation and appearance fixes

Accounts without an employee link no longer receive SELF or TEAM menu links. Direct requests to unavailable pages show an access explanation with HTTP 403 instead of redirecting through Login back to Dashboard. Company Employee List remains available according to saved company permissions. Old role URLs retain the requested module when redirected to the current role.

Directory filters use a compact confirmation checkbox with aligned actions. Lifecycle selectors use the standard cards, spacing and an initial empty state. Recruitment and onboarding reuse the setup typography, padded cards, responsive controls and smooth form submission. Sidebar selection and the company-switch return destination follow the displayed page.

Restart the running app after updating: adding the access page and changing cookie routing cannot be applied by .NET Hot Reload alone. Then refresh the browser to load the new JavaScript and styles.

Use an HR/admin account with the needed saved company/module permissions. Do not test exits or reassignments on real staff; use approved test data or a database copy.

1. **Company isolation:** sign in, select each assigned company, open Employee List and all five recruitment stages. Search and totals must belong only to that company. Paste an employee ID from the other company into a details URL: access must be rejected.
2. **Employee creation:** add an employee under an existing supervisor. The employee number is generated, not editable. Select a position and verify its department and grade. Try a foreign-company or self supervisor: saving must fail. No user account is created.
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

## Repeatable checks

From the repository root:

```bash
dotnet build --no-restore -p:UseSharedCompilation=false
dotnet run --project Tools/LifecycleCheck/LifecycleCheck.csproj -- "$PWD"
```

The integration check uses the configured HRMS database and wraps test business writes in a transaction that is rolled back, including its temporary account link. It verifies conversion, rollback of failed multi-record writes, encryption copying, onboarding, company boundaries, reporting cycles, stale versions, assignment history, protected setup records, final exit and reactivation. Number sequences may have normal gaps after testing. Prefer a staging database for repeated testing.

With the local app running, HTTP checks can also be run:

```bash
dotnet run --project Tools/LifecycleCheck/LifecycleCheck.csproj -- "$PWD" http://localhost:7248
```

HTTP checks are loopback-only. They create short-lived, in-memory test principals using existing role/company grants, never print or persist cookies, check GET/detail/create routes and rejected cross-company URLs, submit an intentionally invalid vacancy form, and verify anti-forgery rejection. They do not test passwords or change permissions. Database service tests prove successful writes; the manual checklist covers normal browser submission and visual acceptance.

Read-only schema/data checks can be run individually, replacing the filename with 028 or 030 as needed:

```bash
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --project-dir "$PWD" --script Database/026_VerifyEmployeeLifecycle.sql
```

## Deployment data protection

Keep `.data-protection` private and out of Git. Back up its key ring and `identity-index.key` together with the database; keep the same protection configuration across instances that process the same personal data. Do not regenerate keys to resolve a decryption error. New identity/statutory/bank values are protected using the existing ASP.NET Data Protection infrastructure; accepted-offer conversion copies stored ciphertext unchanged. Legacy blind indexes created with another algorithm/key cannot be assumed comparable and require an explicit migration before claiming comprehensive duplicate-identity detection.

The rollback test uses a separate temporary protection directory. A retained `identity-index.key.rollback-test-backup`, if present locally, is an earlier test-only recovery artifact, not a production key to restore.
