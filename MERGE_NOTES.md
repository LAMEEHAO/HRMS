# e-Leave & Payroll merge notes

## Integration boundary

- HQHRMS remains the application shell, login/authentication system, dashboard,
  sidebar, role model, database context, and owner of all unrelated modules.
- The imported module lives under `Pages/HrPayroll` and retains the source
  Razor markup, page handlers, statutory calculators, PDF payslip generation,
  leave-upload flow, and module UI styling.
- Payroll styling is loaded only for `/HrPayroll` routes so other HQHRMS pages
  keep their existing appearance.

## Included workflows

- My Leave
- Leave Approvals
- My Payslips and PDF download
- Payroll Run and EPF/SOCSO/EIS/PCB calculations
- Appraisal Cycles

## Database setup

Run `Database/PayrollSchema.sql` once against the existing HRMS database. The
script is additive and idempotent. It does not drop or rename existing tables.

## Runtime

Both projects in `HQHRMS.sln` target .NET 10. The solution was verified with a
Release build using the .NET 10 SDK.
