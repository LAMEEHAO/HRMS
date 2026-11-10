# HRMS progress — 10 November 2026

- Connected appraisal cycles to Peer/360° feedback rounds and participant progress.
- Added participant filtering, standalone feedback and assigned-reviewer access to released summaries.
- Released feedback appears immediately in My Appraisal; official scores remain separate.
- Redesigned My Appraisal with header actions, next-step hero, automatic filters, compact reviews and collapsed cancelled records.
- Fixed the legacy 360° route and company group-membership delegation checks.
- Compensation Reviews was enabled in HRMS with an audit record; existing grants and payroll records were preserved.

Validation: clean build (existing unrelated warnings), 13 feedback integration tests, targeted Razor/privacy regression and 20 UI logic checks passed. Browser checks covered navigation, filters, disclosures and responsive layouts.

This push contains the local updates above. New commits on fukit and leave-payroll-new-UI have not been merged in this push. No database migrations were applied during this push.
