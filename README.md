# HQ HRMS Suite — C# / .NET 10 / Razor Pages

ASP.NET Core Razor Pages wired to SQL Server `HRMS`.

## e-Leave & Payroll integration

The e-Leave & Payroll workflows are integrated into the existing HQHRMS
application shell and authentication system. The module includes My Leave,
Leave Approvals, My Payslips (including PDF output), Payroll Run, Appraisal
Cycles, statutory EPF/SOCSO/EIS/PCB calculations, source styling, and leave
attachments.

Before using the module against an existing HRMS database, run
`Database/PayrollSchema.sql` once. The script is idempotent and additive: it
does not drop, rename, or replace existing HQHRMS tables or data.

The whole solution, including `Tools/SeedEmployeeAccounts`, targets .NET 10.

## Learning (LMS) integration

HQHRMS remains the application shell, authentication provider, navigation,
role model, and database context. The existing Learning sidebar item now
opens the LMS dashboard. The LMS includes course authoring for HR Manager and
Super Admin, learner catalog and tracking, modules/content blocks, quizzes,
progress, and PDF certificates.

Before using LMS on an existing HRMS database, run `Database/LmsSchema.sql`
once. It is an idempotent LMS-only schema extension; the application does not
alter production business data at startup.

## Sign-in

The application does not create demo accounts or sample business data. Sign in using an account and role provisioned in the existing HRMS database.

## Corporate KPI & Site Operational KPI

Super Admin and HR Manager can **view, add, edit, and delete/deactivate** both:

- Corporate KPI (`/Kpi`)
- Site Operational KPI (`/Kpi/Site`)

Other KPI-enabled roles (Building Manager, Staff) can view only.

## Staff performance management

The **Staff Scorecard** and **360° Appraisal** pages are restricted to the
**Super Admin** and **HR Manager** roles. The navigation hides both pages for
other roles, and Razor Page authorization also blocks direct URLs.

- **Staff Scorecard**: assign a scorecard, add KPIs, enter weighted KPI scores,
  add manager comments, automatically calculate the overall score, and approve.
- **360° Appraisal**: create an appraisal, assign a manager and up to two peer
  reviewers, view the reviewer register, calculate the weighted view, and
  approve the final appraisal.

The workflow uses the existing `Appraisals` and `KpiMetrics` structures; no
database migration is required.
