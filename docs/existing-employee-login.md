# Login accounts for existing employees

## Using the feature locally

Rebuild and restart your local HQHRMS application normally. Sign in with an active,
unlocked account holding a current **System Developer** or **Super Admin** membership.
The existing Employee List permission and authorised working company are also required.

1. Open Employee Management → Employee List.
2. Optionally filter Login access → No account.
3. Choose View details for an active employee, then the Login account section.
4. Expand Create login account. Enter the employee's unique working mailbox, choose
   an authorised user group, and confirm that the mailbox belongs to that employee.
5. Choose Create account & send setup link.
6. The employee uses the private emailed, single-use link within 48 hours to choose
   their own password. No shared/default password is provided by this feature.

Mailbox confirmation is an administrator attestation; receiving and using the setup
link demonstrates access to that mailbox. Do not invent an email or use someone
else's address. Verify employee identity before provisioning access.

Only non-administrator groups permitted by the existing UserGroupGrantService are
offered and accepted server-side. SYSTEM_DEVELOPER and SUPER_ADMIN assignment remains
outside this workflow; it cannot be achieved by modifying the posted group ID.
Ordinary HR users and team/self-scoped access cannot create accounts here.

## Existing accounts and delivery failure

An existing account always blocks creation, including disabled, locked or archived
accounts. Review/recover the existing account rather than creating a replacement.
Archived logins remain protected even if the directory badge says Not enabled;
that badge describes non-deleted login access, not permission to reuse an identity.
This change does not add an archived-account recovery feature.

Creation commits the user, its primary group membership and its creation audit in
one serializable transaction. Transaction-owned SQL application locks and the
existing unique user/email indexes guard repeated and concurrent submissions.
No email is sent inside that transaction.

If email delivery fails, the account still exists. The page explicitly reports this
partial success and offers the existing authorised Resend setup link action. A new
setup token revokes previous unused tokens. Do not submit a replacement account.
Sent means handed to the mail provider, not guaranteed inbox delivery.

Check the existing recruitment public-base-URL and email-delivery configuration.
The generated link must point to the local/test instance you intend to use. Use a
captured-mail/test configuration before testing real delivery; automated tests use
fictional addresses and a recording/failing sender, never SMTP.

## Data and schema

No migration or live database update is included. The existing HRMS schema was
inspected read-only and already has enabled unique UX_users_email and
UX_users_employee indexes, the latter filtered on non-null employee_id. Creation
fails closed if either required index is missing or disabled; it does not install
indexes automatically. Existing email comparisons rely on the HRMS case-insensitive
email collation; entered emails are trimmed and stored lower-case.

The operation reuses the existing employee ID and does not alter employee profiles,
employment status, salary records, company grants, existing roles or payroll data.
Having a login is not a prerequisite for payroll eligibility. Payroll continues to
use its existing employee/salary eligibility rules.

## Audit and limitations

Creation records identify the actor, user, employee, company, initial group and
source. Passwords, password hashes and setup URLs/tokens are not audit metadata.
Creation audit persistence is atomic with account creation; delivery/validation
outcome audits are best effort and log an operational warning if unavailable.
Existing audit-trail protections are unchanged. No Emergency Access functionality
is introduced.

The existing password-reset/setup implementation is reused, not a new MFA or
identity-verification system. Mail transport, recipient correctness, database
administration and account-recovery procedures remain operational responsibilities.
Unknown initial passwords are securely random and hashed using the existing hasher.

Automated verification covers real Razor HTTP form rendering/submission, CSRF,
company/team/role boundaries, group tampering, duplicate email/employee races,
archived and disabled identities, required indexes, transactional rollback, mail
failure/resend, single-use setup and normal authentication after password setup.
Tests run only against disposable HRMS_Tests databases. Browser visual QA is not
verified in this environment. Existing cryptography-package vulnerability and
unrelated compiler warnings should be addressed separately.

Local changes are not committed or pushed automatically, and the running user
application is not restarted by the tests.

## Changed files

- `Services/ExistingEmployeeLoginService.cs`: eligibility, fresh server-side
  authorization, validation, locking, atomic creation and delivery outcomes.
- `Services/EmployeeCreationService.cs`: reuse existing account creation with a
  distinct audit source; the Add Employee caller keeps its existing default.
- `Services/AccountAdministrationService.cs`: account management also requires an
  active, non-deleted, unlocked administrator account.
- `Pages/Dashboard/EmployeeList.cshtml` and `.cshtml.cs`: account disclosure/form,
  inline errors, delivery feedback and filter-preserving account-card redirects.
- `Program.cs`: register the scoped creation service.
- `wwwroot/css/dashboard.css`: scoped disclosure/form and responsive styling.
- `tests/HRMS.Tests/ExistingEmployeeLoginTests.cs`,
  `ExistingEmployeeLoginHttpTests.cs`, and
  `tests/ui/existing-employee-login.logic.cjs`: service, HTTP and UI logic coverage.

The earlier employee-directory organisation changes are retained and documented
separately in `employee-directory-organization.md`.

## Verification — 19 October 2026

- Build: passed, zero errors. Existing System.Security.Cryptography.Pkcs 10.0.0
  NU1902/NU1903 dependency advisories remain; this change does not upgrade packages.
- Final focused feature run: **32 passed, 0 failed, 0 skipped**, 37 seconds.
- Full .NET regression suite: **381 passed, 0 failed, 0 skipped**, 6 minutes
  17 seconds, including login, employee links, access rights and payroll tests.
- UI logic checks (`node --test tests/ui/*.logic.cjs`): **63 passed**.
- A broader `tests/ui/*.cjs` attempt also included existing browser specs; Chromium
  could not launch because macOS sandbox denied its bootstrap registration. Those
  browser checks are not counted as passed and were not retried with a workaround.
- `git diff --check`: passed.
- No live HRMS writes, migration, real email, commit, push or application restart.
