# Main_New_UI + fukit integration — 19 October 2026

## Sources and destination

- Destination: `Main_New_UI`, originally `38f3d5353a685b557db041619b14504d68c851d3`.
- Local recruitment UI changes were preserved in checkpoint `4ab9ee1` before merging.
- Source: `origin/fukit` at `74bc6b4` (seven incoming commits).
- GitHub already identifies `Main_New_UI` as its default branch. No remote default change is needed.
- Recovery refs: `backup/Main_New_UI-before-fukit-20261019` and `backup/fukit-source-20261019`.

The integration includes the entire source branch, not only selected recruitment files. No changes from the newer, unrelated leave/payroll branch are included.

## Recruitment integration decisions

- Keep fukit's dedicated recruitment stage pages, setup hub, field configuration, action permissions, status registry and pipeline services.
- Keep fukit's pre-hire/employee conversion, company-email validation, interview self-scheduling and table-based onboarding changes. Do not restore the retired onboarding board/checklist UI from the older destination.
- Preserve the destination's questionnaire cards, accessible compact interview actions, disclosure/confirmation controls, history/archive styling, bottom return navigation and recent UI refinements.
- Resolve retained form and service authorization against the corresponding new stage, with active legacy grants supported before migration. Overview or unrelated stage grants cannot substitute for candidate, requisition or offer privileges.
- Check company/organization scope before displaying company-wide stage lists and pipeline counts. Retain company checks and assigned-interviewer restrictions.
- Resolve historical recruitment notifications against the relevant stage permission without rewriting their stored module or audit data.
- HR requisition salary access uses requisition-stage permissions and the existing explicit HR membership checks, rather than requiring an unrelated vacancy grant. Salary remains hidden in requester drafts. Sensitive offer salary values are redacted in the new list for viewers lacking sensitive permission.
- Remove the incoming standalone New vacancy action. Retained direct creation handlers still redirect to requisitions or reject forged standalone POSTs. Linked vacancies appear only after final requisition approval; historical unlinked vacancies remain available.

## Database/deployment boundary

This merge does **not** apply schema or permission changes to live HRMS. The incoming scripts include form configuration (103/104), pre-hire fields (105/106), optional task retirement (106A), action permissions (107/108), stage/setup modules (109/110), permission migration (111/112), and retirement of combined modules (113/114).

An administrator must review and approve a backed-up deployment separately. In particular, migrate and verify permissions before retiring the old combined modules. Script 106A soft-retires existing tasks/templates; it must not be applied casually. The database setup tool includes several new scripts in its default sequence, so do not run it against live HRMS without this review.

Tests use uniquely named disposable `HRMS_Tests_*` databases and recorded/queued messages; no delivery worker or real email sender is run. EF-created test schemas validate application behavior, but do not constitute a rehearsal of the incoming SQL migration sequence against a production backup. That deployment rehearsal remains outstanding.

Existing approved requisitions without vacancy details are not fabricated or deleted: the existing authorized completion path remains available. Existing applications, documents, audit history and vacancy relationships are not rewritten by this Git merge.

## Verification

The first merged build passed, all 57 UI logic tests passed, and the initial full .NET suite passed 316/316. Additional regression coverage was then added for stage-specific permission routing, legacy compatibility, scope isolation and real Razor HTTP form/list requests after combined-module retirement. That expanded full run passed 332/332, including the retained forms and seven new stage pages.

Final verification of the integrated source passed **334/334 .NET tests** (including the notification regressions), **57/57 UI logic tests**, an application build with **0 errors**, and `git diff --check`. The tests cover requisition drafts/submission/approvals, HR/non-HR salary checks, forged/stale/duplicate requests, headcount and vacancy publishing restrictions, interviews, offers, pre-hire/onboarding, company isolation, documents and notifications. The real Razor HTTP test also exercises stage-only permissions with combined-module access disabled.

The application build has no errors. A NuGet vulnerability-metadata warning remains because its existing local cache is not writable; this is not a compilation failure, and vulnerability-feed verification is not claimed.

No push, live migration, real-email test, or account/permission edit is performed as part of this integration.
