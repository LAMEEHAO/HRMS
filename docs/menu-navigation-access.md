# Menu navigation and creation-only access

## Reported HR Manager account

On 22 October 2026, checked all 82 menu destinations shown to the reported HR Manager account, both by opening their URLs and by using the actual sidebar links in the local browser. Add Employee was the only failed destination. The account had View but not the creation/sensitive-data capabilities required by that form. The server correctly denied it; smooth navigation incorrectly described the HTTP 403 as a connection failure. The other 81 destinations opened without that navigation error. This checks page access, not the completeness of every module's business workflow.

## Changes

- Add Employee's existing Create + View Sensitive / company-wide scope rule is shared with menu visibility. View-only users no longer see an unusable creation link. Existing system-account behavior is preserved through the existing membership checks.
- Apply the menu rule to both top-level and nested pages. Keep the effective access dictionaries and saved grants intact, so permission administration is unchanged.
- Distinguish session expiry, permission denial, missing pages, server failures, network failures and page-script loading failures. A stale denied link leaves the current page intact with an access warning, not a false red connection error. Actual server/network errors remain visible; this does not bypass authorization or silently ignore failed requests.
- No account-specific role exceptions, automatic grants, migrations or HRMS data changes are needed. To legitimately use Add Employee, an administrator must grant its existing required capabilities through Access Right Setup.

## Verification

- Application/Razor build succeeded. Existing compiler/dependency warnings remain, including NU1902/NU1903 for transitive System.Security.Cryptography.Pkcs 10.0.0.
- 58 focused .NET tests passed, including employee/HR/manager/system-group menu-capability combinations, top-level/nested placement, grant preservation, company browsing, sensitive employee access and existing login provisioning. SQL fixtures use disposable HRMS_Tests databases, not HRMS.
- 157 UI logic tests passed. New cases cover 401/403/404/500 responses, genuine network failures, failed page scripts, warning fallback, retained page/form state and error classification.
- After the local server restarted, repeated all 81 permitted sidebar links in the actual HR Manager browser session. All opened without a navigation warning/error or unavailable-page result. Add Employee remained absent for the View-only account. Results: `/private/tmp/hrms-menu-review.GaAYyU/final-browser-checks.json`.
- No HRMS permission/record update or GitHub push was performed. The previous pending Asset Management layout restoration remains preserved.
