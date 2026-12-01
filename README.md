# HQ HRMS Login (.NET 10 Razor Pages)

<<<<<<< HEAD
Employee lifecycle and recruitment changes, database notes and the acceptance checklist are documented in [the implementation and testing guide](docs/employee-lifecycle-and-recruitment.md).

=======
>>>>>>> origin/hqhrms-upload
This is a focused, merge-ready authentication implementation for the existing SQL Server HRMS schema. It maps `dbo.users` directly and does **not** create a second users table.

## Database relationships used

- `dbo.users.employee_id` → `dbo.employees.id`
- `dbo.user_roles.user_id` → `dbo.users.id`
- `dbo.user_roles.role_id` → `dbo.roles.id`
- A primary, currently valid, active role is placed in the authentication cookie.
- `dbo.reference_values` / `dbo.reference_types` are used by the seed tool to find the existing active user status.

The mappings were checked against the connected HRMS database. In particular, `dbo.user_roles.valid_from` and `valid_until` are SQL `date` columns and are mapped as `DateOnly`; `dbo.user_roles` does not have a `deleted_at` column.

<<<<<<< HEAD
## Existing Microsoft SQL Server (recommended for this branch)

The setup script now uses the same `ConnectionStrings:HRMS` user secret as the web application. Configure it once from the repository folder, using straight quotation marks and your own SQL Server password:

```bash
dotnet user-secrets set "ConnectionStrings:HRMS" "Server=YOUR_SERVER,1433;Database=HRMS;User Id=YOUR_USER;Password=YOUR_PASSWORD;Encrypt=True;TrustServerCertificate=True" --project HRMS.Login.csproj
```

The project uses the stable user-secrets identifier `hqhrms-local-development` on every branch and clone. Each developer runs the command once on their own computer; the connection string remains outside Git and is shared by the web application and database setup tool.

Then install or update the HR and IT Setup database objects and start the website:

```bash
./scripts/setup-database.sh
./scripts/verify-system-setup.sh
dotnet run
```

Open `http://localhost:7248/Login`. The installer does not print or commit the connection string. It refuses to automatically convert a remote legacy string-ID database; back up that database and run the supplied conversion explicitly if the guard reports that condition.

`verify-system-setup.sh` is a read-only functional check. It compiles the application, confirms that all five IT Setup and six HR Setup pages have their required database handlers, and validates their schema, routes, permission invariants, and safe system-parameter records against the configured database.

## One-command Docker development database
=======
## One-command development database
>>>>>>> origin/hqhrms-upload

The repository includes the complete bigint SQL Server schema and the same development data used by the current application: two companies, fourteen employees, the five role accounts, role assignments, reference data, and the existing recruitment and appraisal examples. Passwords are stored only as ASP.NET Core hashes.

Docker is the simplest setup for a teammate pulling this branch:

1. Create a private local environment file and choose a strong local SQL Server password:

   ```bash
   cp .env.example .env
   # Edit MSSQL_SA_PASSWORD in .env. The .env file is ignored by Git.
   ```

2. Create/start SQL Server and install or upgrade the database:

   ```bash
<<<<<<< HEAD
   ./scripts/setup-database.sh --docker
=======
   ./scripts/setup-database.sh
>>>>>>> origin/hqhrms-upload
   ```

   The setup is repeatable. It creates only missing objects/data, upgrades legacy string identifiers when found, validates every relationship, and does not replace a populated database. It uses the `hqhrms-sqlserver` container and port `1434` by default; both can be changed in `.env`.

3. Configure the application connection for the current terminal. Use the password selected in `.env`:

   ```bash
   export ConnectionStrings__HRMS='Server=localhost,1434;Database=HRMS;User Id=sa;Password=YOUR_LOCAL_PASSWORD;Encrypt=True;TrustServerCertificate=True'
   ```

4. Start the application:

   ```bash
   dotnet run
   ```

The same installer can target an already-running SQL Server container, including the local VS Code MSSQL `Test_Server` container:

```bash
export MSSQL_SA_PASSWORD='YOUR_LOCAL_PASSWORD'
export HRMS_SQL_CONTAINER='Test_Server'
export HRMS_DATABASE='HRMS'
<<<<<<< HEAD
./scripts/setup-database.sh --docker
=======
./scripts/setup-database.sh
>>>>>>> origin/hqhrms-upload
```

The database sources are:

- `Database/001_ConvertStringIdsToBigInt.sql` — transactional, repeatable legacy migration.
- `Database/002_BaselineSchema.sql` — complete idempotent bigint schema.
- `Database/003_DevelopmentSeed.sql` — current development data; runs only when companies and users are empty.
- `Database/004_VerifyDatabase.sql` — bigint/FK/data integrity checks.
<<<<<<< HEAD
- `Database/BranchSiteSupport.sql` — repeatable extension of the existing `dbo.branches` table for the Branch / Site master page.
- `Database/DepartmentSupport.sql` — repeatable extension of the existing `dbo.departments` table for the Department master page.
- `Database/PositionSupport.sql` — repeatable extension of the existing `dbo.positions` table for the Position master page.
- `Database/JobGradeSupport.sql` — repeatable extension and safe hierarchy alignment for the Job Grade master page.
- `Database/ReferenceDataSupport.sql` — repeatable extension and uniqueness enforcement for the generic HR Reference Data master.
- `Database/005_ModuleSetup.sql` — repeatable IT Setup module tree, action capabilities, and audit metadata.
- `Database/006_NavigationPermissions.sql` — repeatable role/module grants used by the shared sidebar and direct-page authorization.
- `Database/007_VerifyItSetup.sql` — read-only integrity checks for the IT Setup and navigation permission schema.
- `Database/010_VerifySystemSetup.sql` — read-only integrity checks covering every implemented IT and HR System Setup page.
- `Database/019_SystemParameterInheritance.sql` — makes company parameters inherit Global values until an explicit company override is saved.
- `Database/020_VerifySystemParameterInheritance.sql` — verifies the inheritance marker and override column.
- `Database/021_SystemAdministrationAndCompanyContext.sql` — replaces the switchable Global workspace with SYSTEM/COMPANY page ownership and separate ORGANIZATION/COMPANY/TEAM/SELF data scopes.
- `Database/022_VerifySystemAdministrationAndCompanyContext.sql` — verifies the final page ownership, data scope, and legacy-flag removal.
- `Database/045_RemoveRetiredModuleAccess.sql` — preserves access on the surviving Employee List/lifecycle pages, removes obsolete permission rows, and soft-deletes retired duplicate modules so Module Setup, Access Right Setup, and the sidebar share one catalogue.
- `Database/046_VerifyModuleAccessAlignment.sql` — verifies the four Employee Management pages, retired-module cleanup, route uniqueness, and access/sidebar alignment.
- `Database/208_UseEmployeeListCreatePermission.sql` — retires the redundant Add employee action if present. **Employee List → Create** controls Add employee and Import Excel in the company workspace. Existing Create grants are preserved.
- `Database/209_Communications.sql` — installs Communications, Announcements and Circulars in Module Setup, with employee view access for existing company groups. Configure publisher rights under **Access Right Setup**. Create adds drafts, Edit modifies drafts, Approve publishes or queues email, and Delete archives. Announcement templates are managed by **Super Admin** (Master Admin). Bulk email uses each recipient company’s SMTP settings and `Notifications:PublicBaseUrl`.
- `Database/211_CommunicationAudienceAndAcknowledgements.sql` — adds department targeting and acknowledgement timestamps. Apply before deploying the updated Communications pages. Existing company-wide audiences are preserved.
- `Database/047_SharedDataProtectionKeys.sql` / `048_VerifySharedDataProtectionKeys.sql` — stores the application key ring in HRMS so encrypted global settings work on every app instance.
- `Database/049_SharedFormSubmissionTokens.sql` / `050_VerifySharedFormSubmissionTokens.sql` — provides atomic, cross-instance one-time Add Employee submission protection.
- `Database/053_ConsolidateRecruitmentMenu.sql` / `054_VerifyConsolidateRecruitmentMenu.sql` — merges the five recruitment links and permissions into one Recruitment Management page while retaining the workflow tabs.
- `Database/079_RecruitmentApplicationScreening.sql` / `080_VerifyRecruitmentApplicationScreening.sql` — adds the protected public application and structured screening lifecycle, including Shortlisted and On Hold stages.

## System Administration and company context

A signed-in session always contains a real, authorised company. Users with more
than one assignment choose or switch company; single-company users enter directly.
System Administration pages remain available while that company is selected and
use organisation-level permissions. Operational pages use company-specific
permissions and data. SELF and TEAM remain backend data boundaries rather than
fake workspace choices, and direct requests are checked on the server.

System parameters use Global defaults with optional company overrides. A Global
change immediately affects every company still marked “Inherited from Global”.
Editing a value inside a company creates an explicit override; “Reset to Global”
removes that precedence without duplicating or exposing secure server settings.
=======
- `Database/006_PayrollModuleSchema.sql` — payroll runs, items, payslips and setup tables.
- `Database/BranchSiteSupport.sql` — repeatable extension of the existing `dbo.branches` table for the Branch / Site master page.
>>>>>>> origin/hqhrms-upload

## Demonstration logins

The five role accounts are included by `003_DevelopmentSeed.sql`. Every one uses `Demo!Pass123`:

| Role | Email |
| --- | --- |
| System Developer | `system.developer@hrms.local` |
| Super Admin | `super.admin@hrms.local` |
| HR Manager | `hr.manager@hrms.local` |
| Manager / Supervisor | `manager.supervisor@hrms.local` |
| Employee | `employee@hrms.local` |

To repair or recreate only these accounts in an existing populated database, the password must be supplied through an environment variable and is hashed by ASP.NET Core before `SaveChanges`:

```bash
export HRMS_DEMO_ACCOUNTS_PASSWORD='Demo!Pass123'
dotnet run -- --seed-role-demo-accounts
unset HRMS_DEMO_ACCOUNTS_PASSWORD
```

The command reuses existing roles and gives each account exactly one primary role. Internal primary and foreign keys are generated as plain `bigint` values by SQL Server sequences.

## Identifier standard

- Every internal primary-key `id`, every declared FK to an `id`, and internal user/audit reference is `bigint` (`1`, `2`, `3`, ...). Prefixes are not stored or computed for internal identifiers.
- `employee_no`, `application_no`, `offer_no`, `onboarding_no`, and `vacancy_code` remain business-facing text values without zero-padding.
- `dbo.sp_next_hrms_business_number` allocates those five values atomically through `dbo.business_number_counters`, scoped by company, year/prefix, or position abbreviation as applicable.
- The migration preserves relationships by mapping the former string IDs deterministically in one transaction. Always take a verified backup before applying it to another live database.

## Security behavior

- ASP.NET Core cookie authentication; no credentials or login state in local storage.
- `PasswordHasher<UserAccount>` verifies and hashes passwords using ASP.NET Core's versioned PBKDF format.
- Generic invalid-credential response prevents email enumeration.
- Inactive, soft-deleted, and locked users cannot sign in.
- Failed password attempts increment `failed_login_attempts`; the configured threshold sets `locked_at`.
- Successful login resets the failure count and updates `last_login_at` and `last_login_ip`.
- Claims include user ID, employee ID (when present), email, role code, and role name.
- `/Dashboard` is protected with `[Authorize]` and anonymous requests are redirected to `/Login`.
- Accounts with `must_change_password = 1` can only reach `/ChangePassword`, `/Logout` and static files until they choose their own password.

## New employee passwords

Add Employee creates the employee and matching login account in one transaction. The account starts with a **random password nobody knows** (a hash of 32 random bytes) and `must_change_password = 1`, so no shared or default password can sign in. **After** that transaction commits, a setup link valid for **48 hours** is emailed to the account's **login email**, read from `dbo.users`. The employee opens it, chooses a password (12+ characters with uppercase, lowercase, number and symbol) and can then sign in. A failed send never undoes the employee; Add Employee then warns HR.

- The login email must be present, well formed (with a dotted domain) and not used by any other account, including soft-deleted ones.
- **Resend setup link** on the Login account card of Employee List (for HR with Employee List edit rights, and login administrators) sends a fresh 48-hour link to the same login email. It only appears for active accounts that have never set a password (`password_changed_at` is empty).
- Recruitment conversion creates its account the same way; its queued welcome email now also goes to the login email, with a 48-hour link.
- The old **Default New User Password** setting (System Parameter Setup ? Global defaults, `security.default_new_user_password`, `Onboarding:DefaultPassword`) is no longer used to create accounts. It is still present and can be removed in a later change. **Accounts created before this change and never updated still carry that shared password**; send them a setup link or have them use Forgot password.
- Email delivery uses the existing `Recruitment:Smtp:*` keys and `Recruitment:PublicBaseUrl`. Tokens, links and passwords are never logged.

To configure recruitment email locally on macOS, open the VS Code terminal at the repository root and run:

```bash
bash ./scripts/configure-recruitment-email.sh
```

The script prompts for the mailbox address, password, and the externally reachable HTTPS URL of the deployed HRMS. Password input is hidden, and the values are stored outside the repository using .NET user secrets. Do not use `localhost` for candidate links: on a recipient's laptop, `localhost` means that recipient's own computer. Candidates need only a web browser, but the HRMS server must be deployed and reachable at the configured HTTPS URL. Restart the application after changing these settings.

Candidate documents are stored outside `wwwroot`, checked by file signature, size and content type, and served only through the authorized download endpoint. Production should configure `Recruitment:Files:ScannerPath` to a malware scanner such as `clamscan`. Development may use the explicit validation-only fallback in `appsettings.Development.json`; production remains fail-closed when no scanner is available.

New candidate uploads are also persisted in the existing HRMS database (`dbo.recruitment_stored_files`) so another HRMS server sharing that database can restore them into its private local cache. Apply `Database/083_RecruitmentSharedDocumentStorage.sql` and verify with `Database/084_VerifyRecruitmentSharedDocumentStorage.sql` before using the merged application. To rehearse only this additive change: `dotnet run --project Tools/DatabaseSetup -- --shared-documents-only --rehearse`; omit `--rehearse` to apply it. Historical local-only documents remain supported but are not automatically migrated; retain the original private document directory when moving a server. Browser preview supports scanned PDF/JPG/PNG; other permitted documents are downloaded.

`Recruitment:RequireFillUpBeforeInterview` defaults to `true`, preserving the employee fill-up and HR review stage before interview scheduling. Set it to `false` only if your recruitment policy permits scheduling directly from Shortlisted. Both the UI and server validation follow this setting; the fill-up form remains available in either workflow.

## Forgot Password

`/ForgotPassword` asks for the login email only and always answers "If this account exists, a reset link has been sent to the email address on file."

1. If the email belongs to an active, non-deleted account, a single-use token (60 minutes) is created and the link is emailed to the login email stored on that account. The typed address is only used to find the account.
2. Unknown, inactive and throttled addresses get the identical answer. Every answer takes at least `Authentication:ForgotPasswordMinimumResponseMilliseconds` (default 1500) so response time does not reveal whether an account exists.
3. Limits: 10 submissions per client IP per 15 minutes (ASP.NET Core rate limiter policy `password-reset`, also applied to `/ResetPassword`) and 3 requests per email per 15 minutes (`PasswordResetThrottle`). Behind a reverse proxy, list its IP in `ForwardedHeaders:KnownProxies` so the real client IP is used; by default only a loopback proxy is trusted.
4. `/ForgotPassword` and `/ResetPassword` send `Referrer-Policy: no-referrer`.

`/ResetPassword` consumes the token with one conditional database update, so parallel requests cannot both succeed. A reset never lifts a lock (`locked_at`), and it ends the account's other sessions: the sign-in cookie carries the account's `password_changed_at` and is rejected once that value changes.
## Login interactions

- The left panel contains exactly three slides and advances every five seconds. Clicking a dot changes slides and restarts the timer.
- The progress rail begins at checkpoint 1, moves to checkpoint 2 only when both a valid email and password are present, and reserves checkpoint 3 for a successful server authentication response. The final point shows a green pulse/check effect before redirecting to the dashboard.
- Desktop dimensions use capped, viewport-aware sizing so the complete third slide and all three dots remain visible on normal laptop and fullscreen displays.
- Entrance transitions use short fades, upward movement, and a restrained illustration scale. `prefers-reduced-motion` disables automatic motion.

## Role-specific dashboards

Successful sign-in creates the role claim from the primary, currently valid `dbo.user_roles` record and redirects to one of these protected routes:

- `/Dashboard/system-developer`
- `/Dashboard/super-admin`
- `/Dashboard/hr-manager`
- `/Dashboard/manager-supervisor`
- `/Dashboard/employee`

`Services/DashboardNavigation.cs` is the role/menu catalogue based on the supplied HRMS access matrix. Each menu link opens a protected placeholder at `/Dashboard/{role}/module/{page}`. Both the role landing page and module handler compare the URL to the authenticated role, so typing another role's route does not grant access.

The shared dashboard layout provides the collapsible/mobile sidebar, module search, profile menu and sign-out action. The current role's menu groups are rendered server-side; hidden links are not treated as authorization. As real modules are added, keep the page-level role/policy checks and replace individual placeholders with their production Razor Pages.

## Global colour themes

<<<<<<< HEAD
The System Developer dashboard includes a protected theme picker in the header with Blue, Green, Brown and Black presets plus a coordinated custom-colour palette and native colour picker. Blue is the original fallback default and the four presets keep their original colour values. A selection, including the custom accent when used, is saved as the global `ui.theme` value in the existing `dbo.system_settings` table and is applied to all role dashboards and anonymous authentication pages. The picker and its POST endpoint are restricted to the `SYSTEM_DEVELOPER` role.

## IT Setup and database-driven access

The merged IT Setup provides Module Setup, User Group Setup, Access Right Setup, and User Access Group Setup. The earlier Menu Setup concept is intentionally consolidated into Module Setup, which owns the module hierarchy, page route, ordering, status, supported actions, and sensitivity metadata.

`Navigation:DatabaseDriven` is enabled by default. The shared sidebar and protected HR/IT pages resolve visibility from `dbo.modules` and `dbo.role_module_permissions`; changing a group's access therefore affects the wider system, not only the Access Right screen. Existing role checks remain as an additional business-level gate, and System Developer retains the configured technical-support bypass.

Active top-level PAGE rows render as direct workspace links. Active top-level GROUP rows are containers only and appear when they contain at least one accessible page; HRMS does not generate Overview pages. Child pages and section groups are derived recursively from the same module tree. Module create, rename, move, activate/deactivate, delete, and access-right saves invalidate the navigation cache immediately; no C# menu entry is required for a newly configured module.

Run `./scripts/setup-database.sh` after pulling this branch. It installs the IT Setup schema and seed permissions after the shared HRMS seed, then validates both the core database and the IT navigation relationships. Database credentials are never committed: configure them through `.env`, an environment variable, or ASP.NET Core user secrets.

## Page ownership and data scope

Each module has independent metadata for where it belongs and what data it may read:

- `workspace_scope = SYSTEM` uses organisation permission rows (`company_id IS NULL`) and appears under System Administration.
- `workspace_scope = COMPANY` uses the active company's permission rows; there is no fallback to global permission templates at runtime.
- `data_scope` is one of `ORGANIZATION`, `COMPANY`, `TEAM`, or `SELF` and is enforced by the relevant backend service/query.

Access Right Setup edits SYSTEM permissions and current-company permissions in one matrix. Company Access Setup grants named companies to individual users; user groups no longer grant blanket cross-company entry. System Parameter Setup provides **Global defaults** and **Current company** tabs inside the page, while the session remains in a real company.

## Company master

`System Administration -> Company` is the organisation directory. It reuses `dbo.companies` and the existing `dbo.seq_companies` sequence.

- Roles granted the Company module's organisation-level create/edit rights can view and manage their authorised companies.
=======
The System Developer dashboard includes a protected theme picker in the header with Blue, Green, Brown and Black presets. Blue is the original default. A selection is saved as the global `ui.theme` value in the existing `dbo.system_settings` table and is immediately applied to all role dashboards and anonymous authentication pages. The picker and its POST endpoint are restricted to the `SYSTEM_DEVELOPER` role.

## Company master

`HR Setup -> Company` is implemented for System Developer, Super Admin, and HR Manager. It reuses `dbo.companies`, the existing `dbo.seq_companies` sequence, and the role claims created during sign-in.

- Super Admin and HR Manager can view, add, edit, activate, and deactivate companies.
>>>>>>> origin/hqhrms-upload
- System Developer has technical support/read-only access.
- Company codes are unique, and new primary keys are database-generated `bigint` values.
- The company logo is a link (absolute `http`/`https` URL, up to 500 characters) to an image hosted elsewhere; files are no longer uploaded.
- Search, status filtering, company-type filtering, details, audit dates, validation, and optimistic concurrency are included.

The page runs the same idempotent schema extension contained in `Database/CompanyMasterSupport.sql`. It only adds missing nullable master-data columns to the existing `dbo.companies` table; it does not create another company table.

## Branch / Site master

`HR Setup -> Branch / Site` reuses `dbo.branches`, `dbo.companies`, `dbo.employees`, and `dbo.seq_branches`.

- Super Admin has full access and HR Manager can view/manage sites.
- System Developer has technical support/read-only access.
- Manager / Supervisor sees only the site assigned through their authenticated employee record's `branch_id`.
- Company choices come from existing company records; site managers must be active employees of the selected company.
- Search, company/status filtering, details, add/edit, activate/deactivate, duplicate code validation, audit dates, and optimistic concurrency are included.

`Database/BranchSiteSupport.sql` adds only missing nullable site-master columns and an optional manager foreign key to the existing `dbo.branches` table. It is idempotent and is run by `scripts/setup-database.sh`; it never creates a second branch table.
<<<<<<< HEAD

## Department master

`HR Setup -> Department` reuses `dbo.departments`, `dbo.companies`, `dbo.branches`, `dbo.employees`, and `dbo.seq_departments`.

- Super Admin and HR Manager can view, add, edit, activate, and deactivate departments.
- System Developer has technical support/read-only access.
- Manager / Supervisor sees only the department assigned through the authenticated employee record's `department_id`.
- Company and Branch / Site choices come from the existing HR Setup records. Parent departments and department heads are limited to the selected company and site.
- Search, company/site/status filtering, optional hierarchy, details, duplicate-code validation, audit dates, cycle prevention, and optimistic concurrency are included.

`Database/DepartmentSupport.sql` adds only the missing `branch_id`, `description`, and `effective_date` fields plus the branch foreign key to the existing `dbo.departments` table. Existing rows are matched to their current employee or company site where possible. It is idempotent and is run by `scripts/setup-database.sh`; it never creates a second department table.

## Position master

`HR Setup -> Position` reuses `dbo.positions`, `dbo.departments`, `dbo.job_grades`, `dbo.company_job_grades`, `dbo.reference_values`, and `dbo.seq_positions`.

- Super Admin and HR Manager can view, add, edit, activate, and deactivate positions.
- System Developer has technical support/read-only access, while Manager / Supervisor has view-only access.
- Departments come from the Department master. Job Grades are limited to grades configured for the selected department's company.
- Employment Category uses the existing `EMPLOYMENT_TYPE` reference values.
- The optional Reports To Position relationship supports a reporting hierarchy and rejects direct or indirect cycles.
- Search, department/job-grade/status filtering, details, duplicate-code validation, headcount limits, current occupancy, audit dates, and optimistic concurrency are included.

`Database/PositionSupport.sql` adds only the missing employment-category, job-description, and minimum-headcount fields to the existing `dbo.positions` table. The existing `headcount_limit` field remains the maximum headcount. Existing positions are assigned the active Full Time employment category where available. The script is idempotent and never creates a second position table.

## Job Grade master

`HR Setup -> Job Grade` reuses `dbo.job_grades` and the existing `dbo.company_job_grades` salary/availability relationship.

- Super Admin and HR Manager can view, add, edit, activate, and deactivate Job Grades.
- Manager / Supervisor and System Developer have view-only access appropriate to their roles.
- Grades are always sorted by Grade Level and are searchable by code, name, or description.
- Minimum and maximum salary are optional and are saved to the selected company's existing `company_job_grades` assignment, so a salary band is never accidentally written across companies.
- Duplicate Grade Codes, invalid salary ranges, and concurrent edits are rejected.

`Database/JobGradeSupport.sql` adds only the missing description field. When it detects the exact untouched G1-G7 demonstration hierarchy, it safely aligns it to the requested Malaysian corporate structure (`E4`, `E3`, `E2`, `E1`, `M3`, `M2`, `M1`, `SM`) and keeps current Position and Employee grade assignments consistent. Custom grade structures are never overwritten.

## HR Reference Data master

`HR Setup -> HR Reference Data` reuses the existing `dbo.reference_types` and `dbo.reference_values` generic lookup structure. It does not create a table for every dropdown.

- Super Admin and HR Manager can view, add, edit, activate, and deactivate reference values.
- System Developer has technical support/read-only access.
- Values can be searched and filtered by Reference Type and status, and are sorted by Reference Type then Display Order.
- Reference Codes are unique inside their Reference Type. System-owned codes and types are protected during editing so existing module integrations remain stable.
- The generic values are ready for Employee Management and other module dropdowns.

`Database/ReferenceDataSupport.sql` adds only the missing value-description column, reconciles existing sequences, and enforces the per-type code uniqueness rule on the existing table.
=======
>>>>>>> origin/hqhrms-upload
