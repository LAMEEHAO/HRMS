# Employee Excel import

Implemented on `Main_New_UI`. GitHub publication remains separate.

## Using the feature

1. Open **Employee Management → Employee List → Import Excel** in the destination company.
2. Download the Excel template. Its Reference sheet lists the current company's branch codes, position codes, supervisor employee numbers, reference values and groups you may grant.
3. Fill the Employees sheet, one new employee per row. Keep headings unchanged. Use `YYYY-MM-DD` dates and plain numeric salary amounts. Keep identity, phone, statutory and bank numbers as Text.
4. Upload the `.xlsx` file. The system validates it and shows every row; expand **All fields** to review every uploaded value. Correct errors in Excel and upload again.
5. When every row is ready, tick the review confirmation and choose **Confirm import**. This creates the entire batch, or none of it if a row fails. Outcomes and optional account email warnings appear on the result page.

Maximum 100 employees / 2 MB per upload. Uploading never creates employee, salary or login records. Preview access expires after one hour; a cleanup worker removes expired encrypted payloads within approximately ten minutes while the app is running. Completion and cancellation remove the payload immediately. Each uploader can keep at most five pending previews per company; the latest 20 uploads are listed in their history.

## Data and permissions

- Reuses `AddEmployeeAccessService`: the actor needs company-wide Add Employee Create and View Sensitive rights, and an active unlocked account. Every server endpoint and service entry point checks access, including download, upload, history, preview, cancellation and confirmation. No new role or module grants are seeded.
- Preview and confirmation are bound to the authenticated uploader and active company. A request cannot select another company or import from someone else's preview. Preview payloads use ASP.NET Core Data Protection with company/user/batch-specific purposes. Shared deployments must retain the existing shared Data Protection key ring.
- Only new employees are supported. Existing records are never updated by import. Duplicate identities within the file or existing employee profiles are blocked; possible rehires must use the individual workflow. Duplicate login emails are blocked, including archived account emails.
- Department/job grade derive from the selected position; employee numbers derive from existing numbering logic. Branch, position, grade, reporting line, employment status, dates, required personal fields, salary and optional bank/statutory data use existing employee validation.
- Core employment, personal, contact, statutory and bank fields are supported. Add emergency contacts, dependants, education, previous employment and documents from the employee's profile afterwards.
- Leave both Login columns blank to import employee records only. Otherwise provide the person's real email and a grantable group code. Existing grant restrictions apply, including exclusion of System Developer / Super Admin groups and groups with powers the actor does not hold. No passwords or platform memberships come from Excel.
- Confirmation creates the normal initial assignment, encrypted personal records and initial salary history through `EmployeeCreationService`. A positive salary is required, as in individual creation. No payroll run, payment or payroll approval is performed by importing.
- All rows are revalidated inside the shared serializable transaction. RowVersion detects stale preview/cancel operations; the batch ID provides replay protection. Concurrent confirmations return the committed results without creating employees again.
- Setup links are sent only after commit and only for accounts requested in the workbook. Delivery/receipt failures do not undo employees. A crash after commit may leave an email marked pending; review the existing employee Login account card and resend there if needed. Confirming an already completed batch does not resend email.
- Audit events under `EmployeeImport` appear in the existing Employee Management Audit Trail. Employee and account audit events remain in their existing formats. Metadata includes actor/company/batch and created employee IDs, never uploaded identity, bank or statutory values. Original filenames and workbook contents are not written to logs.
- Workbook processing is bounded and rejects formulas, macros, external relationships, embedded objects, merged employee cells, changed headings and unsupported sheets. It supports inline/shared strings and the Excel 1900/1904 date epochs. Numeric identity/phone/bank fields are rejected rather than silently losing leading zeros. The interchange follows Microsoft's SpreadsheetML cell/relationship conventions: https://learn.microsoft.com/en-us/office/open-xml/spreadsheet/working-with-sheets

## Database deployment

`141_EmployeeExcelImport.sql` adds only `dbo.employee_import_batches`: ownership, expiry/status, encrypted preview, minimal result history and rowversion. References to companies and users do not cascade. No existing data, grants, accounts, salary records or audit history are changed. This extra table provides durable previews and replay protection across requests/restarts; process memory or browser-posted rows would not provide those guarantees.

After a verified backup, run in one approved connection targeting HRMS:

```sql
EXEC sys.sp_set_session_context @key=N'ApproveEmployeeExcelImport', @value=1;
-- Run Database/141_EmployeeExcelImport.sql
-- Run Database/142_VerifyEmployeeExcelImport.sql
```

Both scripts are version-controlled. Migration 141 is transactional/idempotent and targets only HRMS or disposable `HRMS_Tests_` databases. Verification checks the table, columns, non-cascading references, rowversion/indexes and payload lifecycle. The schema is additive and compatible with older app instances; those instances simply lack the new feature. Restart the local app after updating code. The existing CompanyAuthorization setting remains unchanged.

Rollback: deploy the previous application code while retaining the additive staging table and audit history. Do not delete employee records from a completed import as a rollback strategy; review/correct them through existing HR workflows.

## Verification and limits

Automated coverage includes XLSX parsing/limits, validation, preview-only behavior, encrypted staging, current-company ownership, actual saved company rights, optional login membership, account setup delivery using a recording sender, whole-batch rollback, concurrent/repeated confirmation, expiry, cancellation, stale versions, SQL migration gating/idempotency, audit redaction and real Razor HTTP forms/antiforgery.

The shared lifecycle helper now preserves the original SQL deadlock error when SQL Server has already rolled back a nested transaction, allowing its existing execution strategy to retry. Existing single-employee behavior is preserved.

Live SMTP delivery and a real 100-person production import are not exercised automatically. The first real upload should be reviewed carefully, including salary amounts and email ownership. Long batches and post-commit setup emails can take longer over remote database/SMTP connections. Existing package vulnerability and nullable warnings are tracked separately; no packages were added by this feature.

### Applied to HRMS on 28 October 2026

- Target verified: `ORIGINAL-235-77\SQL19`, database `HRMS`.
- Backup completed with COPY_ONLY/CHECKSUM and RESTORE VERIFYONLY: `C:\Program Files\Microsoft SQL Server\MSSQL15.SQL19\MSSQL\Backup\HRMS_before_employee_import_20261028_115943.bak`.
- Migration 141 and verification 142 passed. The new import table is empty; no sample employees were inserted into HRMS.
- Exact-row hash comparisons passed for users, employees, salary history, personal profiles, roles, legacy/company/platform memberships, module permissions and audit history.
- Preserved counts: 14 accounts, 22 employees, 19 salary-history rows, 2,255 audit events at deployment.
- Application build: zero errors; existing dependency/nullable warnings remain.
- Full .NET regression: **754 passed, 0 failed, 0 skipped**. This includes 26 import tests.
- Existing UI logic checks: **175 passed**.
- Real saved company authorization/login-membership test also passed independently after the full run.
- Automated Razor HTTP checks passed. After the Mac was unlocked, HRMS was restarted in the existing VS Code terminal at `http://localhost:7248`. The user's normal System Developer account opened Employee List, saw Import Excel and opened the new page against HRMS. The upload/preview UI was inspected separately with disposable test data: all 33 fields expanded and the page had no horizontal overflow. No test workbook was uploaded into HRMS.
- The template link was corrected to use the native `download` attribute so the shared dashboard navigation does not treat XLSX as HTML. The final Razor-only adjustment also fixes singular row/employee labels and adds browser-side confirmation-checkbox validation; server validation is unchanged. Hot reload applied successfully. Chrome's repeated-download prompt was allowed for `http://localhost:7248` with the user's explicit approval. The real-company template downloaded successfully to Downloads: valid XLSX ZIP, three sheets, 33 employee columns, 69 company/reference choices, and zero prefilled employees. No import records or employees were added to HRMS by desktop verification.
- No GitHub push performed.

Evidence is stored in the task's `artifacts/employee-import-2026-10-28/` directory (TRX, regression/UI logs and database deployment report).

## Changed files

- `Database/141_EmployeeExcelImport.sql`, `Database/142_VerifyEmployeeExcelImport.sql`: additive migration and verification.
- `Models/EmployeeImportBatch.cs`, `Data/EmployeeImportModelConfiguration.cs`, `Data/HrmsDbContext.cs`: durable batch model and mapping.
- `Services/EmployeeImportWorkbook.cs`: bounded SpreadsheetML template generation and parsing, without adding a package.
- `Services/EmployeeImportService.cs`, `Services/EmployeeImportRetentionWorker.cs`: ownership, encryption, validation/confirmation, idempotency, results and retention.
- `Services/EmployeeCreationService.ImportValidation.cs`, `Services/EmployeeCreationService.cs`: shared read-only employment/creation validation.
- `Services/EmployeeLifecycleService.cs`: preserve original transient SQL errors after a nested savepoint rollback fails.
- `Pages/Dashboard/EmployeeImport.cshtml`, `.cshtml.cs`, `wwwroot/css/employee-import.css`: upload, full-field preview, confirmation and history UI.
- `Pages/Dashboard/EmployeeList.cshtml`: Import Excel action guarded by existing creation permission.
- `Program.cs`, `Services/DatabaseNavigationAccessMiddleware.cs`, `Services/AuditTrailCatalog.cs`: service/worker registration, existing module guard and existing employee audit feed.
- `tests/HRMS.Tests/EmployeeImport{Workbook,Migration,Http,Scoped}Tests.cs`, `EmployeeImportTests.cs`: 26 automated tests.

Pre-existing local Platform Memberships UI edits are preserved separately and were not changed for this feature.

### Final desktop evidence

`hrms-import-live.png` shows the real HRMS page. `import-start.png`, `import-preview.png` and `import-expanded-fields.png` show the isolated preview. All 33 preview fields expanded, the preview body scrolls within its container, and the page itself did not overflow horizontally at the normal desktop viewport. `live-template-validation.txt` records the downloaded workbook integrity check. No mobile viewport was visually tested. The local app remains in the user's VS Code `dotnet watch run` terminal; no separate Codex-hosted HRMS app is left running.
