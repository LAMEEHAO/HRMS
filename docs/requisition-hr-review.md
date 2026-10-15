# Requisition HR review and management approval

New requisitions use this workflow after the approved schema update is deployed:

`Draft → Submitted / Pending HR review → Pending management approval → Approved`

The requester completes the combined requisition and vacancy details. The server assigns the HR reviewer from a company default or department override; the requester sees the reviewer's name and company but cannot choose or forge an approver. A configured alternate is used if the primary is ineligible or would review their own request. If neither is eligible, submission stops with an actionable error.

## HR salary review

The assigned HR reviewer can save an incomplete salary review, complete the review and forward it to management, return the requisition for changes, or reject it. Only forwarding requires both proposed salary amounts. Returns and rejections require a reason. Salary must be non-negative and the minimum cannot exceed the maximum.

Requisition Reject buttons open a confirmation dialog for HR, management and legacy approval checkpoints. The dialog previews the entered rejection reason and focuses Cancel by default. Cancel or Escape keeps the form intact and sends no request; Confirm rejection submits the original form/action through the existing dashboard flow. The normal server-side permission, concurrency and reason checks remain in place. Verification covers cancellation, single submission, keyboard/programmatic submission, stale/busy forms, fallback confirmation, and desktop/mobile rendering; all 37 UI logic checks passed.

Salary fields are hidden during draft creation, submission and requester corrections, including when the requester is an HR user. Posted salary values at those stages are rejected server-side, and previously reviewed values are preserved during requester edits. Salary entry opens only for the assigned reviewer at the HR review checkpoint. After forwarding, the completed range is read-only for authorised review and management approval; returning it to HR reopens entry for the assigned reviewer.

HR prepares a proposed hiring range, not a candidate offer or final budget approval. Management makes the final decision and can return the request to HR. Returning it invalidates the completed review and requires HR to forward it again. Submitted request and vacancy details remain locked; HR can change salary and review notes only during their review stage.

Salary values and HR notes are hidden from unauthorised users. The existing HR role and sensitive-data permission govern salary access. The assigned management approver may view the range with existing sensitive-data permission but cannot change it during approval. Requester corrections preserve salary values they cannot see or edit.

## Company setup

Open **Requisition Approval Setup** from Requisitions. Its route is `/Dashboard/{roleDashboard}/requisition-approval-setup`.

Setup and reassignment require existing company/organisation editing access to `user-access-group-setup`. Being an HR user alone does not grant that authority. No permissions or reviewer assignments are seeded by this update.

Configure one company default and, optionally, one override per department. An eligible reviewer must have an active employee identity in the current company, an effective `HR_MANAGER` membership, and recruitment editing, approval and sensitive-data permissions with company/organisation scope. The alternate must be a different eligible HR user. The requester and final management approver cannot act as the HR reviewer for the same submission.

The existing final Super Admin selection is retained. Configuration changes affect future submissions, including corrected resubmissions. Pending submissions retain their saved reviewer, final approver, rule version and review history. If a reviewer becomes ineligible, an authorised administrator can reassign the pending request with a reason. Reassignment clears completed HR review and sends the request back to HR. There is no automatic leave-based delegation in this update.

Requesters do not receive decision or reassignment controls on their own requisitions, even if they also have configuration permissions. Their review history remains read-only. Another authorised administrator can expand the normally collapsed **Administrator actions** section to reassign a pending request, using a separate form and reassignment reason. Assigned HR and management see their own checkpoint's decision controls only.

## Approval and compatibility

Final approval creates the linked vacancy once with its approved headcount and salary range. It remains inactive in Draft until an authorised user opens/publishes it. Retried creation and stale approval requests cannot create another vacancy.

Existing requisitions, including drafts and pending approvals without a new HR route, retain their legacy workflow and saved approvers. Existing approved requisitions without vacancy details retain their existing controlled completion path. Records, relationships and approval history are not migrated or fabricated.

HR review snapshots and notes are encrypted. Events record the actor, action, revision, route version, reviewer changes and reasons. Notifications target the current assigned actor; parent and route events are deduplicated by requisition, revision, stage and recipient. Existing recruitment email delivery remains the sole initial email pipeline.

## Deployment

Live deployment requires separate schema approval. Scripts `099_RequisitionHrReview.sql` and `100_VerifyRequisitionHrReview.sql` add three tables (rules, per-request routes and encrypted review history), their sequences/indexes, a Returned status reference and an activation marker. They do not rewrite existing business records. New submissions require a configured HR route after activation.

After approval, run from the repository root using the existing configured database connection:

```sh
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --hr-review-only --approved-hr-review-schema --rehearse
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --hr-review-only --approved-hr-review-schema
dotnet run --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj -- --hr-review-only --verify-only
```

The scoped setup runs transactionally, checks protected business rows and pre-existing reference values before/after, and avoids unrelated setup/seeding and key initialisation. Rehearsal rolls back. The SQL script refuses to apply without its explicit approval session flag. Do not remove the activation marker or revert to application code without HR-route support after new workflow records have been created.

## Verification and manual acceptance

Requester/administrator action update verified on 14 October 2026: all 15 focused workflow, migration and HTTP tests passed, along with 24 feedback/progress UI checks. The final HTTP check also confirms that invalid reassignment opens the administrator panel, displays the reason error and preserves the displayed requisition details. Requester restrictions are enforced on the server, including for users with configuration editing permission. No schema update is required.

Salary checkpoint update verified on 14 October 2026: 23 focused requisition/workflow tests, the rendered Razor HTTP workflow test and all 31 UI logic tests passed. The HTTP check confirms salary controls are absent on a new HR request, editable during assigned HR review and disabled after forwarding. Existing legacy workflow tests remain unchanged; no schema update is required for this restriction.

Verification on 13 October 2026: all 182 .NET tests and 31 UI logic tests passed. The application and scoped database setup tool build successfully. Existing application warnings remain; the setup build also reports NU1900 because its NuGet vulnerability-cache path is not writable. With user approval, the live schema update was rehearsed and then applied successfully; both runs verified that original rows/columns in all 18 protected business/dependency tables were unchanged, including existing vacancy drafts and reference values. Company reviewer configuration remains an administrator setup step. Changes are uncommitted and have not been pushed.

Automated tests cover routing/alternates, forged approver and salary requests, cross-company access, return/resubmit/reject, management return and approval, salary validation/privacy, reassignment, notification deduplication and stage ownership, legacy workflow compatibility, HTTP form behaviour, migration repeatability and record preservation. Email tests use recording/failing test senders and disposable SQL databases.

For manual testing, configure a route in a test company. Submit as a non-HR requester and confirm the assigned HR name is visible while salary controls are absent. Sign in as the assigned HR reviewer; save a partial salary range, try forwarding without both amounts, return/reject without salary, then complete a valid review. Sign in as management, verify salary is read-only, return it to HR, and finally approve after HR forwards again. Confirm exactly one inactive vacancy is listed and its candidate application link is unavailable until the authorised publishing step. Repeat using another company and an unassigned HR account to confirm isolation.
