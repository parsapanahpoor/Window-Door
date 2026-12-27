# Android Trusted Web Activity domain migration

The archived signed Android APK (package `ir.panjerehyab.twa`, version 1.0.0.0, 895423 bytes, SHA-256 `48D300DDFC4DBDC7F0A0027B20A244FB4B1A91F7B58E9EB9273C904446F0F2BA`) contains launch URL `https://panjerehyab.ir/?utm_source=homescreen`. The actual APK downloaded from Cafe Bazaar on 2026-12-24 has the exact same SHA-256, byte length, versionCode 1 and versionName 1.0.0.0.

## Website
- Public, anonymous GET `/.well-known/assetlinks.json` serves the package name and public SHA-256 certificate fingerprint extracted from the archived APK.
- The absolute URL is `https://panjerehyab.com/.well-known/assetlinks.json`; after deployment verify direct HTTP 200, application/json, valid TLS, no redirect, exact package and certificate fingerprint.
- The existing PWA manifest is `https://panjerehyab.com/Site/Manifest/manifest.json`; its start URL is relative. No database migration or business logic change.
- SellerDashboardChecks includes an anonymous direct HTTP regression check against the MVC route.

## Android wrapper
- Preserve package ID `ir.panjerehyab.twa` and the existing signing identity; the `ir.` package-name prefix is not a DNS navigation origin.
- Correct the host, web manifest URL, full scope URL and the web origin in the Android asset statement to `panjerehyab.com`. Launch path remains `/?utm_source=homescreen`.
- Increment versionCode beyond the actual latest Bazaar release, and retain versionName convention.
- Build signed release locally. Verify full APK signature, signing certificate equality with the old APK and the actual market signing certificate, package ID/version, compiled host and default launch URL. Do not copy the signing key/passwords to Git or any third party.
- Test an upgrade from the archived version and a clean install in an Android emulator with Chrome and HTTPS website. Confirm correct initial origin, no unexpected custom-tab toolbar, browser navigation and basic anonymous flow; do not make real orders or send SMS.
- Only publish to the existing Bazaar listing after all release checks and owner authorization. Website deployment, Android signing, emulator test and Bazaar acceptance are separate gates.

## Bazaar compatibility (2026-12-24)
- Production web deployed master `5fc844fa7938dca2e6fb557b782e6378bb978a00`; live DAL returned HTTP 200 with the exact signing fingerprint, and Google Digital Asset Links `assetlinks:check` returned `linked: true`.
- Bazaar rejected the initial 1.0.0.1 upload because it targets API 31; the console requires Target SDK 34 or higher. No replacement was accepted, so keep versionCode 2, versionName 1.0.0.1, original package and minimum SDK 19.
- Upgrade the build toolchain to Android Gradle Plugin 8.2.2, Gradle 8.2.1, Java 17 and compile/target SDK 34 with Android Browser Helper 2.5.0. CI validates target and minimum SDK from the actual compiled APK. Do not treat successful compilation as an Android 14 runtime test.

- API 34 APK upload passed the SDK gate but Bazaar reported the missing `cafebazaar_twa` namespace. The [official Bazaar TWA documentation](https://developers.cafebazaar.ir/fa/guidelines/feature/trusted-web-application) requires a separate statement with relation `check_validation`, target namespace `cafebazaar_twa` and existing package name. Keep the standard Android statement unchanged. Verify both statements live and re-check Google's DAL association before retrying Bazaar.

## Brand icon refresh (1.0.0.2 / code 3)

- Keep package ID `ir.panjerehyab.twa`, HTTPS .com origin, original signing certificate, min SDK 19 and target SDK 34.
- Use the approved dimensional wood/blue-glass door and window mark with blush background for every Android launcher density, the API 26+ adaptive icon, the splash image, and 512px store icon. The adaptive image has baked-in safe-zone padding and a full-bleed pink background; the monochrome notification small icon uses the same silhouette on transparency as required by Android.
- The previous Android APK remains available for rollback and upgrade testing. Build and verify signed APK with original local keystore before any storefront upload. No production database, package ID or Digital Asset Links changes.
- Static checks: expected density-specific PNG dimensions, adaptive opacity, transparent notification corner, Android drawable reference, SDK/package/origin unchanged, code 3 and name 1.0.0.2. Runtime upgrade/clean-install and Bazaar metadata acceptance require independent verification; no release claim from static checks.
