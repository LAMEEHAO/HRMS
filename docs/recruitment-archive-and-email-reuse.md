# Recruitment archive and verified email reuse

## Using the workspace

Recruitment Management now has **Active**, **History**, **Archived**, and **All records** views for requisitions, vacancies, applications, fill-up forms, interviews, offers and onboarding records. Active is the default; History contains finished, non-archived work. Existing search, status/date filters and pagination still apply.

Use Archive on an eligible row, or select up to 50 eligible rows and supply a reason. Use Archived → Restore to bring a record back. Restoring retains its original workflow status, so a completed record normally returns to History; a draft returns to Active. No child records are automatically archived. Documents, approval history, applications and employee/login records remain in place.

Archive/Restore uses the existing **Delete capability on Recruitment Management** as its administrative permission; it does not perform a deletion. Candidate-related sections additionally require Sensitive access. Permissions are checked on the server against the current company, including for bulk requests. Existing grants are not broadened. Users without this capability can still view allowed history.

Pending approvals, open vacancies, active applications, scheduled interviews, missing feedback, outstanding offer decisions and unfinished required onboarding work block archiving. The list explains the applicable blocker. An archived record is read-only until restored; related unused private invitations are revoked and are not revived by restoration. Completed hires still consume headcount and their employee accounts are not deactivated.

Archive metadata stores the timestamp, acting user and reason. Archive/restore audit events retain an encrypted reason so restoring a record does not erase its audit explanation. No permanent-delete action is introduced.

## Candidate email reuse

1. A candidate opens an available vacancy, enters contact details and requests a verification link.
2. The public response is the same for new and existing emails. No application token or historical personal details are returned by this request.
3. The encrypted outbox queues a private, 30-minute mailbox-verification email. Email previews/GET requests do not create applications or consume verification links.
4. Clicking **Verify email and continue** uses the one-time token to create a new application, resume the existing unsubmitted draft, or show a submitted application's read-only status.

The same email can apply to different vacancies. Rejected/withdrawn applications can reapply to the same available vacancy when reapplication is enabled. Each new application has separate documents, personal details and history: old information is not copied into a new application. A completed hire is not reopened. Ambiguous legacy duplicates require recruitment-team review and are never automatically merged.

Candidate identities are company-scoped email anchors, not login accounts or a global employee profile. Login email uniqueness is unchanged. Existing applications are not mass-backfilled or merged. The verified email cannot be changed through a candidate link. A status-only token cannot access candidate details, uploads or submission endpoints.

Configuration:

- `Recruitment:AllowReapplication`: defaults to `true`; set `false` to require HR review after rejection/withdrawal.
- Existing SMTP settings and the externally reachable HTTPS `Recruitment:PublicBaseUrl` remain necessary for real delivery. The outbox's delivery status remains the source of truth; queued is not a promise of inbox delivery.
- `Recruitment:BackgroundProcessingEnabled`: defaults to `true`. Set `false` only for isolated verification to disable recruitment delivery/reminder workers. Do not disable it in normal operation.

Verification requests use the application's shared Data Protection keys. Deploy the updated code and additive schema together. Do not delete those keys: encrypted drafts, email bodies and verification requests rely on them.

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
