# Reporting Structure

Open Employee Management → Employee List (or My Team) → Reporting Structure.

This is a read-only directory view backed by current, non-deleted employee records and their `SuperiorId`. It includes staff without login accounts. Company views require Employee List access with COMPANY/ORGANIZATION scope. The My Team entry reuses team-employee-list access, resolves the live linked employee from the authenticated user account, and shows that employee and their direct/indirect reports. This does not change the direct-reports-only My Team directory.

No new module grants, database tables or migrations are required. No reporting records are modified. Existing employee assignment workflows remain responsible for changes and audits.

Hierarchy and list views support name/number search and department filtering. Filtered hierarchy matches retain their original reporting depth; the Reports to text identifies their supervisor even if that supervisor is filtered out. Collapse/expand is local presentation state. Invalid links (self, cycle, supervisor missing/deleted/outside company) are flagged, never auto-corrected. Cycle roots are displayed so records are not silently omitted. Deep indentation is capped for readability.

Validation: application builds with 0 errors (46 existing warnings). 16 isolated SQL/server tests passed, including real Razor HTTP rendering, filters, denied access, live-account linkage and company isolation; 2 JavaScript branch-collapse tests passed. No HRMS records were modified by this feature. No GitHub push performed. After the user restarted HRMS, verified the My Team entry button, hierarchy collapse and list view in the signed-in local app (Fu Kit / HQ). My Team remains two direct reports; Reporting Structure displays the full 15-person hierarchy, including indirect reports.
