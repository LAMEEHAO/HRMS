# Module Setup archive and restore

Implemented on `Main_New_UI`, using the existing HRMS module and permission tables.

## Behavior

- The former Delete handler has been removed. Archive sets `deleted_at` and disables affected module records. It never deletes module or permission rows or clears their grants.
- Module Setup defaults to Active and includes Disabled, Archived and All filters. Search is retained when selecting items. Parent context remains visible when a filtered child needs its hierarchy.
- Deactivation disables the selected item. Descendants retain their individual active settings and permissions, but navigation, direct module access and effective grant lookup block the whole disabled branch. Reactivating the parent restores eligibility for individually active descendants.
- Archive a group and its descendants, or move its children to a valid destination before archiving just the container. The latter requires structure-edit access.
- Restore creates no new records: the original item is restored as disabled. Administrators explicitly choose whether to restore descendants archived with it. Descendants archived separately remain archived. A shared deletion timestamp identifies one archive batch without adding database fields.
- Original parent and order are displayed. An archived or unavailable parent requires a valid replacement or restoration of the original parent first. Parent choices reject pages, circular relationships and excessive depth. Required recovery pages cannot be placed under a disabled ancestor.
- Archive, restore, activation, reordering and parent moves use transactions compatible with SQL Server retry execution. Archive/restore/activation confirmations check row versions. These operations invalidate navigation caches and write audit records.
- Archive/Restore require Module Setup management/edit access; view-only access cannot mutate the catalogue.
- Required module, user-group, access-right, user-access-group and company-access setup routes, plus their containing groups, are protected from archiving or deactivation. System ownership alone does not protect unrelated pages.
- Access Right Setup follows the same hierarchy and order, excludes archived items, and marks items disabled through a parent. Saved disabled grants remain visible for review. Grants do not make a disabled or archived branch accessible.
- Up/Down operates among siblings of the same kind, matching the sidebar's pages-before-groups ordering. Reordering, moving and restoring normalize sibling order numbers.
- The asset icon is an accepted Module Setup icon, preserving the earlier sidebar update when editing Asset Management.

## How to test

1. Restart the application, then open System Setup → IT Setup → Module Setup.
2. Select an expendable custom test page and expand Archive. Confirm the action. The item moves to Archived and disappears from navigation.
3. In Archived, select it and choose Restore as disabled. Review its saved grants in Access Right Setup, then activate it from Disabled.
4. Repeat with a custom group: archive with children, or move children first. Test restoring descendants explicitly, including a child archived separately before its parent.
5. Deactivate a custom parent. Its active children should keep their settings but disappear from navigation and be inaccessible by direct link. Reactivate it and verify the individually active children reappear.
6. Check Up/Down and Move to parent. Invalid parents and stale confirmations should be rejected without partial changes.
7. Select IT Setup or Module Setup: required recovery controls show an explanation instead of Archive. View-only users can search and inspect but cannot archive, restore or edit.

Use disposable custom items for lifecycle testing rather than archiving a working business module.

## Verification and limits

- Application built and started successfully against HRMS. Existing unrelated compiler and EF decimal-precision warnings remain.
- All 33 automated tests passed, including 12 new SQL-backed lifecycle cases. These tests use disposable databases, not existing HRMS business modules.
- HTTP checks passed across 20 existing authorized role/company combinations, covering setup filters, recovery protection, archived-module exclusion, existing sidebar controls and sign-out.
- Desktop and 390-pixel mobile layout were inspected; no horizontal overflow was observed in the tested Module Setup views.
- JavaScript syntax and `git diff --check` passed.
- No database migration is required. Existing module IDs, codes, routes, ownership, data scope and permission rows are retained.
- Permission flags cleared by the old Delete implementation cannot be reconstructed automatically. Older archived items may require permissions to be configured again after restoration.
- Existing retired-route compatibility redirects are preserved. Restoring a legacy consolidated page does not recreate its former independent implementation.
- Changes are local and have not been committed or pushed.
