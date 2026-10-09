# fukit → Main_New_UI merge verification

Date: 8 October 2026. Repository: `/Users/lameehao/HQHRMS`.

## Backups and preserved work

- `backup/Main_New_UI-before-fukit-20261008`: original target, `8fd6929`.
- `backup/Main_New_UI-with-local-fixes-20261008`: target plus the previously uncommitted requisition fixes, `f57cbe5`.
- `backup/fukit-source-20261008`: fetched source, `d123893`.

The requisition fixes were committed before merging, preserving automatic Super Admin assignment, company access, and sequential approval enforcement. The fetched `origin/fukit` was merged with `Main_New_UI` as the target using a non-fast-forward merge. No textual merge conflicts occurred. These backups and the resulting merge are local; no remote push was performed.

## Integration changes

Preserved the source branch's shared candidate document storage, attachment filenames/status cards, PDF/image preview, dedicated public-application and hiring-decision DTOs, interview timezone labels, email-configuration warnings, and vacancy capacity checks for approved/sent offers. Existing recruitment pages, routes, company scoping, database connection configuration, requisition progress animations, email outbox, and employee conversion workflow remain in place.

Resolved the following behavioral/schema issues found during integration:

1. Added idempotent shared-document setup/verification scripts 083/084 and registered them in both database setup paths. The existing HRMS table already exists. Its checksum column is `varchar(64)`; the EF mapping and new-install script now match it. A rehearsal and verification succeeded without retaining schema changes. No existing table or business record was replaced.
2. File storage uses its own database context, avoiding accidental saves of unrelated page/service changes. Database persistence failures are reported instead of silently pretending that a file is available across devices. Restored cache files are checksum-validated and written atomically. Existing local-only files remain supported; they are not automatically migrated.
3. Restored the target's production fail-closed scanner policy. Validation-only fallback requires both Development mode and explicit opt-in. The source's unconditional/global fallback was not retained because it weakened production scanning.
4. Preserved both interview workflows. `Recruitment:RequireFillUpBeforeInterview=true` is the default, retaining the employee fill-up/review prerequisite. Setting it to `false` enables the source's direct Shortlisted → Interview option. Both UI filtering and server validation enforce the setting.
5. Inline previews use safely encoded filenames and are restricted to PDF/JPG/PNG. Other supported formats remain attachments. Attachment rows wrap on narrow screens and keep usable button targets.
6. Updated verification tools for the current shared protection keys, password-session stamp, consolidated recruitment permission module, requisition editor location, and fill-up pages. Added merge-specific regression and real HTTP document checks.
7. Fixed a reproduced vacancy POST regression: the new hiring-decision DTO's required `Notes` was validated under an empty binding prefix when posting an unrelated form. Normal saves now remove only that DTO's unrelated validation fields, retaining the target's form isolation. HTTP tests verify that vacancy forms reach requisition business validation without unrelated Name/Notes errors.

## Verification results

- Debug and Release application builds succeeded: zero errors, eight existing warnings. The same warnings occur in the pre-merge build (Leave, Payroll, dashboard constructor parameters, and employee lifecycle constructor parameter).
- Dependency restore succeeded. NuGet's configured feed reported no known vulnerable direct/transitive application packages at verification time. Project dependency versions were not changed.
- All 17 xUnit tests passed, including source DTO tests, password/email-account tests, cross-instance document recovery/cleanup, scanner policy, and interview configuration defaults.
- All 92 recruitment integration checks passed against the existing HRMS database. These cover requisition approvals, vacancy allocation/publication, public applications/CV submission, screening, fill-up invitations/corrections/review, both interview paths, feedback/decisions, offers, encrypted pre-hire details, employee/account conversion, onboarding, permissions and cross-company isolation. Business test records were rolled back; no email was sent.
- Application started on loopback port 7258 in Development with SMTP disabled for verification. Recruitment lists/create pages, fill-up list, requisition editor, supporting tools, menu redirects and module/access setup rendered in all three assigned companies. Anonymous form error handling, no-store behavior and antiforgery rejection passed.
- Fresh PDF and DOCX fixtures successfully recovered from shared storage through the running server, downloaded with matching bytes, used safe preview/attachment dispositions, and denied anonymous download. Temporary fixture documents, blobs, caches and their test-only audit entries were removed. Existing candidate documents were not changed.
- Broader module-route smoke checks: 43 rendered modules and 38 scoped/unavailable responses per company, across three companies. No HTTP 500 occurred in these checks. The latter responses are not counted as successful functional verification.
- Recruitment schema verification scripts 056 through 084 passed.
- `git diff --check` passed.

## Remaining issues and limits

- Existing document IDs 65, 66, 67, 79, 86 and 87 returned integrity conflicts. Their contents do not match the recorded applicant-document checksums. They remain blocked and untouched; original files/data need separate investigation. Fresh files passed.
- Startup reports existing unspecified decimal precision for `LeaveApplication.Days` and `PayrollAuditLog.OldValue/NewValue`. These unrelated mappings were not altered; their business precision needs separate review.
- The full database verifier fails at script 007: a role/module permission exceeds its module capabilities. No permission tables were changed by this merge.
- The legacy AssetCheck fails at “Employee cannot open company asset inventory.” The legacy LifecycleCheck fails because its old fixture tries to create a vacancy without an approved requisition. Both failures were reproduced from the backed-up pre-merge code, not just the merged application.
- The broader legacy HTTP verifier reached many HR/employee/recruitment pages but stopped on an employee-history detail outside the viewer's scope. Self/team-only pages require appropriately linked accounts for complete end-to-end coverage.
- Actual external SMTP delivery, public HTTPS reachability, production malware-scanner operation, every payroll/leave/appraisal/training operation, and exhaustive visual/browser testing were not verified. No claim is made that the entire HRMS is error-free.

The temporary verification server was stopped after testing. Existing user-run servers and configuration were left unchanged.
