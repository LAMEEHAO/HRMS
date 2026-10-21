# Notification and Help panels

Implemented on `Main_New_UI`. GitHub push remains on hold pending approval. This update reuses the existing HRMS notification tables, authorization service, read/unread handlers, preferences and SignalR connection. **No database migration, backfill, permissions change or notification broadcast is required.**

## Notification bell

- A 400px desktop preview shows at most the newest five notifications in the selected Unread/All view. Only its list scrolls; the header, filters and View all notifications footer remain visible.
- Compact rows contain a module icon, title, one-line preview, module and relative time. Hover the time for the full local timestamp. The full Notification Centre retains untruncated descriptions, company details, filters, preferences, delivery status and 20-row pagination.
- The linked row opens the existing protected GET record redirect. Opening does **not** mark it read, approve or complete a task. Read/unread is an individually labelled check/envelope icon with a tooltip; Mark all read retains its existing current-user/current-company scope.
- Unread items have a subtle accent; actionable and resolved tasks have separate labels. Empty and failed states are explicit. Notification text is inserted as text, never executable HTML. Record links are limited to same-origin dashboard URLs and still re-authorized by the server.
- Fixed an existing Razor handler binding collision: inbox `page` now binds explicitly from the query string so page 2 no longer resolves to page 1.

## Help & support

- The question-mark button opens guidance for the current page. Specific guidance covers leave, payslips, employees, requisitions, interviews, offers, onboarding, email templates, exit clearance, notifications and audit pages. Other pages receive useful general instructions rather than a blank panel.
- Up to four shortcuts come only from the user's resolved, permitted navigation pages. They do not grant access or expose another module's records.
- Help content is server-rendered into an inert template in each page response, then refreshed on the existing `hrms:page-ready` event. It stays aligned with smooth navigation without a new public API or duplicate login system.
- HR/IT contacts are optional, explicit **public support addresses**, configured as `Help:HrEmail` and `Help:ItEmail` through the normal application configuration/environment. Only validated single addresses are rendered as mailto links; arbitrary configuration/SMTP usernames and employee contact records are never inspected for this purpose. Environment keys are `Help__HrEmail` and `Help__ItEmail`.
- No contacts are invented or seeded. When unset, the panel tells users to contact their company HR/IT team through their usual channel. No ticketing, automatic email sending or issue-reporting workflow is added.

## Interaction and rollout

Only one panel is interactive at a time. Both are labelled non-modal dialogs with Escape/close-button focus restoration, outside-click dismissal, keyboard focus-leave dismissal, short enter/exit transitions and reduced-motion support. Mobile layouts use a viewport-bounded panel with internal scrolling. Bell counts remain dynamic and server-authorized.

Restart the existing local HRMS app to load the updated Razor pages and JavaScript references, then refresh the browser. The user's running HRMS process is not restarted automatically because startup also launches existing mail workers. Do not run migrations for this UI update. Existing accounts, employees, payroll, audit history and notification read states are not changed by deployment.

## Verification

`DashboardHelpTests` covers real stage slugs, permission-aware shortcuts, general/empty fallbacks, explicit support configuration and unsafe contacts/slugs. `NotificationPanelHttpTests` renders actual Razor pages on a loopback test host and verifies assets, five-row previews, full-list pagination, no-cache responses, ownership, read-only opening, antiforgery, read-all isolation and anonymous rejection. Its data lives only in a disposable test database and no mail worker is registered.

`tests/ui/header-panels.logic.cjs` executes the actual JavaScript with a DOM test harness: mutual exclusion, dismiss/reopen, focus, reduced motion, page updates/single initialization, preview limits, safe text/URLs, read POST/CSRF, failures, empty views and stale-response handling. Browser visual checks use a separate loopback fixture with generated fictional Razor output, not a bypass into the live application.

Existing dependency vulnerability and nullable warnings predate this update and are not resolved here. Real notification generation/email delivery is outside this UI-only test and continues to use existing workers.

### Verified locally — 20 October 2026

- Application builds successfully. All **481 regression tests** passed, including **14 new focused Help/Razor HTTP cases**; all **86 UI logic tests** pass after the final keyboard-focus and read-all refinements.
- Read-only HRMS checks passed for both existing administrator accounts: current-company inbox/count consistency, five-item previews, full-centre reads and four permitted Help shortcuts. No support addresses are currently configured. No migrations, saves, real notification read changes or email sends were performed by these compatibility checks.
- Chrome visual acceptance checks passed at the normal desktop size and **390 × 844**: both panels fit, internal scrolling and fixed footers remain usable, only one panel stays open, and Escape restores focus. Fictional read actions updated the count, restored focus to a nearby row, showed the empty Unread state and retained history under All. These actions changed only the preview server's in-memory fixture, not HRMS.
- The existing local development page displayed `ENC0021` for the new Razor partial during hot reload. Restart the running development app and refresh the browser to load this change; a normal build already succeeds. No GitHub push has been made.
