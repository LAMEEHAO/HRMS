# Recruitment archive and vacancy-scoped email reuse

## Using the workspace

Recruitment record views provide **Active**, **History**, **Archived**, and **All records** for requisitions, vacancies, applications, fill-up forms, interviews and offers. Active is the default in the legacy record views; History contains finished, non-archived work. Dedicated stage lists have stage filters and server-side pagination. Onboarding has been retired; historical database and audit records remain retained.

Use Archive on an eligible row, or select up to 50 eligible rows and supply a reason. Use Archived → Restore to bring a record back. Restoring retains its original workflow status, so a completed record normally returns to History; a draft returns to Active. No child records are automatically archived. Documents, approval history, applications and employee/login records remain in place.

Archive/Restore uses the existing **Delete capability on Recruitment Management** as its administrative permission; it does not perform a deletion. Candidate-related sections additionally require Sensitive access. Permissions are checked on the server against the current company, including for bulk requests. Existing grants are not broadened. Users without this capability can still view allowed history.

Pending approvals, open vacancies, active applications, scheduled interviews, missing feedback and outstanding offer decisions block archiving. The list explains the applicable blocker. An archived record is read-only until restored; related unused private invitations are revoked and are not revived by restoration. Completed hires still consume headcount and their employee accounts are not deactivated.

Archive metadata stores the timestamp, acting user and reason. Archive/restore audit events retain an encrypted reason so restoring a record does not erase its audit explanation. No permanent-delete action is introduced.

## Candidate email reuse

1. A candidate opens the shared vacancy link, enters contact details and selects **Continue application**.
2. The server creates a new, private application draft and redirects directly to the existing application form. No email verification is required or sent.
3. The candidate uploads a CV and submits using the existing validations. Successful submissions still enter the normal recruitment workflow and queue the existing acknowledgement email.
4. Save draft and the original private link continue to work. Keep that link: entering the email on the public vacancy page cannot recover or expose an existing application.

The same email can apply to different vacancies. It cannot start a second application for the same vacancy, including when the original record is a draft, rejected, withdrawn, hired or archived. Email matching ignores casing and outer spaces. Extra headcount allows additional applicants, not repeat applications by the same email. The identity lock and serializable transaction protect simultaneous requests. Each new vacancy application has separate documents, personal details and history; legacy records are never merged or overwritten.

Candidate identities are company-scoped email anchors, not login accounts or a global employee profile. Login email uniqueness is unchanged. New application identities are not marked email-verified. The application email cannot be changed through its private candidate link. Existing status-only links remain read-only. Old verification URLs are retired (HTTP 410), and obsolete queued verification emails are cancelled by the delivery worker. Historical verification records/tables are retained; no database migration or data removal is required for this update.

## Read-only previews

The vacancy's **Copy link** control copies the live candidate link. **Preview application page** opens a different, protected preview token. Preview tokens contain a server-protected read-only flag; changing URL parameters cannot make them writable. Application and questionnaire previews disable all fields and omit submit/save controls. Both page handlers and services reject attempted preview writes, including forged POSTs, uploads and drafts. Questionnaire preview links remain separate from real invitations.

The candidate application preview has two pages. **Next page →** opens the full application form preview, and **← Back to first page** returns to the contact/vacancy preview. These are GET navigation links styled as buttons, outside disabled controls. Both pages use the same protected preview token. The second page shows blank education, employment and reference rows plus the document controls, but never loads an applicant's personal details or creates any records. Adding rows, saving, uploading and submitting remain unavailable.

Two-page preview verification: 59 targeted tests and 31 UI logic checks passed. Actual Razor HTTP tests follow Next and Back, reject forged second-page draft/submit/upload requests, and verify unchanged application, invitation, identity, document and email counts. No schema changes or real emails are involved.

Configuration:

- `Recruitment:AllowReapplication` no longer permits duplicate-email applications for the same vacancy. Existing phone/identity duplicate review rules are preserved.
- Existing SMTP settings and the externally reachable HTTPS `Recruitment:PublicBaseUrl` remain necessary for real delivery. The outbox's delivery status remains the source of truth; queued is not a promise of inbox delivery.
- `Recruitment:BackgroundProcessingEnabled`: defaults to `true`. Set `false` only for isolated verification to disable recruitment delivery/reminder workers. Do not disable it in normal operation.

Keep the application's shared Data Protection keys: existing public links, encrypted drafts and email bodies still rely on them. Restart/deploy HRMS to load the updated code.

## Database deployment and checks

Scripts `091_RecruitmentArchiveAndEmailReuse.sql` and `092_VerifyRecruitmentArchiveAndEmailReuse.sql` add nullable archive metadata to seven tables, two verification/identity tables and an optional application identity link. They do not change login uniqueness, business calculations, old documents or legacy candidate data.

```sh
dotnet run --project Tools/DatabaseSetup -- --project-dir "$PWD" --recruitment-archive-only --rehearse
dotnet run --project Tools/DatabaseSetup -- --project-dir "$PWD" --recruitment-archive-only
dotnet run --project Tools/RecruitmentCheck -- "$PWD" --merge-schema-only
dotnet test tests/HRMS.Tests/HRMS.Tests.csproj
```

The scoped deployment runs inside a transaction and compares all original column values in 16 recruitment/dependent tables before committing. It does not print protected data. Rehearsal rolls back its changes. Tests must use a disposable SQL Server database through `HRMS_TEST_SQL_SERVER`; do not point application behavior tests at live recruitment records.

Known verification limits: real email delivery and behavior on another device depend on SMTP, public hosting, DNS/TLS and network access. Automated outbox checks do not prove delivery to an actual mailbox. Existing unrelated build/decimal-precision warnings are outside this change.

### Verification on 11 October 2026

- Backup branch: `backup/Main_New_UI-before-recruitment-archive-20261011`. Work remains local on `Main_New_UI`; no push was performed.
- Approved migration rehearsed, rolled back, then applied to HRMS. All original values in 16 protected tables compared unchanged before commit.
- Build succeeded with no compilation errors; 12 pre-existing warnings remain.
- All 100 SQL-backed tests passed, including all seven archive/restore sections, dependency blockers, bulk rollback, stale versions, permissions/company boundaries, verified email reuse, draft continuation, status-only access, actual candidate submission and archived document downloads.
- Schema audit: 84 mapped tables, zero missing mappings.
- Recruitment page smoke checks passed for all three companies, including Active/History/Archived/All views, form validation, document downloads, public error/privacy pages and antiforgery.
- Whole-menu smoke checks: 43 module routes rendered per company; 39 routes per company returned existing scoped/unavailable responses for the test system account. These are access/context limitations, not proof that every user workflow was exercised.
- Fresh PDF/DOCX fixtures passed authenticated download, integrity and safe preview checks; anonymous access was denied. Existing document IDs **65, 66, 67, 79, 86 and 87** failed stored checksum verification. They were left untouched and blocked. Recover/re-upload the original files through the normal authorized workflow rather than replacing their checksum or bypassing the integrity check.
- No real emails were sent during verification. Production SMTP/inbox delivery and end-to-end visual interaction on other devices were not verified.

### Direct application and preview update — 12 October 2026

- Restored direct continuation without mailbox verification; the existing application form, CV requirement, consent checks, draft encryption and submission workflow remain in place.
- Added strict same-vacancy email checks, including closed/archived records and simultaneous requests. Applying to another vacancy retains independent records and documents.
- Separated the shareable live application URL from its protected read-only preview. Actual Razor HTTP tests verify disabled fields, absent submit/save buttons, rejected forged POSTs and unchanged database records for application/questionnaire previews.
- Full disposable SQL-backed suite: 155 passed, zero failed or skipped. UI logic checks: 31 passed, zero failed.
- Application and recruitment-check tool builds succeeded with zero compile errors. Existing unrelated source warnings remain; the tool also reported an unavailable NuGet vulnerability cache check.
- No live recruitment records, database schema or login-email rules were changed, and no real emails were sent. Restart/deploy the application to load the update. These changes are maintained on `Main_New_UI`.
