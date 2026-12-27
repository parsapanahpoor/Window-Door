# Consistent application branding and iOS installation icon

## Requirement
Apply the approved wood-framed open door and four-pane blue window brand to the public site, account pages, admin, seller and user panels, including browser tabs and Home Screen installations. The current root page has no Apple Touch Icon, and public shared references point to a relative missing Apple icon. Native Android release is tracked separately.

## Acceptance criteria
1. Every Razor document head resolves the single shared versioned favicon / Apple Touch Icon / manifest partial, including the standalone home, invoices, and nested account pages.
2. Anonymous root /apple-touch-icon.png and /apple-touch-icon-precomposed.png resolve to opaque 180x180 PNG artwork. The app manifest has PNG any icons (192, 512, 1024) and opaque 512 / 1024 maskable images with a padded safe foreground.
3. Manifest launch identity, start URL and display mode do not change; old image paths keep serving the new image and cache revision changes so clients can discover new assets.
4. Existing brand-mark locations use the new versioned shared asset; preserve seller/business/product logos and feature-card illustrations. Render the brand mark beside the standalone landing heading without adding a feature card.
5. The release touches no migrations, appsettings, database, SMS, signing or Android project files. Existing installed iOS Home Screen shortcuts may retain their cached icon until removed/reinstalled. No phone-level iOS test is available, so don't claim device verification.

## Design
- Canonical approved RGB source: branding/panjerehyab-icon.png. Packaged sizes under Window.Web/wwwroot/Site/Manifest and document root. Legacy icon aliases retain their MIME type.
- Shared partial: Views/Shared/_SiteFavicon.cshtml. Root-relative link targets use Razor append-version.
- Manifest icon URLs include a release cache key. The 1024px maskable image has full-bleed pink background and an additional 6% padding on each side.
- Existing app startup cache id bumped; no changes to launch origin, user identity or data.
- HomeLandingChecks validates source coverage, actual PNG dimensions/color type, ICO directory entries, and all declared manifest icon files.
- Deployment uses compiled Web assembly plus only changed/new static branding files with source and SHA-256 manifest; no app configuration, data, or other binaries.

## Evidence
- Release solution build succeeded (0 errors, 1077 existing warnings; 128.48s); final Release publish succeeded after disabling duplicate auto manifest links. HomeLandingChecks passed twice (including the original four landing cards and new source/asset checks).
- Real published Kestrel HTTP entry points /, /?utm_source=homescreen, /login, /login/password and /register returned 200, with one manifest link, one Apple Touch Icon link and three favicons; both versioned and legacy icon URLs returned 200 with correct MIME types. Every declared manifest icon returned 200.
- Root auto-registration points to /serviceworker, which returned HTTP 200 JavaScript and Cache-Control max-age=0. Existing Minimal strategy has no-op fetch behavior; the configured cache name is not serialized by Minimal, so cache refresh of icon assets is provided by content-versioned link URLs and versioned manifest icon URLs. The service worker strategy and registration are unchanged.
- Inspected 180px Apple and 512px maskable image outputs: opaque pink full bleed, no seams or clipping. Actual Safari/iOS Add to Home Screen remains device-unverified.
- No production database, real SMS, or production app write was used in verification.
