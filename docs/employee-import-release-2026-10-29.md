# Employee import release — 29 October 2026

Authorized for publication to Main_New_UI. Includes the employee Excel import, flexible column mapping, company-branded candidate form, Excel compatibility corrections and complete form design refresh. Earlier Platform Memberships styling is packaged in a separate commit.

## Database

The existing HRMS database passed Database/142_VerifyEmployeeExcelImport.sql on 29 October 2026: table/columns, non-cascading foreign keys, rowversion, indexes and payload lifecycle. Migration 141 is already installed. No additional database migration or production data edit is necessary for column mapping, branding or form styling. Verification performed no database writes.

For another database that does not have employee_import_batches, use the separately documented backup/approval/migration 141 and verification 142 procedure. Do not drop staging or audit history when deploying/rolling back application code.

## Deployment and verification

Deploy the complete updated application, including its embedded Data/Templates/EmployeeCandidateForm.xlsx resource. Restart HRMS processes with the updated code before reviewing newly uploaded mapping/candidate payloads; old versions support only the earlier payload format. Keep existing Data Protection keys and authentication/company-authorization settings.

The local VS Code app was restarted and a fresh candidate form downloaded from localhost:7248. Native Excel opened it without repair, displayed the current company logo and all sections, and showed two A4 pages with repeated header/logo and page numbers in print preview. No print job or real employee import was submitted for this verification.

Latest targeted regression: 55 passed, 0 failed, 0 skipped. Includes Open XML schema validation, logo dimensions and company isolation, workbook parsing/validation, encrypted preview ownership, permission/antiforgery checks, HR review and import confirmation. Earlier full import baseline: 754 .NET tests and 175 UI logic checks passed on 28 October; the complete suite was not rerun for the later mapping/form extensions. Existing unrelated compiler/dependency warnings remain.

See employee-excel-import-2026-10-28.md, employee-column-mapping-2026-10-29.md and employee-candidate-form-2026-10-29.md for implementation details and limitations. References there to “not pushed” describe the state at each earlier implementation/verification step.
