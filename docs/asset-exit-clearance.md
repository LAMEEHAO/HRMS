# Asset Exit Clearance

## Scope

`Main_New_UI` adds Asset Management → **Exit Clearance**, separate from exit interviews and overall HR departure clearance. It reuses existing employees, employee-exit notices and asset assignments. No employee accounts, role assignments, employment dates, salary records or payroll deductions are created or modified by clearance actions.

- Existing exit notices appear in a paginated, searchable register. Detail and list are separate views, with Back to list at the bottom.
- Start clearance captures relevant assignments. Live assignments added before completion are also checked; the initial snapshot cannot hide a late issue.
- A physical return updates the original assignment and inventory status. Good returns are resolved; damaged returns require an authorized resolution acknowledgement.
- Missing reports require notes. An authorized approver may approve an exception with a documented resolution. The asset is marked Lost, but its assignment stays open: this is **not** a fabricated physical return or permission to deduct salary. A later recovery can be received through the normal return workflow, or after reopening clearance.
- Legacy/normal return records marked Lost are flagged as missing, not treated as physical receipts. Their existing history is preserved, but an exception approval is still required for clearance.
- Completion requires all items returned or explicitly resolved. Reopening needs an approval right and a reason. New issues during that same exit are blocked until a completed clearance is reopened.
- Cancelled/superseded departure cases remain read-only. A rehire's new assignments are not silently attached to historical clearances. Changed exit records require review of an existing completed clearance.
- An administrator cannot process their own employee's clearance. Another authorized administrator must act.

## Access and audit

Module `ASSET_EXIT_CLEARANCE`, slug `asset-exit-clearance`, under existing `ASSET_MANAGEMENT`. Company/organization visibility is required; SELF/TEAM scope fails closed.

| Right | Actions |
| --- | --- |
| View | Read register and cases in the current authorized company |
| Create | Start a case |
| Edit | Receive physical returns; report missing items |
| Approve | Approve missing exceptions, acknowledge damage, complete, reopen |

Normal account authentication and existing company access remain mandatory. Active/unlocked account checks, action-specific authorization, server-side case ownership, row versions, serializable transactions and fresh outstanding-item checks protect writes. Razor antiforgery protection applies to every POST. Confirmation/cancel prompts protect completion, reopening and exception decisions; they are usability controls, not substitutes for server authorization.

Existing `audit_logs` stores header decisions (`AssetExitClearance`), item decisions (`AssetExitClearanceItem`), and one native `Asset` event when inventory actually changes. There is no copied history table or duplicate header event for each item edit. Actor, company, request context, state changes and relevant IDs are recorded atomically with the change. The existing Asset Audit Trail reads these types, and its existing sensitive-detail permissions/redaction still apply. Raw notes are not exposed through the audit summary/search. Failed validation/denied attempts do not create successful-change events; this feature does not introduce a separate security-event log.

## Implementation files

- `Models/AssetModels.cs`, `Data/AssetMapping.cs`: two clearance entities and relationships.
- `Services/AssetExitClearanceService.cs`: company/action checks, case rules and atomic custody/decision writes.
- `Services/AssetService.cs`: shared physical-return update and completed-clearance issue guard.
- `Pages/Dashboard/AssetExitClearance.cshtml[.cs]`, `wwwroot/css/asset-clearance.css`, `wwwroot/js/asset-clearance.js`: register/detail interface, responsive styling and confirmations.
- `Program.cs`, `Services/DatabaseNavigationAccessMiddleware.cs`, `Pages/Dashboard/Module.cshtml.cs`: registration and protected routing.
- `Pages/Dashboard/EmployeeLifecycle.cshtml[.cs]`: permission-gated asset-clearance shortcut, with overall HR clearance clearly distinguished.
- `Services/AuditTrailCatalog.cs`, `Services/AuditTrailDisplay.cs`: reuse the Asset audit viewer and safe event details.
- `Database/121_AssetExitClearance.sql`, `Database/122_VerifyAssetExitClearance.sql`: manual migration and verification.
- `tests/HRMS.Tests/AssetExitClearance*Tests.cs`, `tests/ui/asset-exit-clearance.logic.cjs`: SQL, HTTP, migration and UI checks.

Previously pending shared audit-filter/Leave/Payroll redirect corrections and their tests/documentation remain intact in the working tree; they were not discarded by this feature.

## Database deployment

Two additive tables are necessary: `asset_exit_clearances` holds case completion/exit-version evidence; `asset_exit_clearance_items` associates exception reviews with existing assignment IDs. Existing EmployeeExit.CompletedAt continues to mean employment-exit finalization and is **not repurposed**. Foreign keys are non-cascading, one case per exit and one review per assignment/case are unique, status/review consistency is checked, and both tables use rowversion.

1. Build and test in development/disposable SQL databases first.
2. With explicit target-database approval, run `Database/121_AssetExitClearance.sql` against **HRMS**, setting `ApproveAssetExitClearance=1` in the same SQL connection. It is never run on startup.
3. Run read-only `Database/122_VerifyAssetExitClearance.sql`. Script 121 is idempotent and rejects conflicting menu identities/capabilities or incomplete constraints instead of overwriting them.
4. Restart the application from the updated local files to load the new compiled page/service and clear navigation caches. Sign out/in if necessary.
5. Platform administrators receive the menu via existing system-role rules. No ordinary-user grants are seeded or widened. Delegate View/Create/Edit/Approve explicitly through Access Right Setup as appropriate.

Do not roll back by deleting tables once cases exist. Prefer reverting application code while retaining records and disabling the new module through an approved configuration change. Do not remove historical assignment or audit records.

## Testing and limitations

SQL-backed service, migration and real loopback Razor tests cover returns, exceptions, completion/reopening, late assignments, ordinary read/edit-only access, self-clearance, cross-company/tampered IDs, stale/duplicate submissions, account lockout, concurrent completion, cancelled/changed exits, audit attribution and no employee/salary changes. HTTP tests follow the actual sidebar redirect and submit antiforgery-protected Start → Return → Complete forms. Migration tests use the actual SQL script in a disposable database, including approval gating, idempotence, constraints, no grant widening and collision rejection. UI logic tests cover confirmations, navigation, semantic controls and theme/responsive rules.

## Deployment verification — 20 October 2026

Approved migration 121 was applied to the configured **HRMS** database; verification 122 passed. Two new tables and one active module were added. Pre/post counts and SQL checksums matched for users, role memberships, roles, grants, employees, exits, assets, assignments, maintenance and audit logs (these checks are not a database backup). No actual employee clearance, return or payroll transaction was performed for testing in HRMS.

Read-only application-service verification confirmed the new sidebar entry, company-scoped register/detail reads, and Create/Edit/Approve for the existing active `lameehao@gmail.com` and `fukit452@gmail.com` accounts in company 1. No account or grant changes were necessary. Six existing exit records were readable; current-exit and self-clearance rules still apply to their available actions.

Validation: full .NET regression run **411 passed**; final focused Exit Clearance suite **14 passed**; UI logic suite **73 passed**; build succeeded. Focused tests include audit-failure rollback, zero-asset completion, concurrency and legacy Lost-return protection. The application still reports pre-existing Pkcs NU1902/NU1903 package warnings; upgrading that dependency chain is outside this change.

The already-running local HRMS process must be restarted to load the new page and service. No running user process was stopped, no live test records were created, and no background workers or mail senders were launched by the deployment verification. Changes are in the local `Main_New_UI` working tree; no GitHub push was performed by this task.

Asset-only scope: this does not revoke IT accounts, certify every department's clearance, automatically block HR employment-exit finalization, settle asset charges or implement payroll recovery. Missing-item approval is not financial authorization. An authorized approver may also perform routine asset handling (there is no mandatory second approver for every asset decision); self-clearance is prohibited. SQL administrators with direct database access remain outside the application's permission boundary. Historical physical returns without stored clearance review may need manual review; no missing history is reconstructed. Browser-based visual review is separate from the loopback HTML/HTTP and UI logic checks.
