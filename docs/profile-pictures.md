# Employee pictures and company logos

Follow-up: clickable full-picture viewing and the separate editable display name are documented in [profile-appearance.md](profile-appearance.md), including migration 127/128 and their verification limitations.

## Using the editor

After restarting the local application on `Main_New_UI` and refreshing the browser:

1. Open **My Profile → Edit profile → Appearance → Change picture**. Choose a JPG, PNG or WebP, drag to position it, zoom or rotate, then **Save picture**. The circular preview shows how the avatar will appear. Sliders provide a keyboard alternative to dragging. Cancel/Escape discards only the local preview. See [profile-settings.md](profile-settings.md) for the separate display-name and password forms.
2. Open **System Setup → Company → Edit → Change logo**. The same editor offers **Fit entire logo** (default) and square/landscape canvases. Save updates the logo immediately, separately from the company-details form; unsaved details remain in place, and its version token is refreshed. A new company must first be saved, then opened in Edit before uploading.
3. Profile pictures appear in My Profile, the linked account's sidebar/profile menu and existing employee-list photo slots. Logos use existing company details/list/chooser slots and the current-company header chip. Other open tabs refresh on reload. Existing external URLs are retained, not downloaded or converted.

The current employee needs existing access to **My Profile or one of its profile sections**, an active unlocked account, an active linked employee and current-company membership. Updating only their own photo does not require or grant general personal-information Edit. Company upload still requires existing **Company Edit** plus explicit company membership. No roles or permission rows are changed. Unlinked accounts and users without profile access cannot upload employee pictures.

Final read-only verification against HRMS on 20 October, including the `employee_id` claim emitted by normal login, found both `lameehao@gmail.com` and `fukit452@gmail.com` active/staff-linked with profile access and Company Edit. An earlier verifier omitted that claim and incorrectly reported missing personal-profile access; that preliminary result is superseded. The user explicitly approved photo-only self-service for profile viewers regardless of other personal-information Edit rights. Stored grants were not altered; other personal fields remain governed by their existing handlers and permissions.

## Implementation and data

- `PictureProcessor`: original-size/format/dimension checks, EXIF normalization, server-authoritative crop/quarter-turn rotation and fresh PNG encoding. Only processed pixels are retained, without original EXIF metadata or filenames. JPG/PNG/WebP only; SVG, GIF and animated images are rejected. Original maximum 5 MiB, 32–8,000 px per side, 16 MP; employee output 512×512, company output 768×768 or 1024×512, processed maximum 2 MiB. Two simultaneous decoding slots per application process, 20 successful uploads per account per hour.
- `ProfileImageService`: authenticated active/unlocked individual account, server-side owner/profile-access checks for photos and company-membership/Edit checks for logos before decode and again inside a serializable transaction. Expected SQL rowversion prevents stale replacement. Persist processed content, existing PhotoUrl/LogoUrl pointer and normal Employee/Company audit event atomically. The actor, affected company/record, image IDs and dimensions are audited; image bytes, original names/URLs and credentials are not logged.
- `/ProfileImages/{guid}`: authenticated, authorized reads, no-store and nosniff. Employee reads require self ownership or the existing employee-directory/team scope in the authorized active company. Company logos are readable by explicit company members, including authorized inactive-company master-data views. Knowing an image ID does not grant access. Replacing a picture revokes the old managed URL immediately for subsequent reads.
- Shared `_PictureEditor`, `picture-editor.js` and `picture-editor.css`: native modal dialog, labelled controls, local previews, multipart antiforgery-protected POST, accessible keyboard positioning, bounded mobile scrolling and reduced motion. Duplicate saves are disabled while uploading. Existing URLs and form values are changed in the browser only after server success. No base64 image strings or public-webroot uploads.

## Database deployment

Manual additive scripts (not an automatic startup migration):

- `Database/125_ProfileImages.sql`: gated by `SESSION_CONTEXT(N'ApproveProfileImages') = 1`; restricted to HRMS or disposable HRMS_Tests databases. Creates only `dbo.profile_images` with a GUID PK, company/employee ownership, encrypted processed bytes, dimensions, UTC creation timestamp and authenticated actor. Three non-cascading FKs, two CHECK constraints and two ownership/rate-limit indexes. Existing employee/company URL columns are reused; no duplicate account/employee, grants, salary or payroll fields are created or changed.
- `Database/126_VerifyProfileImages.sql`: read-only verification of columns, trusted enabled non-cascading FKs/CHECKs and indexes.

The approved local HRMS deployment is recorded in the task completion report. No demonstration image is inserted into HRMS. Restore NuGet packages and restart the application for the new service/native image dependency and compiled Razor views. No GitHub push is part of this change.

20 October deployment: migration 125 and verification 126 passed on the approved **HRMS** database. The new store had zero rows after deployment. Before/after count/checksum comparisons matched for users, roles, user roles, role-module permissions, employees, companies, employee salary/history, payroll tables, audit records and mail outboxes. Existing photo/logo values were not modified.

## Operations and limitations

Processed image content is encrypted with ASP.NET Data Protection, purpose-isolated per image ID. The application already persists its Data Protection keys in SQL; **back up the key repository and its external key-encryption configuration together with the image database**. Restoring just image rows without usable keys will return 404 for those images. Multi-instance deployments must share the existing key ring/application discriminator.

Prior processed images remain encrypted for operational/audit retention but are no longer served after replacement. There is no automatic purge/retention policy or Remove Picture action in this release. Decide retention, backup and capacity policy before a large rollout. FKs intentionally prevent silent cascade deletion. The pre-existing external image URL option remains externally hosted/public according to its provider; these protections apply only to newly managed uploads.

SkiaSharp 4.153.1 with platform-native assets is a new dependency; keep its native decoders patched. macOS was exercised here; Windows/Linux deployment must additionally smoke-test native loading and configured proxy/request limits. The two-slot decoding bound is per process, not a distributed request-rate limiter. These controls do not substitute for infrastructure-level body/connection limits, authorization administration or a security review.

Existing dependency warnings for System.Security.Cryptography.Pkcs 10.0.0 remain outside this feature's scope. No claim is made that those unrelated advisories are resolved.

## Verification

- `PictureProcessorTests`: pan/rotation, complete-logo fit/transparency, landscape, JPG/WebP re-encoding, malformed/mismatched/oversized images, invalid transforms and all mirrored/rotated EXIF orientations.
- `ProfileImageTests`: first photo/null old URL, self-only write, profile-access/current-company checks, Company Edit denial, inactive/locked/unlinked accounts, stale versions, per-individual limits, encrypted storage, current-pointer read authorization/revocation and atomic rollback on audit failure. View-only profile users can update their photo but not another employee's photo or a company logo.
- `ProfileImageMigrationTests`: approval gate, idempotency, trusted real SQL constraints and preservation of existing counts/grants/audits in a disposable DB.
- Real Razor/HTTP test: rendered profile/company editor, antiforgery, role/owner/edit denial, decode errors, authenticated PNG headers, foreign/anonymous read denial, replacement, avatar/chooser rendering. Uses a loopback-only test authentication scheme solely in the test host; none is registered in the application.
- Eight JavaScript logic tests run the actual editor script; the browser QA uses generated red/blue pixels and fictional records in a disposable database. Desktop/mobile previews, zoom/rotation, successful saves and preservation of unsaved company fields were verified. No real account photos or messages were used in QA.

Run `dotnet test tests/HRMS.Tests/HRMS.Tests.csproj` with the existing `HRMS_TEST_SQL_SERVER` disposable-test-database configuration; never set a live catalog as a test target. Run `node --test tests/ui/*.logic.cjs` for logic tests. Local SQL test fixtures require CREATE/DROP DATABASE rights for their own uniquely named HRMS_Tests databases.

Verification completed: the full .NET regression suite passed **518/518** tests. After the approved photo-only authorization refinement, **37/37** focused image/migration/HTTP/sensitive-access tests passed, including a real personal-data Save POST returning 403 for a view-only user while its photo upload succeeds. All **99/99 UI logic tests** passed. Desktop/mobile Chrome upload/crop/save QA passed with fictional data. An additional attempt to run the 12 existing headless browser specs could not launch Chromium under the filesystem/process sandbox; those specs are not counted as passing. No Windows/Linux native-image execution was performed here.
