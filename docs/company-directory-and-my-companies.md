# Company Directory and My Companies

## Boundaries

- **Company Directory** (`/Dashboard/{roleDashboard}/company-directory`) is read-only, global discovery. It returns only non-deleted company names, codes, current logos and operating status. It has no company details, contacts, employee counts, payroll, editing, exports or access-request workflow.
- **My Companies** (`/Dashboard/{roleDashboard}/my-companies`) is a self-service overview for users with a valid active account/group. Its list query uses only their home company and currently valid explicit company assignments. Inactive assigned companies remain visible but cannot be opened; expired/deleted assignments and deleted companies are excluded. Add company, Company details and Edit controls reuse the existing Company module's permissions; users without those permissions see none of those controls.
- **Company master** remains the existing scoped company editor/details endpoint, not a separate sidebar item. It remains in Access Right Setup so its existing permissions continue to control company management. Its successful saves and Cancel/Close links return to My Companies. Directory access does not unlock its detail/edit endpoints.
- Company cards show current-company and assignment context only, with no Open workspace, Open dashboard or switch action. Use the header's company chip to open `/ChooseCompany`; its existing POST handler rechecks assignments/active status, enforces anti-forgery, updates the signed cookie, audits the switch and returns to the previous local page. Discovery never creates a company assignment.
- The header **Working in** chip opens the original `/ChooseCompany` selection page again, preserving the local return URL. A sole-company user can also open the selector; login still selects the starting workspace automatically. My Companies is a separate management/overview page, not a replacement for that selector.
- Both new pages appear beneath **System Setup → HR Setup**. Their authorization scopes remain unchanged; moving a menu item does not grant cross-company access.

## Authorization

`COMPANY_DIRECTORY` requires a saved **View** permission with `company_id IS NULL` on the System-owned module. System Developer/Super Admin membership, navigation-bypass settings, access to Company master and ordinary company assignments do **not** imply Directory access. Menus and direct URLs use this rule. The read service and company-logo reader also check the live grant and valid group membership, so cached menus cannot retain discovery access after revocation.

My Companies is an internal self-service navigation entry, like the company chooser: it is not a separately grantable permission matrix row. Its active module must still exist, and the caller must have a valid account/group. It never returns another user's assignments. Disabling/archiving the module removes the entry.

System-account menu cache keys now include membership IDs because two system administrators can have different directory grants. Other existing system-account capabilities remain unchanged. Directory logo access applies only to a company's current logo, not to employee photos, old image versions, uploads, company records or workspace access.

### Who should receive Directory access?

No new Directory grants are seeded automatically. In **System Setup → User Group Setup**, use an appropriately controlled dedicated group such as “Company Directory Viewers.” In **Access Right Setup**, enable **View → System Setup → HR Setup → Company Directory**, then assign the selected users to that group through the existing User Access Group Setup. Existing Directory grants remain valid after the move.

Do not enable Directory on a shared Super Admin group unless you intend **every member of that group**, across companies, to discover every company. Existing permission administrators retain their existing ability to grant/edit permissions and group memberships; this change does not introduce an independent approver or a new global-owner security model. Visibility never permits editing, entering or assigning unrelated companies.

## Deployment

No new tables or columns are needed. Initial registration `Database/129_CompanyBrowsePages.sql` atomically adds only two read-only module rows beneath System Setup, with no role grants or company-access assignments. Forward migration `131_CompanyBrowseHrSetup.sql` moves the existing module IDs beneath HR Setup and changes their sort order only. It does not disable/delete Company master or modify any saved grants. `130_VerifyCompanyBrowsePages.sql` verifies registration in either approved placement; `132_VerifyCompanyBrowseHrSetup.sql` verifies the final HR Setup placement.

Run from the repository root using the existing securely configured `ConnectionStrings:HRMS`:

```sh
dotnet run --project Tools/CompanyBrowseSetup/Hrms.CompanyBrowseSetup.csproj -- --inspect
# Only on an installation that has not registered these pages yet:
# dotnet run --project Tools/CompanyBrowseSetup/Hrms.CompanyBrowseSetup.csproj -- --apply --approved
dotnet run --project Tools/CompanyBrowseSetup/Hrms.CompanyBrowseSetup.csproj -- --rehearse --hr-setup
# Only with menu-placement database-change approval:
dotnet run --project Tools/CompanyBrowseSetup/Hrms.CompanyBrowseSetup.csproj -- --apply --approved --hr-setup
dotnet run --project Tools/CompanyBrowseSetup/Hrms.CompanyBrowseSetup.csproj -- --verify --hr-setup
```

The dedicated tool targets only HRMS; it never executes the broad baseline/seed runner. Rehearsal uses an outer transaction and rolls back. Application startup does not apply this registration. Restart the local app after loading the updated files so its navigation cache/compiled pages refresh. If reverting the application release, leave the menu rows/data in place rather than deleting records. Directory can be disabled through Module Setup; My Companies is internal metadata and can remain unused by the previous application version.

## Original registration verification

SQL-backed tests cover explicit grants vs automatic system/bypass roles, cache separation, expired membership, immediate grant revocation, disabled accounts, own assignments, inactive/deleted companies, pagination, logo-only visibility, registration approval/idempotency/conflicts, and unchanged role/assignment data.

Real cookie-authenticated Razor HTTP tests cover anonymous/unauthorized direct URLs, minimal directory content, personal-list isolation, inaccessible company details, anti-forgery, forged/inactive workspace selection, successful switching and switch audits. Static UI guardrails cover responsive cards, logo fallback, read-only handlers and filtered paging.

HRMS deployment: registration rehearsal passed and rolled back; the separately approved application of script 129 and read-only script 130 verification both passed. Two module entries were added. Company count remained **5** and company-assignment count remained **13**. The script verified that all pre-existing role-module permissions and company assignments were unchanged. It did not create directory grants, change staff/accounts/payroll, or rewrite audit history. No broad baseline scripts or application workers were run.

Final verification:

- Application and Razor views build successfully; no compilation errors.
- Focused SQL/HTTP tests: **6 passed**.
- Full .NET suite: **659 passed, 0 failed, 0 skipped** (6m56s). TRX: `/private/tmp/hrms-profile-settings.2bBZW7/results/company-browse-full.trx`.
- UI logic suite: **145 passed, 0 failed**.
- `git diff --check`: passed.
- HRMS registration rehearsal, approved apply, and read-only verification: passed; counts and preservation details are above.

Live browser preview was unavailable because browser access is disabled in Work settings; no screenshot-based visual acceptance is claimed. One intermediate HTTP check used a hardcoded old return URL after the UI was changed to open the dashboard; it was corrected to submit the actual rendered return URL and the full suite passed. Existing compiler/package-security warnings are separate from these changes.

Restart the local application after updating `Main_New_UI` to load the new pages/navigation; explicitly configure Directory View only for the selected group(s).

## HR Setup and design update

The follow-up restores the original company selector from the header; moves the two company pages into HR Setup; and removes only Company master's standalone navigation item. Master access remains in the authorization snapshot/permission matrix and its protected forms are reused. My Companies shows Add when Company Create is granted and per-assignment Details/Edit when Company View/Edit are granted. Global Directory never offers an editor for unassigned companies. A successful Add/Edit save returns to My Companies with its existing success notification.

Both pages now have HR Setup breadcrumbs, shared view tabs, a compact access explanation, larger contained logos (100px desktop, 84px mobile), consistent status/assignment badges, distinct current-workspace styling, aligned filters and card actions, theme-aware accents, keyboard focus outlines and reduced-motion support. Existing safe image sources, logo fallbacks, search/status filters and bounded paging remain.

HRMS migration 131: rehearsal passed and rolled back; approved apply and read-only verification 132 passed. Both module rows now have `HR_SETUP` as their parent. Company master remains active with its existing ID and capabilities. Company count is **5** and company assignment count is **13**, unchanged. Existing directory/management grants and business records were not altered.

Follow-up verification:

- Full .NET regression suite: **660 passed, 0 failed, 0 skipped** (7m20s). TRX: `/private/tmp/hrms-profile-settings.2bBZW7/results/company-layout-full.trx`.
- Final focused company/selector/placement checks: **8 passed**, including a real editor submission and its My Companies redirect/success message, retained Create/Edit/Details entry points, view-only restrictions, single-company selector rendering, header routing, menu order, permission preservation and migration approval/idempotency/conflicts. TRX: `/private/tmp/hrms-profile-settings.2bBZW7/results/company-layout-focused-final.trx`.
- UI logic suite: **146 passed, 0 failed**.
- Application/Razor build and `git diff --check`: passed.
- HRMS rehearsal, approved placement update and read-only verification: passed; **5 companies / 13 company assignments**, unchanged.

Browser preview remains unavailable in Work settings, so visual appearance needs local review; Razor/HTTP and responsive-layout guardrails are tested. Existing dependency/compiler warnings remain, including NU1902/NU1903 for transitive `System.Security.Cryptography.Pkcs` 10.0.0. No GitHub push was made.

### Company control styling follow-up

Company-page buttons and filter inputs now have complete scoped, theme-aware styles rather than falling back to native browser defaults. Actions use spaced SVG icons, inputs have visible focus states, and mobile filter actions share the available width. No database change is needed for this styling update.

Verification: application/Razor build succeeded; **8 focused .NET checks** and **147 UI logic checks** passed. TRX: `/private/tmp/hrms-profile-settings.2bBZW7/results/company-controls-final.trx`. Visual browser acceptance remains unavailable; existing compiler/dependency warnings remain.

### Check locally

1. Restart your local app from this `Main_New_UI` checkout and refresh the browser.
2. Expand **System Setup → HR Setup**: My Companies and the authorized Company Directory entry appear there. The separate Company sidebar item is absent. Directory still requires its existing explicit View grant.
3. Click the header **Working in** company chip: the original company selection page must open, even if only one company is available. Select an assigned company to return to your previous local page with that company active.
4. Open My Companies. Authorized Company creators see **Add company**. Authorized viewers/editors see **Company details** and the pencil action on their assigned-company cards. Save/Cancel/Close returns to My Companies; saved updates show a success message. View-only company-list users must not gain management access.
5. Confirm unassigned companies in Directory stay locked and do not offer company editors. Check card wrapping and filters on your desktop/mobile viewport.

## Header-only company switching

Removed Open workspace and Open dashboard actions from the shared company cards, plus the duplicate Switch company action on My Companies. Cards retain Current company, assigned-access and inactive/unassigned context. Permitted Add, Details and Edit actions remain; the header company chip is the sole company-switching entry point on these pages. No database or permission changes are required.

Verification: build succeeded, 8 focused company/chooser checks and 157 UI logic checks passed. The HTTP test now follows the actual header selector and its form action, retaining CSRF, assignment/inactive-company denial, switch audit and return-URL coverage. Live local-browser checks confirmed no card switch forms/actions on either page, management links remain, and the header opens the original company selector without changing company. No GitHub push was made.
