# Sensitive access update

Branch: `Main_New_UI`. Local changes only; not committed or pushed.

## Behavior

- Access Right Setup explains that Sensitive is a viewing permission, not an encryption switch. Group membership combines grants; a viewer who also belongs to a Sensitive-enabled group can inherit Sensitive access. Saving still follows existing normalization (actions imply View). No memberships or saved permissions were changed.
- Employee List details mask identity, bank account, EPF, SOCSO, EIS, income tax and dependant identity numbers. Authorized company-scoped viewers can select **Show sensitive details** and then **Hide sensitive details**.
- My Profile has the same controls for personal, bank, statutory and dependant sections. Authorization uses the selected section's permission, with the existing umbrella-page fallback, and the authenticated user's employee link in the current company. It cannot select somebody else's employee by posting an ID.
- Reveal is an antiforgery-protected POST. Backend checks page access, Sensitive permission and record scope before returning plaintext. Employee List retains its restriction against team-scoped sensitive views and fails closed for SELF/TEAM-configured sensitive access on that company page.
- Successful reveal requests are audited as `EmployeeSensitiveView` with a `SensitiveReveal` event, actor, company, employee, time and optional section. Existing audit action types are preserved; this event uses Update rather than adding a database reference type. No actual numbers or ciphertext are logged in the audit entry.
- Plaintext is not put in hidden inputs, data attributes, URLs or persisted form state. The data attributes used to hide fields contain only masks. Hide replaces the visible text; navigation, browser-history movement and page hide clear revealed text. Smooth dashboard navigation uses delegated handlers without retaining old record elements. GET requests start masked again. Responses use `Cache-Control: private, no-store`.
- Sensitive does not grant Create/Edit/Approve/Export/download. Existing protected numbers remain read-only on Employee List/My Profile; this update does not add new editors for them. Existing non-secret self-service editors are preserved. Recruitment's protected-value updates already require Edit plus Sensitive and are unchanged.
- Employee directory PDF export remains independently permission-gated and does not contain decrypted protected numbers. Existing document routes retain their existing ownership/company/download checks; no download access was newly granted.

## Encryption and deployment limitations

Follow-up diagnosis: original employee development-seed `TEST-*` bytes were not encrypted ciphertext. The bounded Development-only repair now encrypts those exact placeholders so authorized reveal works; see `development-seed-protection-repair-2026-10-09.md`. This does not recover unknown data or missing keys and does not turn sample values into genuine statutory numbers.

The existing `HRMS.PersonalData.v1` Data Protection purpose and application key ring are reused. Records are not re-encrypted, deleted or migrated. Missing values show **Not provided**. Invalid ciphertext or an unavailable old key displays **Protected value unavailable — encryption key or record needs review** without logging the ciphertext or exception details.

The current application stores its shared Data Protection key ring in `dbo.data_protection_keys`, with legacy file-key import. This was preserved for compatibility. Separate deployment-managed key storage/key wrapping is **not implemented**: it requires a chosen key-management provider, backup/recovery plan and coordinated migration across application instances. Do not remove or regenerate old keys to address unreadable records. If their original keys are unavailable, ciphertext cannot be recovered by ticking Sensitive; the original value must be obtained again through an approved process.

No schema migration or new configuration is required for the reveal controls. Existing protected modules still need `IsSensitive` enabled in their module definitions for a Sensitive checkbox to be supported. This update does not change those definitions or grant permissions automatically.

## Verification

- Application built with zero errors; existing unrelated compiler/EF decimal warnings remain.
- SQL-backed suite: 45 passing tests, including 12 new cases for encryption compatibility, unreadable keys, View/Sensitive combinations, company boundaries, team/SELF restrictions, independent Edit/Export, audit metadata, masked GETs, own-profile access and unioned group permissions. Disposable test databases were used.
- Read-only HTTP checks passed across 20 existing role/company combinations. Authorized employee detail pages were checked for initial control state, no-store headers and antiforgery rejection. Existing sidebar, setup and access checks also passed.
- Live local browser: existing converted employee data decrypted successfully in six fields; Hide restored every mask. An older test record with an unavailable value failed safely. No employee values or live permissions were modified; reveal actions wrote normal audit entries.
- JavaScript syntax and `git diff --check` passed. Desktop and narrow-screen UI verification performed.

## How to test

1. Restart the application (`dotnet watch run`).
2. In Access Right Setup, select the intended group and company. Enable **View + Sensitive** for Employee List only if that group is meant to see protected information. This applies to all its members. Check overlapping groups before testing a restricted user.
3. Open an employee's details. Numbers should initially be masked. Select **Show sensitive details**, then **Hide sensitive details**. Reload or leave/return to confirm masking resets.
4. A View-only user should have no reveal button and cannot successfully POST the reveal action. Edit alone does not grant reveal, and Sensitive alone does not grant export.
5. For My Profile, configure Sensitive on the relevant personal/bank/statutory/dependants module, or the supported umbrella module, then test the linked employee in that company. Unlinked accounts cannot reveal a profile.
6. Check the audit trail for `EmployeeSensitiveView`. Verify that metadata contains IDs and event information, not the actual numbers.
7. Treat an unavailable protected value as a key/legacy-data investigation, not a permission error.
