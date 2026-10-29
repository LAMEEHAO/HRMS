# Company email templates — implementation and deployment

Implemented on `Main_New_UI`, 28 October 2026. GitHub publication was subsequently approved by the user.

## Behaviour and decisions

- `EMAIL_TEMPLATES` / `email-templates` remains the global, platform-authorized editor. Its label is **Global Email Templates**; its identity and existing grants are retained.
- Follow-up sidebar arrangement: Global Email Templates was moved through the existing audited Module Setup controls into IT Setup, immediately above Company Email Templates. The HRMS module records drive both the sidebar and Module Setup; no hardcoded navigation override or schema migration was needed. SYSTEM/COMPANY ownership, routes and grants were retained.
- **Company Email Templates** is a separate COMPANY module under IT Setup. It is hidden from navigation, module setup and permission setup when company authorization is disabled; the service also rejects direct access in that state.
- Both pages share one editor view and service. The Razor endpoint selects scope; request fields cannot select a company. Company edits always use the authenticated active company.
- Resolution is published company → published global → built-in. Drafts have no effect on delivery. Companies start with zero overrides; company creation/copy logic is unchanged.
- Customize snapshots current company publication, else global publication, else built-in wording into a draft. Restore copies built-in wording to a draft; history copy creates another immutable revision. Publish requires Approve and a reason. Revert also requires Approve and a reason, clears live/draft pointers, and retains all versions.
- Company users can read global **published** wording as reference; they cannot read global drafts/history or write global rows through the company editor.
- Recruitment uses the existing encrypted resolved payload. Password reset/setup and welcome use the recipient's employee home company. Other recruitment uses the queue/application company. Notification emails and reminders use `NotificationRecipient.CompanyId`, rather than the user's possibly different home company.
- Notifications pin a resolved immutable version. When resolving to built-in, two nullable outbox fields store unrendered default subject/body, so subsequent catalog changes cannot rewrite newly queued notifications. No recipient values or live links are stored in these fields.
- Pinned rendering validates version ownership against code and company/global scope; invalid or inaccessible pins fail delivery rather than switching to another tenant or silently changing wording.
- Existing placeholder/link validation, antiforgery, immutable history, optimistic concurrency, serializable retry transactions, preview sandboxing, encrypted recruitment payloads and normal authorization checks remain in use.
- Company audits use `CompanyEmailTemplate` and the company ID; global audits retain `EmailTemplate` with NULL company. Metadata contains revision references and content hashes, not message text or runtime credentials. The System Setup audit reader recognizes both entities.
- `RecruitmentService.EmailReuse.cs` manages candidate email identity reuse, not template rendering; it needs no duplicate resolver. Recruitment Email Delivery continues reading the saved encrypted payload, including its already resolved subject.

## Files for this feature

| Area | Files |
|---|---|
| Migration | `Database/137_CompanyEmailTemplates.sql`, `Database/138_VerifyCompanyEmailTemplates.sql` |
| Models / mappings | `Models/SystemEmailTemplate.cs`, `Models/NotificationModels.cs`, `Data/EmailTemplateMapping.cs`, `Data/NotificationMapping.cs` |
| Template services | `Services/EmailTemplateAdminService.cs`, `Services/EmailTemplateRenderer.cs`, `Services/EmailTemplateCatalog.cs` |
| Delivery callers | `Services/RecruitmentMessaging.cs`, `Services/PasswordLinkService.cs`, `Services/NotificationRouter.cs`, `Services/NotificationWorker.cs` |
| Navigation / setup | `Services/NavigationPermissionService.cs`, `Services/DatabaseNavigationAccessMiddleware.cs`, `Services/ModuleCatalogPolicy.cs`, `Services/ModuleSetupService.cs`, `Services/ModuleSetupLifecycle.cs`, `Services/AccessRightSetupService.cs`, `Services/CompanyAuthorizationReadiness.cs`, `Pages/Dashboard/Module.cshtml.cs` |
| Audit display | `Services/AuditTrailCatalog.cs`, `Services/AuditTrailDisplay.cs` |
| Pages | `Pages/Dashboard/EmailTemplates.cshtml`, `Pages/Dashboard/EmailTemplates.cshtml.cs`, `Pages/Dashboard/CompanyEmailTemplates.cshtml`, `Pages/Dashboard/_EmailTemplateEditor.cshtml` |
| Styling / navigation | `wwwroot/css/email-templates.css`, `wwwroot/js/dashboard.js` |
| Tests | `tests/HRMS.Tests/CompanyEmailTemplateTests.cs`, `CompanyEmailTemplateHttpTests.cs`, `CompanyEmailNotificationTests.cs`, updates to `EmailTemplateHttpTests.cs`, `EmailTemplateMigrationTests.cs`, and `tests/ui/email-templates.logic.cjs` |

Earlier local Access Rights, parameter navigation and Read Guidance changes were preserved; they are not additional work attributed to this feature.

## Database changes

Migration 137 adds nullable `company_id` with a non-cascading company foreign key to template heads. It replaces the original SQL UNIQUE constraint with filtered unique indexes for global code and company/code. Versions retain their existing template relationships. The ownership trigger now makes company and code immutable, alongside existing no-delete/version protections.

Two nullable built-in snapshot fields are added to `notification_delivery_outbox`. A check constraint requires paired snapshots, no pinned version alongside a snapshot, a template key, and bounded body size. A small migration marker table prevents reruns from reseeding rights revoked later.

The new menu receives only corresponding View/Edit/Approve capabilities from existing global grants, for active groups/users with current company memberships. It does not seed company overrides or grant Create/Delete/Export. Existing permission rows are untouched.

## Verification

- Build succeeded, zero errors. Existing package vulnerability/nullability warnings remain; the build reports the existing `System.Security.Cryptography.Pkcs` 10.0.0 advisories. No package changes were made here.
- **111 regression tests passed**, covering email templates, company authorization, notifications and module lifecycle. A final expanded platform/global editor authorization test was rerun separately and passed.
- **12 UI checks passed**, plus JavaScript syntax and `git diff --check`.
- New SQL integration tests exercise an actual code-only-schema upgrade, SQL ownership guards, gated/idempotent migration, no reseeding after grant removal, two company wordings for one code, company/global/default resolution, pinning, default snapshots, stale versions, validation, restore/history/revert, company audits, real Razor endpoints, independent global rights, view/edit/approve denial, CSRF and forged company/version inputs.
- Password reset/setup and welcome tests check home-company wording; recruitment queue tests check sending-company wording; notification router/reminder/delivery tests check recipient-company wording and preservation after later publication.
- Disposable SQL fixture databases and recording mail senders were used for integration tests. No real test messages were sent by this verification.
- In the running local HRMS, both global/company pages opened. Company reference wording appeared beside the editor; previews used HQ Holdings Sdn Bhd; sidebar selection followed each editor. No live template was saved/published during browser checks.

Evidence is in the workspace `artifacts/company-email-2026-10-28/`: TRX results, screenshots and deployment logs.

## HRMS deployment performed

The user confirmed both applications/workers were stopped. The target was `HRMS` on `ORIGINAL-235-77\SQL19`.

A COPY_ONLY, CHECKSUM backup was created and verified with RESTORE VERIFYONLY:

`C:\Program Files\Microsoft SQL Server\MSSQL15.SQL19\MSSQL\Backup\HRMS_before_company_email_20261028_061921.bak`

137 and 138 completed successfully. Hash comparisons confirmed preservation of all original users, employees, roles, legacy/company/platform memberships, template versions and audits during deployment. Baseline: 14 users, 22 employees, 0 template heads/versions, 2,251 audits. Existing global permission rows remain 2; the company menu has 8 seeded company permission rows. No overrides or email messages were created by the migration.

The updated local app is running on port 7248. Read-only 138 verification also passed after restart.

For other machines: pull the updated `Main_New_UI` before allowing their HRMS instances to reconnect, keep the already approved `CompanyAuthorization:Enabled=true`, and restart their app/workers. Do not turn authorization off or run old setup migrations to bypass readiness. Migrations 137/138 have already been applied to the shared HRMS database; verify its current deployment state before running scripts again.

## Limits and recovery

- Live external SMTP receipt was not tested. Delivery tests use recording senders and inspect existing queue contracts.
- Old notification rows queued before this feature may lack a built-in snapshot. Their original historical catalog wording cannot be reconstructed; they retain the legacy built-in fallback. New queued notifications save the fallback snapshot.
- SQL Server owners can alter tables/triggers outside application controls; application checks do not protect against a database owner deliberately bypassing them.
- Remote machine code versions were not verified. Every instance must run the compatible update before company overrides are published.
- For recovery, stop all app/workers and coordinate a database restore from the verified backup together with the matching prior application version. Do not restore a shared live database after new business writes without reviewing data loss. An application-only downgrade is unsafe once company overrides exist.

To try the feature locally: System Setup → IT Setup → Company Email Templates → open a template → Customize or Save draft → Preview → Publish with an authorized approver permission and reason. Drafts leave live messages unchanged. Revert to global is available after a draft/publication exists, requires Approve, and keeps history.
