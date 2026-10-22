# Asset Management

Implemented on Main_New_UI using the existing HRMS SQL Server database and database-driven module permissions.

## Pages

- Asset Dashboard: counts by condition, category totals, inventory and assignment history.
- Assets: registration, search, filters, sorting, paging, details, edit, condition changes, retirement and soft removal of unused records.
- Assignments & Returns: assign an available asset, record return, reassign, and browse history by employee or asset.
- Maintenance: schedule, start, complete or cancel maintenance; preserve all service history.
- Asset Setup: configurable company categories and an explanation of system-controlled statuses.
- My Assets and Team Assets: read-only scoped views using existing employee relationships and module access checks.

Module Setup, Access Right Setup, and sidebar use the same module rows. Initial grants are applied once; subsequent migration runs do not restore revoked rights or deleted modules. New user groups and companies can be configured through Access Right Setup.

## Database installation

Run from the project directory with ConnectionStrings:HRMS configured:

```sh
dotnet run --project Tools/DatabaseSetup -- --project-dir . --script Database/051_AssetManagement.sql
dotnet run --project Tools/DatabaseSetup -- --project-dir . --script Database/052_VerifyAssetManagement.sql
```

The migration adds assets, asset_categories, asset_assignments and asset_maintenance. It reuses existing company, branch, employee, user, module, permission and audit tables. Asset codes use a database sequence; gaps are normal after rollback. Company-owned items remain individually traceable.

## Verification

```sh
dotnet build --no-restore
dotnet run --project Tools/AssetCheck
```

AssetCheck runs real service and query checks in a transaction that is rolled back. Existing employee records are not changed. It checks company boundaries, employee scope, stale edits, lifecycle history, soft deletion, and module removal.

For HTTP rendering and form validation checks, run the application at localhost:7251, then use `dotnet run --project Tools/AssetCheck -- --http`. The check creates an in-memory, five-minute authentication ticket for an existing system-developer account; it never prints or saves that ticket or changes a password. HTTP POST checks submit invalid asset forms and missing-antiforgery requests, so they create no business records.

In environments where the default file watcher hangs, start with:

```sh
DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE=false DOTNET_USE_POLLING_FILE_WATCHER=1 dotnet run
```

## Manual acceptance test

1. Sign in as an authorized administrator and select a company.
2. Confirm the asset pages appear in Module Setup, Access Right Setup and the sidebar in the same order.
3. Under Asset Setup, add a category or use an existing category.
4. Under Assets, add a laptop with a name and category. Confirm its generated code and Available status.
5. Open View details, choose Assign asset, select an active employee, enter today's date and issue condition, then save.
6. Confirm Assigned status, the current employee, and the assignment history. Attempting another assignment must be rejected.
7. Record a return with a date on or after assignment and a condition. Confirm Available status and retained return history.
8. Reassign to another employee. Confirm both assignments remain visible.
9. Return with Send for maintenance, then start and complete maintenance. Confirm Available status and service history.
10. Retire the asset with a reason. Confirm it stays searchable and cannot be assigned until reactivated with a reason.
11. Sign in as an employee: My Assets must show only that employee's current assets. Team Assets follows the signed-in manager's reporting hierarchy.
12. Switch company: assets from the previous company must not appear. Direct record URLs must obey the same boundary.

## Scope

The original inventory delivery did not block employment exit on outstanding assets. The later **Exit Clearance** page adds a separate custody review, documented in [asset-exit-clearance.md](asset-exit-clearance.md); it does not finalize employment or authorize payroll deductions. Export, reservations, depreciation, procurement, QR scanning and attachments remain outside this version. Financial amounts use the owning company's currency; all asset activity times use its configured timezone.

21 October maintenance: clearance register/detail status and review filtering use the same outstanding-item rules, and new inventory edit events contain structured changed-field before/after values. See [three-module-maintenance.md](three-module-maintenance.md).

## 22 October layout restoration

A merge dropped the versioned `assets.css` link from the shared inventory Razor page. The existing stylesheet was unchanged, but its cards, filters, table actions, detail layouts and responsive rules were no longer applied. Restored that link rather than replacing the previous design or reverting business functionality. Exit Clearance and Audit Trail retain their dedicated stylesheets.

Verification: application/Razor build succeeded; 16 focused asset/clearance SQL and HTTP checks and 150 UI logic checks passed. The HTTP coverage checks all seven shared asset pages, asset/category editors, denied access, the stylesheet response, Exit Clearance and Asset Audit Trail. Tests use disposable `HRMS_Tests_*` databases, not HRMS. Live local-browser checks opened all nine asset menu pages, confirmed their expected stylesheets and no page-wide overflow at the existing desktop viewport, and visually checked the dashboard, inventory, setup, maintenance and two-column Add Asset form without submitting changes. Existing compiler/dependency warnings remain. No HRMS migration or GitHub push was made for this restoration.
