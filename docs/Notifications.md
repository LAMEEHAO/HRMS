# HRMS notifications (phases 1–3)

## Install and recover

Branch: `Main_New_UI`. Database: existing `HRMS` connection from user secrets/environment. A pre-change backup branch is `backup/Main_New_UI-before-notifications-20261009`.

Apply only the four new tables before deploying/enabling the feature:

```sh
dotnet run --project Tools/DatabaseSetup -- --project-dir /path/to/HQHRMS --notifications-only --rehearse
dotnet run --project Tools/DatabaseSetup -- --project-dir /path/to/HQHRMS --notifications-only
dotnet run --project Tools/DatabaseSetup -- --project-dir /path/to/HQHRMS --notifications-only --verify-only
dotnet build
dotnet watch run
```

Scripts 089/090 are additive/repeatable. They do not alter business tables, seed users, grant permissions, resend old invitations, or backfill historical notifications. Rehearsal rolls back its changes. For recovery set `Notifications:Enabled=false` and deploy the backup code if necessary; retain the tables/history. Do **not** drop/recreate HRMS or remove business records.

`Notifications:PublicBaseUrl` may override the existing `Recruitment:PublicBaseUrl`. Email copies require the public HTTPS URL of the HRMS server (not localhost), configured SMTP, and the recipient's enabled category preference. Public candidate invitation/token/password messages continue through the existing encrypted recruitment outbox. New notification emails contain only a generic update and a sign-in link—no salary, bank, identity, applicant name, CV, or decision reasons.

Settings (`Notifications` section/environment equivalents):

| Setting | Default | Purpose |
| --- | --- | --- |
| Enabled | true | Capture/process new notifications |
| EmailDeliveryEnabled | true | Deliver new internal email copies; false leaves them pending with EMAIL_DISABLED |
| PublicBaseUrl | Recruitment public URL | Externally reachable HTTPS URL for sign-in links |
| PollSeconds | 5 | Durable event worker interval, clamped 1–60 seconds |
| ReminderHours | 24 | Minimum gap for shared reminders, clamped 1–168 hours |
| MaxReminders | 3 | Reminder cap per task/interview, clamped 0–5 |

No DNS/domain is provisioned by this feature. SMTP delivery is at-least-once: provider acceptance followed by process failure can produce a repeated email. Stable event/recipient/channel keys and atomic leases prevent normal duplicate processing; they cannot promise exactly-once delivery from SMTP.

The pinned SignalR browser dependency is vendored (no runtime CDN):

```sh
npm ci --prefix Tools/NotificationAssets --ignore-scripts
npm run vendor --prefix Tools/NotificationAssets
```

## Coverage and recipient rules

| Workflow | Recipient / behavior |
| --- | --- |
| Requisition submit | Named first approver only |
| First approved | Existing fixed final Super Admin, only after first approval |
| Approved/rejected | Requester; assigned recruiter of a linked vacancy |
| Application/screening | Assigned vacancy recruiter; NEW/submitted review task resolves when screening starts |
| Employee fill-up | Assigned form recruiter (fallback vacancy recruiter); submitted review/correction updates |
| Interview | Assigned interviewers; schedule/cancel updates, pending feedback task, obsolete sequence resolves |
| Hiring decision | Assigned recruiter once the completed interview has all feedback; resolves when locked/decided |
| Offer | Assigned recruiter for status/accept/decline; existing candidate emails unchanged |
| Recruitment conversion | Assigned HR; conversion links to the employee record. Legacy onboarding notifications are hidden after module retirement. |
| Leave | Named approver for pending requests; requester for decisions/cancellation |
| Payroll | Published paid-run payslips to their own employees; stage updates to an unambiguous creator for a single-company run |
| Assets | Assignment/return to the assignee; maintenance update to its creator |

There is **no named offer/payroll approval assignment or escalation-recipient policy in the existing model**. Therefore this feature does not invent approval tasks, broadcast to every HR, auto-approve, or invent manager escalation. Offer/payroll status and payslip notifications work; named approval/escalation routing requires a separate business-policy/data-model decision. Payroll runs mixing companies or with an unresolved creator are deliberately not routed as run-level notifications.

The notification centre is available from the bell for every signed-in role with a company workspace. This does not grant new module/record/sensitive access. Inbox, counts, record links, email delivery and reminders recheck the recipient's company membership, active account, existing module capability and record assignment. Mutations use cookie-derived ownership and Razor antiforgery protection. SignalR groups are assigned on the server; push messages contain only `InboxChanged`, never record data. Reconnect refetches the authorized inbox, with a one-minute visible-tab fallback. Smooth navigation binds once; browser back/forward resumes the connection/timer.

Read/unread is independent of task completion. Opening a record is a read-only redirect, not an approval. Old tasks remain as resolved history. Current company/category preferences can mute informational updates/email/reminders, never required in-app tasks. Candidate invitation/offer/calendar/password emails are not muted by internal notification preferences.

Existing recruiter/requisition/interviewer email paths remain the sole senders for their existing messages. Internal copies now honor preferences and revalidate recipient/state before delivery. The existing recruiter decision-reminder path is bounded by MaxReminders, honors reminder/email preferences, and is not duplicated by the shared reminder email worker. Reminders are only produced for a real assignee and a stored due date; no artificial requisition deadline is added. Due dates are interpreted in the company's timezone.

## Testing

Use test accounts/records, not real approvals or payroll runs:

1. Sign in and open bell → notification centre. Initially zero is expected: old events are not broadcast/backfilled.
2. Submit a test requisition. Only its first approver gets an approval task. Mark it read; the task must still be actionable. The final approver must not get that task yet.
3. First-approve, then final-approve. First/final tasks resolve in order; requester receives the decision. Old notifications must not authorize a stale approval.
4. Submit a test candidate/fill-up form; check only the assigned recruiter. Start screening/review; the old task resolves. Schedule/reschedule/cancel a test interview and submit feedback; check interviewer tasks and recruiter decision task.
5. Check an assigned leave request/asset assignment. Completion, approval/rejection/cancellation/return updates the intended recipient only. Retired onboarding notifications must not appear.
6. On a disposable payroll dataset, publishing a paid run creates one notification per employee payslip; pre-publication does not.
7. Switch company/user and revoke test module/sensitive rights; foreign notifications/counts/links must disappear or be denied. Required tasks cannot be muted by unchecking optional in-app updates.
8. Disconnect/reconnect or use browser back/forward; inbox reloads without duplicate subscriptions. Check keyboard Escape/focus, narrow viewport, and reduced-motion setting.
9. Expand Delivery status. Pending/failed/disabled states are not shown as sent; retry failed deliveries after correcting SMTP/public URL. Candidate/requisition existing delivery status remains in Recruitment Tools.

Automated tests use disposable `HRMS_Tests_*` databases plus fake email/SignalR senders. Point `HRMS_TEST_SQL_SERVER` at a test-capable SQL connection without Database/Initial Catalog, then run `dotnet test tests/HRMS.Tests/HRMS.Tests.csproj`. Do not log the connection string. The fixture creates/drops its own named test database, not HRMS.

Read-only runtime checks:

```sh
dotnet run --project Tools/RecruitmentCheck -- /path/to/HQHRMS --merge-schema-only
dotnet run --project Tools/RecruitmentCheck -- /path/to/HQHRMS http://127.0.0.1:7258 --notifications-only
```

QA server isolation: a separate loopback port, `Recruitment__Smtp__Host=''` and `Notifications__EmailDeliveryEnabled=false`. The optional CLI-only browser-preview bridge uses a one-use loopback nonce and a five-minute test cookie on 127.0.0.1, never the user's localhost session. It is not an application login endpoint. Sign out/close the QA browser and stop the QA server afterwards.

Verification at implementation: successful build (12 existing warnings); all 70 tests passing (54 existing + 16 notification tests); 82 mapped tables with no missing mappings; notification HTTP checks for 11 available role/company combinations; 28 existing recruitment/leave/payroll pages rendered in two HR workspaces; table/FK/index verification passed and existing company/user/module/permission counts retained. Browser dropdown/centre showed a database-backed zero unread, no console errors and no horizontal overflow at 390px. Event/push processing is tested separately from failing email delivery. Live SMTP/external HTTPS, multi-server load, commit-acknowledgement network loss and every production workflow are not claimed verified. The existing NuGet vulnerability-cache permission warning prevented a fresh .NET vulnerability metadata check; npm reported zero vulnerabilities for the pinned asset dependencies.
