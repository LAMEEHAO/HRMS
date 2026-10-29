# Employee import column mapping

Branch: Main_New_UI. No schema migration or HRMS master/payroll/account data changes are needed. No GitHub push is included.

## Workflow

Employee List → Import Excel → upload an existing `.xlsx` → Match your columns → Apply mapping & validate → review every mapped employee → confirm import.

- Familiar headings get suggestions; ambiguous headings and generic email columns are not guessed. Suggestions are reviewed explicitly before mapping is applied. Unselected source columns are ignored.
- Every required field must have a source column, and each source column can be used only once. Optional fields may remain unselected. Login email and personal email are separate mappings; passwords cannot be mapped.
- A correctly ordered standard HRMS template continues straight to validation preview. It does not require an unnecessary mapping step.
- Upload options allow a worksheet tab name and header row (1–100). With no name, the Employees worksheet is preferred; otherwise the first worksheet is selected. Other sheets are not imported.
- Limits remain 2 MB / 100 employee rows. Flexible sheets support up to 64 source columns and workbooks up to ten worksheets. Existing ZIP/XML resource limits and formula, external-link, macro and merged-cell restrictions remain.
- Dates are ISO `YYYY-MM-DD` text or Excel numeric dates (1900/1904 epochs). Identity, phone, bank and statutory identifiers must remain Text in Excel to preserve leading zeros. Type validation follows the mapped destination rather than the source column position.
- Mapping changes column names/order, not business values. Branch/position/reference fields still need valid HRMS codes; use the downloadable Reference sheet. No new departments, positions, groups or companies are created automatically. Missing data must be supplied in the workbook.

## Storage and authorization

Reuses employee_import_batches and the existing per-user/company/batch Data Protection purpose. New flexible uploads store an encrypted source-sheet envelope; applied mappings are kept in that envelope. Existing encrypted array previews continue to work. Source data is never posted back as trusted hidden form rows.

The mapping endpoint checks the existing Add Employee Create + View Sensitive permission, authenticated uploader, active company, expiry, RowVersion and antiforgery token. It rejects malformed/out-of-range maps, duplicate source selections and missing required fields on the server. Mapping does not create employees. Confirmation still performs all shared employee validation inside the existing atomic transaction, with duplicate protection and replay handling.

Mapping activity is recorded in the existing EmployeeImport audit feed using batch/company IDs and a mapped-field count; no source headings, values, identity numbers or workbook contents are put into audit metadata. Retention, cancellation and completion clear source data under the same lifecycle as existing previews.

Deploy the updated code consistently on instances that will review new flexible uploads. Older versions understand only the earlier array payload, so they should not review new mapping uploads. No database migration, new grants or production test employees are required.

## Changed files

EmployeeImportWorkbook.cs shares the existing bounded XLSX reader between strict and flexible input. EmployeeImportColumnMapping.cs handles suggestions, structural validation and destination-aware conversion. EmployeeImportService.cs stores/loads the encrypted envelope and applies mappings. The existing EmployeeImport Razor page and page CSS contain worksheet/header options, field selection, sample rows and mapping submission. EmployeeImportMappingTests.cs and the existing HTTP integration test cover the extension.

## Verification

- App build passed with zero errors; 45 pre-existing nullable/dependency warnings remain, including the existing System.Security.Cryptography.Pkcs advisories.
- All 32 employee-import tests passed (none skipped), including mapping unit tests, SQL-backed ownership/company/permission/concurrency checks, and the Razor upload → mapping → validated preview → confirm flow. The HTTP flow was repeated successfully for browser verification.
- All 175 existing UI logic checks passed. The full application regression suite was not rerun for this extension.
- Desktop Chrome inspection of the isolated HTTP test showed 33 mapping selectors, the suggested Employee Name → Full name match, readable spacing and no page-level horizontal overflow. The screenshot uses fictional test data. No responsive/mobile visual claim is made.
- Restarted the user's local dotnet watcher in VS Code; verified the real localhost:7248 import page loads with the new upload instructions and worksheet/header options. No production employee was imported for verification.
- Disposable SQL test databases were cleaned up. No production schema migration or master/payroll/account edits were performed for column mapping. GitHub was not pushed.

Evidence: artifacts/column-mapping-2026-10-29 in the Codex task workspace contains the 32-test TRX, logs and mapping-page.png.
