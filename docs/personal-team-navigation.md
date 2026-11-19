# Personal and team navigation

My Space collects personal profile, time/pay, performance, learning, assets and assigned work. My Team collects existing team/reviewer workspaces. Administration retains company and platform operations. Leave Approval remains administrative; Claims Approvals remains accessible to existing workflow approvers in My Space. Shared Course Catalogue and Company Calendar are placed in My Space without changing data scope.

The database module hierarchy is the common source for sidebar, Module Setup and permission setup. Migration 192 changes only parents/order, creates permission-free GROUP containers and retires empty old sections. Existing module IDs, keys, URLs, Full/View/capability grants, scopes and internal tab boundaries remain unchanged. Run it after prior module migrations; fresh installations must include it last. No new page routes or redirects are needed because existing URLs are unchanged.

Apply with SESSION_CONTEXT ApprovePersonalTeamNavigation = 1 on the same SQL connection. Archive/disabled page rows are not restored. The two new roots are displayed only when they have permitted children; an employee-less account still cannot access SELF/TEAM pages. A manager role does not grant a child page. Assigned interviews and feedback are in My Space so non-manager assignees retain access. My Companies retains its platform/self-service policy. Existing theme, animation, keyboard/flyout and active-page behaviour are reused. Group preferences are stored per account in browser localStorage; the active group is always expanded.

## SQL deployment

On the same authorized connection, set `EXEC sys.sp_set_session_context @key=N'ApprovePersonalTeamNavigation', @value=1;`, execute `Database/192_PersonalTeamNavigation.sql`, then execute `Database/193_VerifyPersonalTeamNavigation.sql`. The verifier is read-only. Do not run the broad development seed against an established installation. Restart the application after deployment to load the updated sidebar and clear its navigation cache.
