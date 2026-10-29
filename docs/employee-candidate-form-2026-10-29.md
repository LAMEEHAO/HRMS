# Candidate employee information form

Implemented locally on Main_New_UI; no GitHub push. Reuses employee_import_batches and existing EmployeeCreationService. No additional schema migration or live employee, salary, account or permission changes are required.

## Workflow

Employee List → Import Excel → Download candidate form → candidate completes one workbook → HR uploads → reviews candidate fields → supplies employment, salary and optional login details → Apply HR details & validate → reviews all values → explicitly confirms import.

The existing bulk template and column-mapping workflow remain available. Candidate forms are recognized by their versioned Employee Form worksheet, fixed labels and field positions. An empty form is rejected. Formula, macro, external-link, size, identifier-as-text and date checks remain enforced. A candidate cannot supply employment/salary/login instructions through this format; only the 22 explicitly listed personal/contact/bank/statutory input cells are read. Unknown or ambiguous reference descriptions are rejected rather than guessed. Available demographic, bank and tax-residency names come from the active company's current/global reference values, without disclosing employee lists, salary, group or account information in the candidate workbook.

The workbook has four blue section headers, pale input areas, larger address fields, text-formatted identifier inputs, dropdowns for reference names, frozen instructions and portrait printing. The active company's name appears in the header. The hidden Reference worksheet supplies dropdowns. Worksheet protection guards formatting and labels only; it does not encrypt the file or establish authorization. HR should use its existing approved method for collecting completed personal-information files. No passwords are collected.

HR inputs are stored in the encrypted, owned/company-scoped one-hour preview, with RowVersion and antiforgery checks. Only the 11 allowed employment/account fields can be edited in that step. Candidate fields cannot be overwritten by posting hidden HR values. Preview alone never creates employee, salary or login records. Shared validation, atomic import, optional account creation and post-commit setup email behavior remain unchanged. Audit metadata excludes candidate values and salary/account fields.

Emergency contacts, dependants, supporting documents, education and employment history remain outside this core import and must be added through the existing profile workflow. They are explicitly identified as separate HR collection in the workbook; the form does not collect unsupported data that would be silently lost. The candidate form currently imports one employee at a time; bulk Excel remains the option for multiple employees.

## Files

- Data/Templates/EmployeeCandidateForm.xlsx: embedded base workbook authored/rendered using the spreadsheet artifact tool.
- HRMS.Login.csproj: embeds the workbook in published assemblies.
- Services/EmployeeCandidateForm.cs: versioned field layout, bounded extraction, company wording, dropdowns, input protection and print setup.
- Services/EmployeeImportWorkbook.cs, EmployeeImportColumnMapping.cs, EmployeeImportService.cs: reuse the safe reader and encrypted preview envelope; add candidate reference resolution and restricted HR review.
- Pages/Dashboard/EmployeeImport.cshtml(.cs), wwwroot/css/employee-import.css: candidate/bulk download choices and structured candidate/HR review.
- tests/HRMS.Tests/EmployeeCandidateFormTests.cs and EmployeeImportHttpTests.cs: form/protection/invalid-input tests, ownership and permission checks, optimistic concurrency, no early creation, and both Razor import workflows.

## Verification

35 import/form tests passed, none skipped, including SQL-backed tests in disposable databases and the HTTP upload → HR review → validation → confirmation flow. 175 UI logic checks passed. The final input protection adjustment was also verified by rerunning the focused workbook tests. Build succeeded; existing nullable/dependency warnings remain. Broader browser specs require a browser runtime and were not established by the Node logic checks. The full application regression suite was not rerun for this extension.

Rendered both halves of the workbook and checked section layout, labels, input areas and instructions. Excel desktop typing/printing has not been verified in native Microsoft Excel. Restart local HRMS instances with the new code before handling candidate previews. No live HRMS test employees were created and no database migration is needed for this extension.

Desktop verification: restarted dotnet watch run in the user’s VS Code terminal, loaded the updated localhost:7248 import page, and successfully downloaded the company-branded candidate form through its new link. Re-imported that actual download into the spreadsheet rendering tool and verified the visible name, input fields and dropdowns. Evidence is in the Codex task workspace artifacts/candidate-form-2026-10-29.

## Excel compatibility correction

The first generated download duplicated pageMargins and placed dataValidations/printOptions after the base workbook's pageMargins. Microsoft Excel repaired or discarded the worksheet even though the earlier renderer and importer accepted it. EmployeeCandidateForm.Template now replaces its owned settings before writing them in schema order, updates existing sheet properties, avoids duplicate workbook content-type overrides, and omits empty definedNames.

Added DocumentFormat.OpenXml 3.5.1 to the test project only. Two regression cases validate the entire generated package with Microsoft's OpenXmlValidator, with and without dropdowns. Both failed against the previous generator and pass after correction. All 37 import/form tests passed, including disposable-SQL and Razor HTTP workflows. Existing dependency warnings remain. No database migration/data changes or GitHub push.

Native Microsoft Excel verification on the user's Mac: downloaded the corrected workbook from localhost:7248; opened it with the full A1:H45 form and no repair warning; typed a fictional value into the unlocked E8 field and saved; confirmed the HRMS reader extracted the saved value; opened a separate clean blank copy without a repair warning. The tested download was then restored to blank. Normal typing works in input fields; Excel may reject pasting a clipboard range onto merged cells, so use cell edit mode/the formula bar for text pastes. No broader Excel-version or printing guarantee is claimed.

The clean corrected file and Excel screenshot are in the task workspace artifacts/candidate-form-excel-fix-2026-10-29. Older downloaded files are unchanged and should be replaced with a fresh download.

## Company logo header

Candidate downloads now resolve the active company from the authenticated workspace and read that company's current LogoUrl. The existing name header is retained when no logo is configured. When a logo exists, it is embedded as a PNG in a centered white B2:C3 panel next to the company name and form title. The picture keeps its proportions within 148×96 display pixels and both header rows are 42pt high. Images are re-encoded with the existing bounded PictureProcessor and only transparent outer padding is trimmed. No live links, cookies, or authentication tokens are embedded in the workbook. Image detail remains limited by the original saved logo.

CandidateFormLogo supports the encrypted managed ProfileImages store, the existing uploads/company-logos path, and public HTTP/HTTPS logo URLs. Managed reads require the exact company ID, COMPANY kind and no employee target. Remote downloads have byte/time limits, no credentials/cookies/proxy/redirects, and a DNS-validated public address pinned to the socket connection. PNG, JPEG and WebP use the existing decoder restrictions. Missing/unreadable/unsupported configured images return an actionable error instead of silently producing an unbranded form. The candidate download uses native navigation so such an error can return to the page instead of saving HTML as an XLSX.

Files added: Services/CandidateFormLogo.cs, Services/EmployeeCandidateFormBranding.cs, tests/HRMS.Tests/CandidateFormLogoTests.cs. Updated EmployeeCandidateForm, EmployeeImportService, the EmployeeImport page/model. Reuses existing company logo data and image storage; no database migration or live data changes.

Verification: all 55 import/form/logo tests passed, none skipped, including Open XML validation with a logo and dropdowns, wide/tall/square dimensions, importer roundtrip, active-company isolation, foreign image rejection, unsafe remote addresses and missing/corrupt images. All 175 UI logic checks passed. Read-only checks loaded the configured HQ Holdings and Original Intelligence logos and rendered their different headers. Downloaded the real HQ form from localhost:7248, confirmed the embedded PNG and company name, and opened that exact download in native Excel with no repair warning. Its header/logo are visibly aligned. Native printing and every possible third-party logo format/host have not been verified. Existing unrelated build/dependency warnings remain. No GitHub push.

Evidence: task-workspace artifacts/candidate-form-logo-2026-10-29 contains the actual downloaded form, native Excel screenshot, rendered HQ/OI samples and test logs. The HQ/OI sample workbooks are visual checks only; download through HRMS for current reference lists. A previously opened workbook with user edits was left untouched.

## Full form design refresh

Rebuilt the embedded base workbook with a unified white header, thin blue top rule, company name/title/caption beside the logo, and a compact pale instruction panel. The same structure uses initials when no logo exists. Numbered section bands now use blue number blocks and quiet indigo headings. Required labels are emphasized; optional labels are lighter. Alternating pale input fills, consistent 28pt rows and 50pt address rows improve readability. A completion checklist and a quieter version footer finish the form. Removed the large frozen banner so scrolling uses the full working area.

All 22 candidate input locations, exact field labels and the v1 contract marker remain compatible. HR review, active-company logo resolution and permissions are unchanged. The artifact-tool builder is retained at scripts/build-employee-candidate-form.mjs; the application still embeds the saved XLSX and has no new runtime Node dependency. EmployeeCandidateFormBranding now populates this common header instead of replacing it with a separate dark title box.

Print setup defines B1:H43 as the print area, repeats rows 1–6, inserts a section break after the contact section, and adds page numbers. Native Excel print preview confirmed two A4 pages with the company header/logo repeated on page two. No physical print job was sent.

Verification: all 55 import/form/logo tests passed, none skipped, after rebuilding the template, including complete Open XML validation and the candidate/HR upload-confirm workflows in disposable databases. Downloaded a fresh form through local HRMS, rendered both halves and opened the exact download in native Excel without a repair warning. Reviewed the top, bottom and print preview. Restarted HRMS in the user's VS Code terminal. No production migration, live employee/payroll edits or GitHub push. Existing unrelated compiler/dependency warnings remain.

Evidence: task-workspace artifacts/candidate-form-design-2026-10-29 contains the actual downloaded workbook, both rendered halves, native header/footer/print-preview screenshots and test evidence. Existing user-filled workbooks were left untouched.
