# Recruitment management — deployment and acceptance

Branch: `Main_New_UI`. Uses the existing HRMS database and existing employee creation workflow. No replacement employee, account or company tables.

## Workflow

1. **Hiring Requests**: any user with access to the Recruitment Management page can request a position in the selected company and maintain their own draft; approval actions still require approval rights. When that login is linked to an active employee in the company, the employee reference is retained; otherwise the requesting user is recorded through the permanent audit fields. Company-scoped grants allow all company departments. Save a draft, select distinct approvers and submit. The requester cannot approve their own request. Two ordered approval levels are used.
2. **Recruitment Management → Requisitions**: assigned approvers approve/reject. Create vacancy pre-fills the approved position, requester and remaining headcount. Existing direct recruitment remains supported. A headcount excess requires an approver's recorded override reason.
3. **Job postings**: record board, HTTPS advert URL, dates and notes. Expiry is derived when displayed. Remove posting changes its status, retaining history. Board publishing is manual.
4. **Application & screening**: an open vacancy exposes a protected public application link. The server derives the company and vacancy from the signed token and rechecks opening/closing dates, status and available openings on every request. Candidates provide contact/address, source, expected salary, notice period, cover note, education, employment, referees with consent, CV and declaration. Drafts use an expiring private link and encrypted payload; identity, statutory and bank data remain deferred. Submission creates `New`, queues candidate/recruiter notices, and same-vacancy duplicate email/mobile applications receive a neutral response. HR filters the company-scoped workspace, records append-only screening assessments, and moves `New → Screening → Shortlisted / On Hold / Rejected / Withdrawn`. Shortlisting is only a handoff: interview creation remains a separate action.
5. **Interviews**: assign company employees and a lead interviewer; paste an HTTPS meeting link. Calendar emails carry company-local display times, a stable event UID and incrementing sequence. Candidate clashes are blocked; interviewer clashes require acknowledgement.
6. **My Interviews**: only assigned interviews and limited background/CVs; only the interviewer's own feedback. No identity, statutory or demographic details. HR reviews all feedback and records the decision directly inside the candidate or interview details. Decisions lock feedback. Next round and Proceed to offer open their corresponding forms.
7. **Job offers**: Draft → Pending approval → Approved → Sent. The author cannot approve their own offer. Candidate acceptance/decline uses a single-use link; manual acceptance requires approval permission. Accepted offers are immutable. HR can resend a fresh offer/prehire link; old unused links are revoked.
8. **Post-acceptance details**: the candidate supplies identity, date of birth, optional demographic/work-pass/statutory information and consent. Identity/statutory values are encrypted and identity is blind-indexed. Conversion requires the completed identity/contact/consent information.
9. **Convert to employee**: choose branch, supervisor, employment type, probation and login/user group. Employee record, login account, assignment/salary history, copied background and statutory data (including bank account and emergency contacts), status history (Application HIRED) and welcome outbox entry commit together. The recruitment pipeline terminates at conversion. No default password appears in email. Password setup tokens are issued at delivery so time spent queued does not consume their lifetime.
10. **Lifecycle completion**: With all statutory, personal, bank, and emergency contact details submitted prior to conversion, the recruitment pipeline terminates at conversion (application status HIRED). The employee is ready for standard employment management.

`/Recruitment/Apply?token=...` is the protected public vacancy entry point. `/Recruitment/Candidate?token=...` handles the private resumable APPLICATION draft plus OFFER and PREHIRE purposes. Company scope comes only from server-validated tokens. No public company/application ID is trusted. Do not forward or log bearer links.

## Database

New paired migration/verification scripts: **055–080**, **133–134**, **181–182**, and **183–184**.
- **055–080**: Earlier recruitment foundation and Phase 1 requisition-to-vacancy workflow, `Shortlisted` and `On Hold`, cover-note/shortlist fields, append-only structured screening assessments, and company-workspace indexes.
- **133–134**: Candidate form versioning and configuration snapshot.
- **181–182**: Fill-up data sync extensions: adds `availability_date` to `job_applications`, `occupation` and `years_known` to `applicant_references`, `commencing_salary` to applicant and employee employment histories, `place_of_birth` and `academic_honors` to applicant personal details and employee personal profiles, `honors_awards` to applicant and employee education, and creates new tables `employee_languages`, `employee_professional_memberships`, and `employee_conflicts_of_interest`.
- **183–184**: Restore vacancy approval capability: restores `supports_approve = 1` on `RECRUITMENT_VACANCIES` (which had been inadvertently cleared during earlier access cleanup) so headcount limit override approvals function properly, and grants approve rights to Super Admin and System Developer.

### Data Sync & Privacy Decisions
- **Health & IR Records**: Medical illness/hospitalization details and Industrial Relations (IR) screening flags remain encrypted exclusively inside `ApplicantFillUpSubmission.ProtectedPayload` (PDPA 2010 compliance and sensitive data minimization). They are visible to HR in the application review but are never copied into unencrypted employee tables.
- **Academic Honors vs Degree Honors**: Specific honors/awards for individual qualifications are recorded on each education record (`HonorsAwards`), while broad scholarships, honorary societies, and extracurricular activities are stored globally on the personal profile (`AcademicHonors`).
- **Referee Details**: Referee occupation and years known persist on `applicant_references` for recruitment auditing. There is no employee referee table.
- **Payload Decryption Guard**: During conversion (`ConvertAsync`), if an applicant fill-up submission exists and cannot be decrypted, conversion is blocked with an explicit error to prevent silent data omission.
- **Correction Link Prefill**: When HR re-opens a form for correction, the invitation draft is seeded with the decrypted latest submission payload, preserving the candidate's existing inputs.

The user authorized applying verified scripts to the shared HRMS database. Each set was rehearsed in a transaction and rolled back before application. Scripts are repeatable, do not hard-delete recruitment records, and do not overwrite existing role grants. The combined `MANAGER_SUPERVISOR` default is handled by 067. Administrator-deleted modules are not resurrected.

For another installation, back up the database, stop competing deployments and run from the repository root:

```sh
dotnet run --project Tools/DatabaseSetup -- --project-dir "$PWD" --recruitment-only --rehearse
dotnet run --project Tools/DatabaseSetup -- --project-dir "$PWD" --recruitment-only
dotnet run --project Tools/DatabaseSetup -- --project-dir "$PWD" --recruitment-only --verify-only
```

`--recruitment-only` expects the existing installation through 054. Full setup includes these scripts. Database sequence values can advance during rollback-only rehearsals/tests; this is normal and not missing business records.

## Configuration required before external use

Use environment variables or user secrets; never commit credentials:

| Key | Purpose |
| --- | --- |
| `Recruitment:PublicBaseUrl` | Public HTTPS HRMS origin/base path reachable by candidates; loopback HTTP allowed for development only |
| `Recruitment:Smtp:Host` / `Port` | SMTP host; default 587 with mandatory STARTTLS, 465 uses implicit TLS |
| `Recruitment:Smtp:Username` / `Password` | Provider-issued SMTP credentials |
| `Recruitment:Smtp:From` / `FromName` | Authorized sender address and display name |
| `Recruitment:Smtp:ReplyTo` | Shared recruitment mailbox |
| `Recruitment:Files:Path` | Private persistent directory, outside `wwwroot`; default `App_Data/recruitment-files` |
| `Recruitment:Files:ScannerPath` | Trusted ClamAV-compatible scanner executable, invoked without a shell with `--no-summary <file>`; exit 0 means clean |

All app instances need the existing shared Data Protection key ring and access to the same private document storage. Back up keys, database and files together. Restrict storage/scanner and database access to the application account. Configure the reverse proxy not to log candidate/reset query strings; application request-start logging is suppressed, but upstream logs are outside this code's control.

SMTP is **not configured on the tested workstation**. Email delivery and receipt through a real provider have not been verified. Missing SMTP leaves encrypted messages queued, without failing business transactions. Configuring SMTP later can deliver existing pending messages: review **Email delivery** first. Failures retry with backoff up to five attempts; HR can retry failed items. Delivery is at-least-once: an SMTP acceptance followed by a process crash may cause a duplicate email.

Uploads accept PDF/DOC/DOCX/JPG/PNG up to 5 MB each, five documents per application. Extension, MIME, signature and checksum checks run. Without a working scanner, files remain quarantined and downloads fail closed. Do not disable this protection to make uploads downloadable. Actual malware-scanner integration still needs deployment verification.

System Parameter Setup exposes:

- Hiring requisitions always use two ordered approvals: a requester-selected first approver followed by an automatically assigned Super Admin for the current company.
- `RECRUITMENT_INVITATION_DAYS`: 1–30, default 7.
- `RECRUITMENT_DECISION_DAYS`: 1–30, default 3 weekdays (weekends skipped; no public-holiday integration).

These follow company override/global-default behavior. **Recruitment Management** starts with Requisitions followed by the five hiring stages. **Recruitment Tools** is a separate sidebar, Module Setup and Access Right Setup page containing job postings and candidate invitations. System / Delivery status is available there only to System Developer and Super Admin accounts. Hiring decisions are embedded in candidate/interview details. The older Internal Job Vacancies, Department Vacancies, Candidates, Interviews, Hiring Requests and My Interviews menu records are archived and their grants revoked, so the sidebar, Module Setup and Access Right Setup expose only the two consolidated Recruitment pages.

## Repeatable verification

Phase 2 verification on 7 October 2026:

- Build succeeded with zero errors (the existing unrelated nullable/unread-parameter warnings remain outside Recruitment).
- All 72 rollback-only recruitment checks passed; no test employee/application records or emails were retained/sent.
- HTTP rendering checks passed for all three assigned companies, including Module Setup and Access Right Setup; administrator-only Email delivery access and anonymous application/invitation cache and antiforgery protections also passed.
- Scripts 055–080 were rehearsed, applied and verified successfully against the existing HRMS database.
- Browser checks covered the candidate workspace, candidate details and protected public application form at desktop and 390-pixel mobile widths. Filters, status cards, form fields and page widths remained usable without horizontal page overflow, and no browser console errors were observed.

These checks do not substitute for the external SMTP, scanner and public-link acceptance checks below.

```sh
dotnet build
dotnet run --project Tools/RecruitmentCheck -- "$PWD"
# Optional read-only HTTP rendering/security checks against the local running app:
dotnet run --project Tools/RecruitmentCheck -- "$PWD" http://localhost:7248
```

The integration test uses the configured HRMS connection and a serializable rollback-only transaction, synthetic `example.invalid` records and a temporary encryption key ring. It sends no email and retains no employee/application/test-account records. Run off-peak: serializable tests can briefly block concurrent writers. The HTTP verifier uses a short-lived in-memory test ticket only for localhost and never prints/persists credentials or cookies.

Acceptance checks cover request self-approval/order, both approval levels, linked vacancy, invitation hash/draft/CV requirement/single-use behavior, calendar sequence, offer approval separation, candidate response replay protection, encrypted prehire data, atomic conversion/login/tasks/welcome, password-token database mapping and locked/unassigned interviewer feedback. HTTP checks render recruitment lists/add forms and workflow tabs for both assigned companies, Module Setup/Access Right Setup, and verify anonymous invalid-link/no-store/antiforgery behavior.

Before production release, also test with real HOD/interviewer/HR accounts, a controlled SMTP mailbox, an approved antivirus installation and the public HTTPS URL. Verify multi-device drafts, mobile layout, delivery/retry, CV download permissions and actual calendar updates in your mail client. Do not use real applicants as test fixtures.

## Intentional boundaries

- Manual JobStreet/SEEK posting, pasted Zoom/meeting links and manual mailbox tasks; extension interfaces are present, no vendor API integration.
- Documents stay on the recruitment application; not copied into employee documents.
- Automatic retention/anonymization and holiday-aware deadlines are not implemented. Set an organizational retention policy before collecting real applicant data.
- Candidate prehire collection follows the user's decision to defer sensitive details until acceptance, overriding the original prompt's initial-form identity collection.
- Existing unrelated payroll/leave EF precision warnings are not changed by this recruitment task.
- During final testing, the shared local server also logged an unrelated Company creation failure: `Company.cshtml.cs` composes `SELECT NEXT VALUE FOR dbo.seq_companies` through `SingleAsync`, which SQL Server rejects as a derived-table sequence query. That existing page was not modified in this recruitment task; it needs a separate fix before claiming system-wide acceptance.

## Recruitment Redesign & Modular Restructure (October 2026)

### Target Architecture
1. **Dedicated Stage Modules**:
   - `recruitment-overview`: High-level pipeline stage counts and pending "Needs action" items.
   - `recruitment-requisitions`: Department hiring requests, HR review, approval progress.
   - `recruitment-vacancies`: Vacancies, external postings, public careers portal, invitations.
   - `recruitment-candidates`: Candidate dossier, screening assessment, pre-interview questionnaire, hiring decision.
   - `recruitment-interviews`: Round scheduling, self-scheduling slot links, scorecards.
   - `recruitment-offers`: Offer preparation, approval workflow, formal letters, candidate response, employee conversion.
   - `recruitment-onboarding`: Retired by migration 122; historical data retained. Legacy bookmarks redirect to Offers.
   - `recruitment-setup`: Setup hub page linking to dedicated configuration modules.

2. **Setup Hub Child Modules**:
   - `form-fields-setup`: Candidate application, pre-hire, and offer form field customizer.
   - `requisition-approval-setup`: Requisition HR review routing rules by department.
   - `offer-approval-setup`: Multi-step job offer approval workflows and approver assignments.
   - `interview-templates-setup`: Scorecard criteria templates and rating anchors.
   - `onboarding-stages-setup`: Retired by migration 122; legacy bookmarks redirect to Recruitment Setup.
   - `recruitment-reference-lists`: Filtered view of recruitment reference values.
   - `recruitment-email-delivery`: Outbox delivery queue monitoring and manual retry.

3. **Generic Named Actions**:
   - Schema: `dbo.module_actions` and `dbo.role_module_action_permissions`.
   - UI: Managed in Module Setup and Access Right Setup with custom checkboxes per module.
   - C# API: `navigationPermissionService.GetModuleAccessAsync(...)` exposes `CanDo(actionCode)`.
   - Seeded actions: `candidates.view_sensitive_contact`, `candidates.record_decision`, `candidates.archive`, `offers.prepare`, `offers.send`, `offers.approve`, `offers.convert_to_employee`, `vacancies.publish_posting`, `vacancies.close`, `requisitions.hr_review`, `onboarding.complete_task`, `setup.manage_email_delivery`.
   - Conversion guards: company-scoped Offers Create + Edit + View sensitive AND Employee List Create + View sensitive, consistently enforced by list hints and the conversion service. Named-action metadata remains retained; it cannot bypass these capability checks.

4. **One Status System**:
   - Central registry: `RecruitmentStatusRegistry.Resolve(code, stage)`.
   - Shared pill component: `_StatusPill.cshtml` with CSS color tokens (`info`, `warning`, `success`, `danger`, `neutral`).
   - Dynamic stage and next step derivation: `RecruitmentNextStep.ForCandidate`, `ForVacancy`, `ForOffer`, `ForRequisition`, `ForInterview`.
   - Safe fallback: Unrecognized statuses render a neutral pill with the raw code (never blank, never "Not provided").

5. **Migrations Applied and Verified on Live Database**:
   - `107_ModuleActionsAndPermissionsSchema.sql` & `108_VerifyModuleActionsAndPermissionsSchema.sql`
   - `109_StageModulesAndSetupHubModules.sql` & `110_VerifyStageModulesAndSetupHubModules.sql`
   - `111_MigrateRecruitmentPermissions.sql` & `112_VerifyMigrateRecruitmentPermissions.sql`
   - `113_RetireCombinedRecruitmentModules.sql` & `114_VerifyRetireCombinedRecruitmentModules.sql`

## Public Career Portal (October 2026)

### Overview
A public, no-login careers portal hosted on the HQHRMS platform allowing external job seekers to browse open positions, filter by company/department/location/employment type, review job specifications, and apply directly via a secure server-generated token redirect.

### Architecture & Public Endpoints
- `/careers`: Unified public portal showing open vacancies across all active companies, with company, department, location, employment type filters and full-text search.
- `/careers/{companySlug}`: Dedicated company-branded career page with custom intro headline, text, accent colour, contact email, and pre-filtered job list.
- `/careers/{companySlug}/{jobSlug}`: Public job detail view with company branding, job requirements, benefits, closing date, canonical tags, Open Graph meta tags, and `schema.org/JobPosting` JSON-LD structured data.
- `/careers/{companySlug}/{jobSlug}/apply`: 302 HTTP redirect generating a secure, signed vacancy application token using `CreatePublicVacancyTokenAsync` and routing to the existing application flow at `/Recruitment/Apply?token=...`.
- `/sitemap.xml`: Auto-generated XML sitemap listing indexable public careers and active job detail URLs.
- `/robots.txt`: Search engine crawling directives allowing `/careers` and disallowing `/Recruitment/` and `/Dashboard/`.

### Visibility & Publishing Rules
A vacancy is visible publicly on the career portal if and only if **all 9 criteria** are met (centralized in `RecruitmentRules.IsPubliclyVisible` and `GetPublicVisibilityStatus`):
1. The company is active (`IsActive = 1`) and not deleted (`DeletedAt IS NULL`).
2. The company career portal is enabled in `company_career_settings` (`IsEnabled = 1`).
3. The vacancy is not archived (`ArchivedAt IS NULL`).
4. The vacancy is active (`IsActive = 1`) and in `OPEN` status (`StatusCode = 'OPEN'`).
5. Linked job requisition (if any) is approved (`APPROVED` or `FULFILLED`).
6. Today's date is on or after the vacancy `OpeningDate`.
7. Today's date is on or before the vacancy `ClosingDate` (if specified).
8. Remaining openings > 0 (`Openings > ReservedOpenings`, where reserved = accepted offers + hires).
9. An active `JobPosting` on the `COMPANY_SITE` platform exists and has not expired (`Status = 'ACTIVE'`, `ExpiryDate IS NULL OR ExpiryDate >= Today`).
10. The vacancy has a valid unique public slug.

### Closed Jobs: 404 vs 410 Distinction
- If a requested URL slug corresponds to a job that was previously published (`COMPANY_SITE` posting exists historically) but is no longer public: returns **HTTP 410 Gone** with a friendly "Job opening is no longer accepting applications" page and a link back to `/careers`.
- If a requested URL slug does not exist, belongs to another company, or was never published (draft): returns **HTTP 404 Not Found**. Never exposes that an unpublished or draft vacancy exists.

### Output Caching & Maximum Delay
- Public portal list and detail endpoints (`/careers`, `/careers/{companySlug}`, `/careers/{companySlug}/{jobSlug}`) use ASP.NET Core Output Caching (`careers-cache`) with a duration of **120 seconds**, varied by query string parameters.
- **Maximum Delay Note**: When HR closes a vacancy or unpublishes a job from the career portal, the change takes effect immediately in the database, but cached HTTP responses for anonymous visitors may persist for **up to 120 seconds** before expiring. Pages handling applications (`/Recruitment/Apply`, token generation, etc.) are never cached.

### Abuse Protection
- **Rate Limiting**: Rate limit policy `careers-browse` protects `/careers*` with looser browsing thresholds, while maintaining the strict `recruitment-public` policy on application endpoints.
- **Honeypot**: Hidden input `<input type="text" name="WebsiteUrl" class="sr-only" tabindex="-1" autocomplete="off" />` on the application start form. Bots populating this field are rejected silently with a generic message.
- **Minimum Form Elapsed Time**: Enforces a minimum 3-second elapsed time threshold via protected token `RenderTimeToken`. Submissions completed in under 3 seconds are rejected silently as automated bot submissions.

### HR Management Controls
- **Vacancies & Postings Page (`recruitment-vacancies`)**:
  - "Publish to Careers" / "Unpublish" toggle button (requires `vacancies.publish_posting` permission) managing the active `COMPANY_SITE` posting with expiry defaulting to vacancy closing date.
  - "Public / Not Public" status pill with reason tooltip derived from `RecruitmentRules.GetPublicVisibilityStatus`.
  - "Preview" button using the existing preview token flow.
  - "Copy Link" button copying the direct public career job URL to clipboard.
  - "Career details" modal allowing HR to update `PublicSummary`, `PublicBenefits`, and toggle `ShowSalaryOnCareerPage` (with warning callout).
- **Setup Hub Module (`career-page-setup`)**:
  - Accessible under Recruitment Setup Hub.
  - Configures company public slug, enable/disable toggle, intro headline, intro text, accent hex colour, contact email, and custom privacy notice URL. All changes are validated and recorded in audit logs.

### Database Migrations (116 & 117)
Run the following scripts in order against the `HRMS` database. **Always take a full database backup before running migrations**:

1. **Migration 116**:
   - Run: `Database/116_CompanyCareerSettingsAndVacancyPublicFields.sql`
   - Verify: `Database/116_VerifyCompanyCareerSettingsAndVacancyPublicFields.sql`
   - Creates `dbo.company_career_settings`, adds `public_slug`, `public_summary`, `public_benefits`, and `show_salary_on_career_page` to `dbo.job_vacancies`, creates unique filtered index `UQ_job_vacancies_company_public_slug`, seeds settings for existing companies, and backfills slugs for existing vacancies.
2. **Migration 117**:
   - Run: `Database/117_CareerPageSetupModule.sql`
   - Verify: `Database/117_VerifyCareerPageSetupModule.sql`
   - Registers child module `CAREER_PAGE_SETUP` (`career-page-setup`) under `RECRUITMENT_SETUP`, ensures `vacancies.publish_posting` and `vacancies.close` actions exist in `dbo.module_actions`, and grants permissions to `HR_MANAGER` and `SUPER_ADMIN`.

Execution via DatabaseSetup CLI tool:
```sh
dotnet run --project Tools/DatabaseSetup -- --rehearse
dotnet run --project Tools/DatabaseSetup
dotnet run --project Tools/DatabaseSetup -- --verify-only
```

### Manual Acceptance Checklist
1. **Public Browsing**:
   - [ ] Navigate to `/careers` as an unauthenticated visitor. Verify that only open, active, published vacancies appear.
   - [ ] Test filter chips: Company, Department, Location, Employment Type. Verify job cards update dynamically.
   - [ ] Open a job detail page: verify company branding accent colour, title, department, location, description, requirements, benefits, and closing date.
   - [ ] Verify salary is hidden unless HR explicitly enabled `ShowSalaryOnCareerPage`.
   - [ ] View page source: verify canonical URL, Open Graph tags, and `schema.org/JobPosting` JSON-LD are well-formed without unescaped script tags.
   - [ ] Click "Apply now": verify 302 redirect to `/Recruitment/Apply?token=...` pre-loading the application form.
2. **Abuse Protection**:
   - [ ] Submit `/Recruitment/Apply` in under 3 seconds: verify form rejects submission.
   - [ ] Inspect `/robots.txt`: verify `Allow: /careers` and `Disallow: /Dashboard`.
   - [ ] Inspect `/sitemap.xml`: verify XML list contains published job URLs.
3. **Closed & Unlisted Jobs**:
   - [ ] Request `/careers/company/non-existent-slug`: verify HTTP 404 response.
   - [ ] Unpublish an active vacancy from HR dashboard: wait up to 120s (cache window) and request job detail URL: verify HTTP 410 Gone page.
4. **HR Dashboard Controls**:
   - [ ] Log in as HR Manager or Super Admin and navigate to Vacancies (`/Dashboard/hr-manager/recruitment-workflow/recruitment-vacancies`).
   - [ ] Verify "Public" / "Not Public" status pill and tooltip reason.
   - [ ] Click "Publish to Careers": verify `COMPANY_SITE` posting is created and pill changes to "Public".
   - [ ] Click "Career details": update summary, benefits, and enable salary display. Verify warning appears.
   - [ ] Click "Copy link": verify clipboard receives the public URL.
   - [ ] Navigate to Recruitment Setup Hub -> Career Page Settings (`/Dashboard/hr-manager/career-page-setup`): update intro headline and accent colour, save and verify audit log.
