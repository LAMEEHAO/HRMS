# Employee directory organisation

## What changed

Employee Management → Employee List (and the scoped My Team directory) now defaults
to **Current employees**, with **Former employees** and **All employees** links.
Counts cover only the caller's existing company/team scope and exclude soft-deleted
employees, just as the directory previously did. Search and other filters narrow the
result count; view counts continue to describe the complete authorised directory.

- Current: active employee records whose status is not Resigned, Terminated, Ended,
  Retired, Deceased or legacy Inactive. Probation, Confirmed and active Notice records
  remain current, with or without a login. Legacy active records without a status
  remain visible rather than being silently discarded.
- Former: inactive records or one of those ended statuses. This also handles a legacy
  inconsistency where the employment status ended but the active flag remained true.
- All: both categories, without restoring or exposing soft-deleted staff records.

These are read-only display rules, not employment, exit, account or payroll updates.
The status/active-flag discrepancy, if present, must be corrected through the normal
employment workflow, not by this list filter.

## Login access is separate

The Login access filter offers All, Has account, No account and Disabled / locked.
Has account includes disabled or locked accounts: it describes an existing link,
not a promise that the employee can authenticate. Soft-deleted logins are excluded.
If legacy duplicate logins exist for one employee, the preferred account is selected
consistently with the existing profile card: active first, then lowest account ID.

Rows show the employee number, a compact neutral login badge and the linked email
when present. **Not enabled** means there is no non-deleted login account, not that
the employee or their payroll record is invalid. **Account linked** does not assert
that password setup, role assignment or all login prerequisites are complete.

## Using the screen

1. Select Current, Former or All employees.
2. Select a login-access filter if needed, enter a search and choose Apply filters.
3. Expand More filters for branch, department, position, job grade, employment type,
   record activity and confirmation-due review. It opens automatically when one of
   these filters is applied. Reset clears filters within the selected view.
4. Paging, View/Edit links and Back to list keep the selected directory state.
5. Export PDF uses the same filters and existing export authorization. The previous
   list link labelled Export CSV pointed to an absent Export handler; it now targets
   the implemented ExportPdf handler directly.

Legacy URLs with Status=active/inactive and no explicit DirectoryView continue to
use their original activity filter across all non-deleted scoped employees.

## Data and access safety

No schema changes, account creation, role assignments, employee deletion, payroll
changes or permission changes are part of this update. Existing company/team scoping,
profile access, sensitive-data masking/reveal checks and export checks remain in place.
Direct profile links can still open an authorised former employee even when the list
is filtered to current staff. Filters are not authorization boundaries.

Tests use fictional records in disposable databases and a loopback-only test web host;
no real mail is sent. Browser visual inspection could not be performed because local
browser use is disabled in the current app settings. Real Razor HTTP rendering, links,
filter submission values, PDF routing and access boundaries are covered by tests.

Local changes are not committed or pushed automatically. Restart/rebuild your local
application normally if it is still serving an older binary.

## Verification results — 19 October 2026

- Build: passed, zero errors; existing nullable/unread-parameter and cryptography
  dependency warnings remain outside this change.
- Full .NET regression suite: **349 passed, 0 failed, 0 skipped**, 5 minutes 43 seconds.
- Focused directory/sensitive-access run: **19 passed**, plus a real Razor HTTP test
  that passed separately and again as part of the full suite.
- UI logic checks: **60 passed**.
- `git diff --check`: passed.
- No production database writes, schema migrations, account creation, real email,
  commit, push or running-app restart were performed for this update.

The first new-test compilation used the wrong ReferenceType property name. The
fictional fixture was corrected to use Name; the focused HTTP and full suites
were rerun successfully. This did not require a production data or schema change.
