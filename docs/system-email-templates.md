# System Email Templates

## Scope and use

System Setup → **Email Templates** edits the wording of outgoing HRMS messages. Templates are **system-wide across all companies**, not company-specific overrides. Existing recipients, sender/provider settings, triggers, authentication/token rules, notification preferences, deduplication, cancellation logic, attachments and interview calendars remain system-controlled. Job-offer document generation/approval and employment terms are not edited here.

The catalog covers **41 currently implemented message kinds**:

- Account security: password reset and first-password setup.
- Recruitment: application invitations/receipts, questionnaire invitations/acknowledgements, candidate rejection notices, recruiter updates, hiring-decision reminders, requisition updates, interview invitations/appointments/cancellations, offer approvals/invitations and approved-offer delivery.
- Onboarding: pre-employment invitations/updates, company-email instructions, HRMS login welcome, welcome-aboard details and onboarding task assignment.
- General notification updates/reminders: recruitment, leave, payroll, assets and a generic fallback category. These messages intentionally contain only a sign-in link, not private per-record details.

Retired application-email verification messages remain cancelled by the existing outbox worker. There are no new KPI/LMS email workflows. Existing Recruitment → Email Delivery remains the delivery-status view; this is not a second sending engine.

1. Open a template. Its supported/required placeholders are shown beside the editor.
2. Edit the subject and body. The toolbar supports **bold**, *italic* and bullet lists using restricted source formatting, with a rendered sample preview. It is not an arbitrary HTML/code editor. HTML and variable values are encoded; only system-generated link placeholders create clickable links.
3. Preview with fictional data. Preview does not save a revision, issue tokens or queue a message.
4. **Save draft**. This creates a new immutable revision but does not affect live emails.
5. An authorized publisher enters a reason and **publishes the saved draft**. Unsaved editor changes are not included.
6. **Restore default as draft** copies the built-in wording; **Copy as draft** copies an older revision. Both require a subsequent publish before changing live content. Published default snapshots are retained like other versions.
7. **Queue test email** sends the current editor content to one explicitly entered address using fictional data and non-functional `example.invalid` links. It does not create real invitations, password tokens, offers or attachments. One request per minute per editor is enforced server-side through the existing encrypted email outbox. Queued does not mean delivered.

Never paste live credentials, tokens or real employee records into a reusable template. Workflow-specific facts, secure links and essential offer/interview details use named, required placeholders to prevent accidental removal while allowing sentences to be rewritten. Placeholder names are case-sensitive; unknown expressions and missing required fields are rejected. Link placeholders remain on separate lines. Private links, salary and long workflow details are prohibited in subjects.

## Access and audit

Module `EMAIL_TEMPLATES`, route slug `email-templates`, is under `SYSTEM`, with workspace **SYSTEM** and data scope **ORGANIZATION**. Existing platform-administrator memberships receive supported rights through normal navigation rules; no ordinary-user grants are automatically added.

| Permission | Capability |
| --- | --- |
| View | Read system-wide definitions, history and fictional previews |
| Edit | Save drafts, copy defaults/history to a draft, queue sample tests |
| Approve | Publish a saved draft |

Ordinary delegated grants must be global (`company_id IS NULL`); a company-specific grant does not authorize system-wide editing. View/Edit/Approve are enforced by the service on every operation, not just hidden buttons. Accounts must remain active/unlocked and have current database-authoritative group access. Effective grant caching follows the existing navigation invalidation policy; direct database grant changes may require cache expiry/restart. Granting both Edit and Approve permits the same individual to perform both steps; this is **not** mandatory independent two-person approval.

Global `audit_logs` events use entity type `EmailTemplate`: draft, publish, restore, rollback and test requests. They record the authenticated user, global scope, template code/ID, revision identifiers, timestamps, request context and content hashes (plus the publish reason), **not** message bodies, recipients, tokens or runtime placeholder values. System Setup → Audit Trail includes them in its authorized **Global** view. Existing append-only audit protection/redaction remains intact. Template version history is immutable content history, not a duplicate audit feed.

## Sending integration and queued-message guarantees

- `PasswordLinkService` renders reset/setup messages but still reads the recipient from the existing login account and uses the existing reset service/lifetimes. The public response for unknown accounts remains generic.
- `RecruitmentMessaging` renders before encrypting the existing outbox payload. Subject, text, safe HTML and optional revision ID are snapshotted; the runtime-values dictionary is discarded before persistence. A later publish does not rewrite a queued/retrying payload.
- Approved-offer synchronous delivery uses the same rendered snapshot as the queued fallback. Calendar attachments and recipient selection remain untouched.
- Existing private base-URL/password-setup-token substitutions resolve both text and HTML at the original delivery stage; tokens are not stored in template definitions.
- Notification outbox rows pin the template key and published revision when scheduled. Delivery/retries use that pin, not the latest publication. A null pinned revision means built-in wording; legacy rows with no key retain their original generic email behavior. No existing rows are backfilled/reformatted.
- Missing/unavailable/invalid customizations fall back to validated built-in definitions with content-free warnings. Templates do not execute Razor, JavaScript, SQL or arbitrary expressions. Future message kinds need an explicit catalog/placeholder contract and integration coverage; they are not inferred from recipient names or existing message text.

## Database changes and deployment

`123_SystemEmailTemplates.sql` is a manual, approval-gated, idempotent additive migration; `124_VerifySystemEmailTemplates.sql` verifies registration, pointers, schema and integrity protections. Neither runs during startup.

- `system_email_templates`: stable identity/code, current draft/published pointers, last editor/time and rowversion.
- `system_email_template_versions`: immutable subject/body snapshots, revision number, built-in marker and author/time. Unique revision numbers and non-cascading foreign keys preserve history. SQL triggers reject revision edits/deletions, head deletion/code changes and cross-template revision pointers. EF rejects revision edits/deletions too.
- Existing `notification_delivery_outbox`: two nullable columns, `EmailTemplateKey` and `EmailTemplateVersionId`, plus an index/foreign key/check constraint. They are needed to preserve queued-message wording across publication/retries without copying private content into a new delivery store. Legacy values are left null.
- One System Setup menu registration. No accounts, roles, employee/payroll records, existing grants, queued-email payloads or audit rows are rewritten; no customization is automatically published and no test message is queued by migration.

Deployment requires the approved HRMS connection and `ApproveSystemEmailTemplates=1` in the same SQL session, followed by verification script 124 and application restart. Do not drop template/version tables once used. Prefer an approved module disable/application rollback that retains history. GitHub push is explicitly on hold pending user approval.

## Implementation and verification

Main sources: `Models/SystemEmailTemplate.cs`, `Data/EmailTemplateMapping.cs`, `Services/EmailTemplateCatalog.cs`, `EmailTemplateRenderer.cs`, `EmailTemplateAdminService.cs`, `Pages/Dashboard/EmailTemplates.cshtml[.cs]`, `wwwroot/css/email-templates.css`, `wwwroot/js/email-templates.js`. Existing password/recruitment/notification services, navigation/routing, audit catalog/display and DbContext are integrated rather than duplicated.

Tests cover every default definition, unsafe HTML/data/expression handling, mandatory links/header safety, global permissions and Edit/Approve separation, draft/publication/restore/rollback, stale and concurrent edits, immutable history, queued-version pinning, recipient/calendar preservation, encrypted fictional test messages/rate limits, actual password-token use, migration gating/idempotence/triggers/ownership and real loopback Razor/antiforgery requests. Existing recruitment, interview, onboarding and notification tests now exercise the actual renderer in their workflows.

Live SMTP delivery and browser visual review require separate hands-on verification; automated tests use recording senders/disposable databases and do not send real email. Existing Pkcs package vulnerability warnings are unrelated to this feature and remain to be addressed. Direct SQL administrators can disable triggers or alter configuration and remain outside the application permission boundary. Test delivery depends on the existing mail provider/outbox worker configuration and may queue successfully but later fail at the provider.

### Local deployment status — 20 October 2026

- Implemented in the `/Users/lameehao/HQHRMS` working tree on `Main_New_UI`. GitHub has **not** been pushed; push remains pending explicit approval.
- Applied migration 123 to the user-approved **HRMS** database. Read-only verification 124 passed, including immutable-history triggers, trusted non-cascading foreign keys, revision ownership and menu capabilities.
- Verified all **41** definitions through live-database reads and fictional sample rendering. No custom revisions or publications were seeded. Existing recruitment emails remained at **10**, and notification deliveries at **86**, matching the pre-deployment inspection; no test messages or authentication tokens were created by deployment/verification.
- Read-only checks of the existing accounts `lameehao@gmail.com` and `fukit452@gmail.com` confirmed sidebar visibility, template reads, organization scope, Edit and Publish access using their existing permissions. This did not start a login session or change their accounts/roles.
- Verification: **467/467** regression tests, **53/53** focused Email Templates tests after final refinements, and **77/77** UI logic tests passed. Actual Razor HTTP/antiforgery tests ran against isolated test databases. Application/test builds succeeded; existing dependency/nullable warnings remain.
- Restart the existing local HRMS application to load the new binaries, then sign in and open **System Setup → Email Templates**. The running application was deliberately not restarted automatically, since startup also launches existing email-delivery workers. Browser visual review and real provider delivery are still manual acceptance checks; a queued test is not proof of delivery.
