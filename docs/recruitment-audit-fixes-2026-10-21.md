# Recruitment audit verification and local fixes — 21 October 2026

Branch: `Main_New_UI`, starting from `c7c57b6`.

The supplied report was a static review of a different archive, not a runtime test of this branch. Its findings were checked against the current source before making changes. This work does not apply migrations, run the normal application against HRMS, alter real records, send emails or push to GitHub.

## Confirmed defects addressed

| Report IDs | Changes |
| --- | --- |
| D12a–b | Pipeline actions now target the real requisition route, offer detail page and interview scorecard tab. Candidate interview links open the dossier for an actual interview ID. |
| D12c | The public careers footer no longer links to a nonexistent default privacy page. A configured company privacy URL is still shown. An organization must supply its approved notice; no legal policy was invented. |
| D3–4, C12 | Offers and Candidates use one offer display-state mapper. Offer approval no longer displays the requisition label “Pending Management.” Rejected/expired offers retain their real status. Latest closed offers on open applications expose a replacement-offer action to authorized preparers. Expired offers have their own filter. No offer is automatically replaced, approved or sent. |
| D5–7, D14 | Both lists use shared non-decrypting readiness checks rather than submission timestamps or identity alone. Consent, identity/blind index, DOB, mobile, bank details and an emergency contact are required. Accepted offer/start date, live application and conversion state also constrain conversion links and Needs action. The conversion service checks Offers Create/Edit/View sensitive and Employee List Create/View sensitive. Existing authoritative identity, capacity, company, duplicate-email and employee creation checks remain. |
| D6, D10, C7–8 | Released interview evaluations without a hiring decision appear in Candidates Needs action. Candidate rows retain useful protected actions in later stages; the previously unused conversion flag is now consumed. ON_HOLD and INVITED have explicit guidance. |
| D9 | Pre-interview questionnaire and post-offer pre-employment information are distinguished in next-step guidance, status metadata and list hints. Legacy stored codes, route aliases and reference values are preserved. |
| D11 | Vacancy saves use the success-message key read by the destination list. Conversion still goes to Employee List details with the existing success/warning message contract. |
| D15 | All five stage lists and external postings use bounded, server-side pages of 25. The shared pager preserves filters/search, clamps page numbers and reports the filtered total. Offers page across draft-required applications and actual offers without a separate unbounded draft list. Per-chip counts remain optional/unpopulated; they are not fabricated from the current page. |
| C14 | Production redirect logic no longer honors `X-Interview-Test-User`. A server-side request marker is set only by the isolated test authentication handler. Normal authentication and navigation authorization remain required. |
| B1, B5–6, C1 | Recruitment reference heading/docs updated; four unused onboarding row fields and the uncalled private archive-count helper removed. Historical audit/database records remain untouched. |

## Findings not treated as evidence for destructive changes

- D1: bank details and emergency contacts were already enforced. The misleading identity error was corrected. An address requirement was not invented.
- D2/D13: employee conversion navigation and current notification entity routing were not broken as alleged; existing behavior is retained.
- E3: `FulfilRequisitionAsync` counts converted applications across vacancies for the requisition and only fulfills it when the requested headcount is reached. Merely calling it after each conversion is not a defect.
- B2: historical setup descriptions require a separately approved database data change; no seed history was rewritten.
- B3–4/C3–6/C9–11/C15: compatibility routes, legacy APIs/pages, status aliases, migrations, retained tables, developer artifacts and CSS were not bulk-deleted on the basis of string-match caller counts. Removing legacy list rendering is a separate refactor, not necessary for the reported runtime fixes.
- B7: the default-password provider is authentication compatibility, not the removed recruitment Onboarding workflow. It was not renamed or removed. The older LifecycleCheck default-password assertions need a separate authentication-focused refresh; that tool is not the acceptance test used here.
- C13/E1: duplicate defensive service validation and explicit guarded workflow transitions were not removed or broadly rewritten without proof of a defect.

## Verification

Regression tests use isolated `HRMS_Tests_*` databases, created/dropped by the existing fixture on the configured SQL test server; they do not write to the HRMS application database. Test identities and HTTP listeners are confined to the test host. No application notification workers are started.

Added SQL-backed tests cover shared readiness, missing start date, restrictive employee permissions, closed-offer follow-up, mixed draft/offer paging beyond 100 rows, and pipeline URLs. Existing real Razor HTTP tests now render all five stage lists and public careers, alongside existing CSRF, blind-scorecard and protected-document checks. Static UI tests cover pager inclusion/filter preservation and removal of the production test-header hook.

Final verification:

- Application and test assemblies, including Razor views: built successfully, no compilation errors.
- Full .NET regression suite: **653 passed, 0 failed, 0 skipped** (7m19s). TRX: `/private/tmp/hrms-profile-settings.2bBZW7/results/recruitment-audit-verified.trx`.
- UI logic suite (`node --test tests/ui/*.logic.cjs`): **141 passed, 0 failed, 0 skipped**.
- `git diff --check`: passed.
- An earlier full run had 652 passes and one obsolete label assertion; that assertion was updated, and the entire suite was rebuilt/rerun successfully, not merely ignored.

Known pre-existing dependency/compiler warnings are not evidence of a clean security audit. In particular, the build reports NU1902/NU1903 for transitive `System.Security.Cryptography.Pkcs` 10.0.0; dependency remediation remains separate. Earlier branch-integration browser runs also had two success-toast timeouts (desktop/mobile); this change does not claim those pre-existing browser failures have been resolved. No new full browser screenshot/visual acceptance run was performed; real Razor HTTP and UI logic coverage is described above.

## Local acceptance checks

Restart the local HRMS app from this checkout so it loads the rebuilt application. With appropriately authorized staff accounts:

1. Open Recruitment Overview and use the requisition, offer and interview Needs action links; verify the intended record/tab opens.
2. Open Job Offers and Candidates. Pending approval should agree on both lists. Rejected, declined and expired offers must not appear as draft offers.
3. On the latest closed offer for a live application, an authorized preparer can follow Prepare replacement; viewing the link must not create or send an offer.
4. Incomplete accepted offers must not expose conversion. Complete pre-employment information and an eligible accepted offer/start date are necessary, but the service still enforces all remaining conversion validations at save. A user lacking Employee List Create or View sensitive must not convert via either UI or direct submission.
5. Use a filtered list with more than 25 results: Next/Previous must preserve search/filter/company context and reach records beyond the old 100-row limit.
6. Careers must show a configured privacy-notice URL, or omit the link when none is configured; it must not advertise `/Recruitment/PrivacyNotice`.

No migration is required for these fixes. Verification was completed locally before the user separately approved committing and pushing the changes to `Main_New_UI`. See Git history for the approved commit; this does not deploy the application or change the HRMS database.
