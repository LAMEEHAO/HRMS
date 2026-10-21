# Company selection pictures

`ChooseCompany` now displays each permitted company's existing `companies.logo_url`, using the same saved logo as System Setup → Company. No database migration, new upload store, logo edits, account changes or company-access grants are required. Work stays on `Main_New_UI`; GitHub push remains on hold.

The authorization query still selects only active home/valid-granted companies. The logo travels with the existing `CompanyChoice` view data; it is not added to authentication claims. Selection, Default/Current badges, antiforgery and company-switch auditing are unchanged.

Pictures are contained inside an 80×80px desktop / 64×64px mobile rounded tile rather than cropped, with 3px inner padding. Cards are at least 144px high on desktop and 124px on mobile to preserve spacing. The company code remains visible until an image successfully loads, and returns if loading fails. Images are decorative because the adjacent company name already labels the button. They send no page referrer. Only supported saved HTTP(S) URLs or existing `/uploads/company-logos/` paths are rendered; unsupported values fall back to initials. There is no server-side image download/proxy and no invented logo.

The chooser's colour variables now map to the existing authentication theme tokens, correcting the almost-white initials/header icon shown when its old variable names were unresolved. Other authentication-page styles are not changed.

The decorative top pseudo-element was subsequently removed: its horizontal gradient clipped against the rounded border and appeared to overlap the card edge. The chooser retains its clean rounded white surface, spacing and logo tiles.

The top-edge correction passed all **90 UI logic tests** and a live Chrome visual check of `/ChooseCompany`: the accent pseudo-element is absent, the 28px corners are clean and both saved company pictures load. This correction changes CSS only, with no database changes.

The subsequent logo-size refinement passed **91 UI logic tests** and a successful application build. Live Chrome checks confirmed both 80px desktop and 64px mobile tiles, loaded logos and non-overlapping names/arrows at a 390×844 mobile viewport. No company records, logo files or selection permissions were changed.

Restart local HRMS if hot reload requests a restart, then refresh `/ChooseCompany`. If a company has no saved image, configure its Company Logo URL in the existing Company editor. A remote image that is unavailable, blocked by mixed-content policy or disallows embedding will retain readable initials instead.

Verification includes supported/unsafe source tests; the actual authorized database projection and Razor page; exclusion of ungranted/expired companies; preserved selection/default/switch markup and anonymous denial; cached/success/failed-image handling and duplicate script-binding checks. Tests use a disposable database, not updates to HRMS.

20 October 2026: application/test builds succeeded; **52 focused tests** (logo, employee-account linking and login-account workflows) and **89 UI logic tests** passed. Read-only HRMS checks confirmed both HQ and OI already have supported saved logo URLs, with HQ still the default. This checks stored URLs and rendering logic, not uptime of third-party image hosts. Existing package-vulnerability/nullable build warnings remain unrelated.
