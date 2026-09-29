# HQ HRMS Login (.NET 10 Razor Pages)

This is a focused, merge-ready authentication implementation for the existing SQL Server HRMS schema. It maps `dbo.users` directly and does **not** create a second users table.

## Database relationships used

- `dbo.users.employee_id` → `dbo.employees.id`
- `dbo.user_roles.user_id` → `dbo.users.id`
- `dbo.user_roles.role_id` → `dbo.roles.id`
- A primary, currently valid, active role is placed in the authentication cookie.
- `dbo.reference_values` / `dbo.reference_types` are used by the seed tool to find the existing active user status.

The mappings were checked against the connected HRMS database. In particular, `dbo.user_roles.valid_from` and `valid_until` are SQL `date` columns and are mapped as `DateOnly`; `dbo.user_roles` does not have a `deleted_at` column.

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

The repository includes the complete bigint SQL Server schema and the same development data used by the current application: two companies, fourteen employees, the five role accounts, role assignments, reference data, and the existing recruitment/onboarding/appraisal examples. Passwords are stored only as ASP.NET Core hashes.

Docker is the simplest setup for a teammate pulling this branch:

1. Create a private local environment file and choose a strong local SQL Server password:

   ```bash
   cp .env.example .env
   # Edit MSSQL_SA_PASSWORD in .env. The .env file is ignored by Git.
   ```

2. Create/start SQL Server and install or upgrade the database:

   ```bash
   ./scripts/setup-database.sh --docker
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
./scripts/setup-database.sh --docker
```

The database sources are:

- `Database/001_ConvertStringIdsToBigInt.sql` — transactional, repeatable legacy migration.
- `Database/002_BaselineSchema.sql` — complete idempotent bigint schema.
- `Database/003_DevelopmentSeed.sql` — current development data; runs only when companies and users are empty.
- `Database/004_VerifyDatabase.sql` — bigint/FK/data integrity checks.
- `Database/BranchSiteSupport.sql` — repeatable extension of the existing `dbo.branches` table for the Branch / Site master page.
- `Database/DepartmentSupport.sql` — repeatable extension of the existing `dbo.departments` table for the Department master page.
- `Database/PositionSupport.sql` — repeatable extension of the existing `dbo.positions` table for the Position master page.
- `Database/JobGradeSupport.sql` — repeatable extension and safe hierarchy alignment for the Job Grade master page.
- `Database/ReferenceDataSupport.sql` — repeatable extension and uniqueness enforcement for the generic HR Reference Data master.
- `Database/005_ModuleSetup.sql` — repeatable IT Setup module tree, action capabilities, and audit metadata.
- `Database/006_NavigationPermissions.sql` — repeatable role/module grants used by the shared sidebar and direct-page authorization.
- `Database/007_VerifyItSetup.sql` — read-only integrity checks for the IT Setup and navigation permission schema.
- `Database/010_VerifySystemSetup.sql` — read-only integrity checks covering every implemented IT and HR System Setup page.
- `Database/017_WorkspaceScopeBoundaries.sql` — classifies Global-only, Company-only, mixed, SELF and TEAM pages without creating a fake company.
- `Database/018_VerifyWorkspaceScopeBoundaries.sql` — verifies the final workspace boundaries and confirms Global is not stored in `dbo.companies`.
- `Database/019_SystemParameterInheritance.sql` — makes company parameters inherit Global values until an explicit company override is saved.
- `Database/020_VerifySystemParameterInheritance.sql` — verifies the inheritance marker and override column.

## Global and company workspaces

Global Workspace is an application scope, not a company record. It provides an
authorised cross-company dashboard, company directory and platform administration.
Company workspaces remain the boundary for branches, departments, positions,
employees and other operational records. SELF pages continue to resolve the
signed-in account's employee record in either mode. The server validates the
workspace scope and company assignment on direct requests as well as in navigation.

System parameters use Global defaults with optional company overrides. A Global
change immediately affects every company still marked “Inherited from Global”.
Editing a value inside a company creates an explicit override; “Reset to Global”
removes that precedence without duplicating or exposing secure server settings.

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

## Forgot Password

`/ForgotPassword` currently provides the requested direct password-update form. It:

1. Validates the email format.
2. Checks the existing `dbo.users` row is active and not soft-deleted.
3. Requires matching New Password and Confirm New Password fields.
4. Enforces at least 12 characters with uppercase, lowercase, number and symbol.
5. Hashes the new password with `PasswordHasher<UserAccount>` before saving it to `password_hash`.
6. Updates `password_changed_at`, clears failed attempts and lock state, and sets `must_change_password` to false.

The earlier token/email services remain isolated for a future verified-email flow, but the current Forgot Password UI does not use them or require `dbo.password_reset_tokens`. For a production internet-facing deployment, replace this direct update flow with the verified token/email flow before release.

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

The System Developer dashboard includes a protected theme picker in the header with Blue, Green, Brown and Black presets plus a coordinated custom-colour palette and native colour picker. Blue is the original fallback default and the four presets keep their original colour values. A selection, including the custom accent when used, is saved as the global `ui.theme` value in the existing `dbo.system_settings` table and is applied to all role dashboards and anonymous authentication pages. The picker and its POST endpoint are restricted to the `SYSTEM_DEVELOPER` role.

## IT Setup and database-driven access

The merged IT Setup provides Module Setup, User Group Setup, Access Right Setup, and User Access Group Setup. The earlier Menu Setup concept is intentionally consolidated into Module Setup, which owns the module hierarchy, page route, ordering, status, supported actions, and sensitivity metadata.

`Navigation:DatabaseDriven` is enabled by default. The shared sidebar and protected HR/IT pages resolve visibility from `dbo.modules` and `dbo.role_module_permissions`; changing a group's access therefore affects the wider system, not only the Access Right screen. Existing role checks remain as an additional business-level gate, and System Developer retains the configured technical-support bypass.

Run `./scripts/setup-database.sh` after pulling this branch. It installs the IT Setup schema and seed permissions after the shared HRMS seed, then validates both the core database and the IT navigation relationships. Database credentials are never committed: configure them through `.env`, an environment variable, or ASP.NET Core user secrets.

## Global and company workspaces

Users with an active role whose `can_access_global` flag is enabled see **Global — All Companies** beside their assigned company workspaces. Global is an explicit signed session scope, not a fake company record. System Developer and Super Admin receive the capability by default; Company Access Setup can grant or revoke it for other groups while preserving System Developer recovery access.

Each module has a stored `workspace_scope` (`GLOBAL_ONLY`, `COMPANY_ONLY`, `BOTH`, `SELF`, or `TEAM`). Navigation and direct URL authorization enforce it on the server:

- Global-only: Company, Module Setup, User Group Setup, and Company Access Setup.
- Both: consolidated administration such as Access Right Setup, System Parameter Setup, Branch/Site, Department, Position, and HR Reference Data.
- Self/team: employee self-service and manager-team pages require a selected company workspace.

Global Access Right Setup edits the existing global permission rows (`company_id IS NULL`); company mode edits rows for the selected real `company_id`. Safe system parameters follow the same pattern. Company master is Global-only, while company-scoped setup writes are constrained to the selected company. Run `Database/015_GlobalWorkspace.sql` and `Database/016_VerifyGlobalWorkspace.sql` through the standard setup tool after pulling.

## Company master

`HR Setup -> Company` is an organisation directory available in Global Workspace. It reuses `dbo.companies` and the existing `dbo.seq_companies` sequence.

- Roles granted the Company module's create/edit rights can view and manage companies from Global Workspace.
- System Developer has technical support/read-only access.
- Company codes are unique, and new primary keys are database-generated `bigint` values.
- Logo uploads accept PNG, JPG/JPEG, or WebP files up to 2 MB and are stored under `wwwroot/uploads/company-logos`.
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
- Minimum and maximum salary are optional and are saved to the selected company's existing `company_job_grades` assignment. Global Workspace presents a consolidated read-only view so a salary band is never accidentally written across companies.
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
