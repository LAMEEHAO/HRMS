# Sidebar/profile and parameter update

Branch: `Main_New_UI`. Database: existing `HRMS`. No navigation modules, access rights, database structures, or company names were changed.

## Implementation

- Shared dashboard layout places the existing avatar, role and email at the top instead of the system-name brand. The follow-up removes the duplicate topbar profile; the sidebar keeps the dashboard link, access scope and antiforgery-protected logout form. Profile surface, avatar border, spacing, rounded corners and hover/focus treatment use the existing theme colours with subtle gradients and shadows.
- Sidebar toggle uses an arrow-free rounded-panel SVG: full-height left divider when expanded and an inset left bar when collapsed, with a smooth scale/fade transition. Accessible labels, persisted collapse preference, theme colours, keyboard focus indication and reduced-motion support are retained.
- Collapsed sidebar retains avatar/dropdown and toggle. The dropdown opens outside the narrow rail without being clipped. Mobile drawer displays the full profile with its close control inside the drawer. Navigation keeps its independent scroll area.
- System Name is removed from the safe parameter catalog, runtime database reads, new-install seed, and required-parameter checks. Stale edit URLs are rejected by the same allow-list. Company Name and all other parameters are untouched. Login pages and PDF exports retain fixed product branding through the compatibility `SystemName` property; it is not an editable setting.
- Scripts 085/086 retire and verify System Name globally and for every company. Values are preserved as inactive records rather than hard-deleted. Undeleted inactive rows prevent an older running version from reseeding the key. Earlier soft-deleted historical records remain recoverable as well.
- Scoped setup runs inside a transaction and compares company records, other parameter rows, and historical branding values before committing, without logging those values. Recruitment-only setup excludes these unrelated scripts.

## Verification performed

- Debug and Release application builds succeeded: 0 errors, 8 existing warnings in unrelated leave/payroll/module/lifecycle code.
- Application ran on isolated loopback port 7258 against HRMS; SMTP disabled for verification to avoid sending queued messages.
- All 21 automated tests passed. Four new database-backed cases cover global defaults and three company scopes: no System Name display/edit/reseed, fixed fallback branding, and unaffected country/default-company/session settings. Tests use disposable databases, not HRMS business records.
- HTTP checks verified 20 authorized account-role/company combinations across HQ, OI and TS, including System Developer, Super Admin, HR Manager, Manager/Supervisor, Employee and custom role IRUMA_1. Settings checks respect existing permissions and HR-only category filtering. Exactly one sidebar profile/logout form rendered (no topbar duplicate), the toggle contains only the two divider/bar shapes, and isolated test sessions successfully signed out with valid antiforgery tokens.
- Chrome visual checks covered expanded and collapsed desktop sidebar/dropdowns, 390px mobile drawer/profile/dropdown/close, and resizing while the desktop collapse preference is retained. No browser errors/warnings observed; no sidebar horizontal overflow. Temporary viewport override and QA tab were cleaned up, leaving the user's original browser tab intact.
- Database script rehearsed with rollback, applied, then independently verified. Exact comparisons confirmed company data, unrelated settings and legacy branding values were unchanged. No schema changes.
- The follow-up profile/icon polish required no further database or permission changes. Debug/Release builds, 21 tests and all 20 HTTP role/company checks passed again; expanded/collapsed icon states and mobile dropdown were visually checked.
- A further CSS-only refinement removes the profile's dark card colour and raised shadow. A faint translucent surface lets the existing sidebar gradient show through, with softer borders and a shared surface in mobile layouts. Expanded/collapsed desktop and mobile states were checked, the incremental build passed, and all 20 HTTP checks passed again. No additional database changes were needed.
- Asset Management now uses a dedicated asset-device icon instead of Recruitment's briefcase. Script 087 updates the database-driven module metadata and script 088 verifies the two groups remain distinct across every role sidebar.

## Reproduce

```sh
dotnet build HRMS.Login.csproj --no-restore
dotnet build HRMS.Login.csproj --no-restore --configuration Release
dotnet run --project Tools/DatabaseSetup -- --project-dir . --system-name-retirement-only --rehearse
dotnet run --project Tools/DatabaseSetup -- --project-dir . --system-name-retirement-only
dotnet run --project Tools/DatabaseSetup -- --project-dir . --system-name-retirement-only --verify-only
dotnet run --project Tools/RecruitmentCheck -- . http://127.0.0.1:7258 --sidebar-only
```

The HTTP verifier requires an application already running on that loopback port. SQL-backed unit tests require `HRMS_TEST_SQL_SERVER` to point to a server where disposable test databases may be created; do not print the connection string.

## Notes

Restart any already-running `dotnet watch run` instance and refresh the browser to load the rebuilt Razor layout/service code. Static CSS alone does not update a previously compiled layout.

Existing unrelated compiler/EF decimal-precision warnings remain. Tool restore can report NU1900 due to restricted access to the user's NuGet HTTP cache; this did not prevent build or test execution. These checks validate the changed surfaces, not every HRMS business workflow.

Some custom-role accounts have no viewable pages under their existing permissions; those access restrictions were preserved rather than expanded.

Changes are local on Main_New_UI and have not been pushed by this task.
