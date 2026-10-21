# Dedicated Profile settings

Implemented locally on `Main_New_UI`. GitHub push remains on hold.

## Use

Restart the local application with the new binary, then refresh the browser. Open **My Profile → pencil / Edit profile**, or **account menu → Profile settings**.

My Profile remains the employee overview. The inline picture-change button and display-name form have moved to Profile settings. Saved profile pictures still open the existing enlarged viewer. HR-controlled employee information and its existing permissions are unchanged.

Profile settings groups customization into:

- **Appearance:** existing picture upload/crop/preview editor, plus a separate display-name form. Pictures save immediately; display names use Save display name.
- **Security:** current password, new password and confirmation, with a separate Change password action.

Top and bottom links return to the currently permitted My Profile section. Appearance/Security anchor links help navigate longer pages. Unsaved name/password edits prompt before leaving through smooth navigation or the browser's native page-exit warning; saving one section warns before discarding unsaved edits in the other section. No draft credentials are stored in browser storage. As with normal browser unload warnings, availability depends on browser behavior and prior user interaction; this is not draft recovery.

Display name is cosmetic, not a unique login username. This update does not rename the employee or payroll record, change the login email, alter roles, or grant personal-information Edit rights.

## Server enforcement and password behavior

The settings page requires normal authentication, the matching role-dashboard route, existing My Profile/profile-section access, an active/unlocked account linked to an active employee in the current company, and current company membership. The target account comes from the authenticated identity, never posted user/employee IDs. All saves retain Razor antiforgery protection. Contact-only profile viewers can return to their accessible section without receiving employment/personal-data edit rights.

Picture and display-name handlers reuse existing services and their owner/company/permission checks, concurrency protection and atomic normal audit writes. A stale legacy My Profile display-name POST redirects to Profile settings without applying the submitted name.

Password changes reuse `PasswordChangeService`, the application's password hasher, current-password verification, configured failed-attempt lockout, strong-password policy and rejection of the current/onboarding-default password. Successful changes retain the normal individually attributed password-change audit event without passwords or hashes. The new page does not log credentials, echo them in validation responses, or bind a posted identity/role. Existing failed-password accounting is unchanged; this feature does not add a separate failed-attempt audit stream, MFA, password recovery or new authentication policy.

`PasswordChangeSession` shares the existing successful-change cookie-refresh behavior between Profile settings and `/ChangePassword`: retain the current cookie's claims, company, properties and expiry; replace the password stamp and remove the must-change flag. Other cookies with the old stamp are rejected on their next protected request by `SessionStamp`. This is request-time revocation, not immediate cancellation of requests already in flight. Forced first-login password changes remain on `/ChangePassword`; the existing middleware still denies attempts to bypass that flow through settings.

## Database and deployment

**No new migration or HRMS data update is required.** Reuses `users.display_name`, employee PhotoUrl, the protected profile-image store, and existing password/stamp/audit columns.

On 21 October 2026, read-only verification scripts 126 and 128 passed against the configured **HRMS** database. At that check there were 13 accounts, 3 saved images and 1,939 audit records. No real account/password/name/photo/employee/payroll/audit records were changed for this update, and no mail workers were started. All mutation tests use fictional identities in disposable `HRMS_Tests_*` databases.

For a fresh environment, deploy the previously approved image/display-name migrations 125/127 and verify with 126/128 before loading the binary; this settings-only update introduces no additional SQL. Preserve the existing Data Protection keys. Restart the normal local HRMS application yourself when ready; the user's running application was not restarted during testing.

## Files

- New `Pages/Dashboard/ProfileSettings.cshtml` and `.cshtml.cs`: settings UI, self-only preparation and separate save handlers.
- `MyProfile` Razor/page model, `DashboardProfileView`, shared dashboard layout and account dropdown: pencil/menu navigation, clean overview and shared resource loading.
- New `Services/PasswordChangeSession.cs`, reused by `Pages/ChangePassword.cshtml.cs`: shared cookie refresh without changing password policy.
- New `wwwroot/css/profile-settings.css`, `wwwroot/js/profile-settings.js`; `dashboard.js` cancelable before-navigation hook and canceled Back/Forward URL alignment.
- Profile-image HTTP fixture updates, new `ProfileSettingsHttpTests`, new profile-settings UI logic tests, and moved viewer markup assertions.

## Verification

The new real-cookie HTTP tests cover anonymous/permission/role/company-link denial, contact-only view access, CSRF, forged identity fields, current/new/confirmation rules, failed attempts and lockout, forced-change enforcement, current-cookie claim/expiry retention, old-cookie revocation, individual audit attribution and no credential echo/audit leakage. Existing photo/name tests cover their independent self-only writes, stale edits and rollback behavior.

All 113 JavaScript logic tests pass, including dirty-input handling, independent saves, navigation cancellation, singleton/SPA cleanup, responsive/focus markup and existing photo-editor/viewer behavior. Application/test compilation succeeds; existing nullable and System.Security.Cryptography.Pkcs 10.0.0 advisory warnings remain unresolved and outside this change.

Live visual QA was attempted with a loopback test host and fictional staff, without normal background workers. Chrome returned `ERR_BLOCKED_BY_CLIENT`; no browser restriction was bypassed, and no visual/mobile-browser pass is claimed. Smoke-test the pencil placement, appearance/security spacing, cropper dialog, keyboard focus and narrow-screen layout in your browser. Do not use or change another person's password for QA.

21 October results: **540/540 full .NET regression tests passed**, with no skipped cases (5 minutes 39 seconds). The earlier focused photo/name checks passed 28/28; both new real-cookie password/permission tests passed 2/2. The suite includes existing login, session-expiration, employee-account, payroll/recruitment/audit and profile workflows. **113/113 UI logic tests passed**, JavaScript syntax checks passed and `git diff --check` was clean. Test result artifact: `/private/tmp/hrms-profile-settings.2bBZW7/results/settings-full.trx` (temporary local file).
